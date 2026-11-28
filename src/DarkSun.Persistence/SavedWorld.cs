using System.Buffers.Binary;
using DarkSun.Content.Gff;
using DarkSun.Content.World;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Powers;
using DarkSun.Core.World.Time;

namespace DarkSun.Persistence;

/// <summary>
/// The world of a saved game, as the original restores it: its objects (<see cref="SavedObjects"/>), its actors (block 1),
/// its order records (block 2) and the active order list's head (block 11), its visible objects (block 8), the current
/// region's live map (the region's GMAP with the saved flags of block 9), the catalog's free list heads and counts (blocks
/// 10 to 16), the registers scripts see as name slots (blocks 40 to 49), the money and the time (blocks 38 and 39) and the trigger table (blocks 37 and 50 to 60).
/// <see cref="Restore"/> then rebuilds the actors as the original does after its reads.
/// </summary>
// orig: save_restore_bank exe 0x68DDE; the actor table DS:6694 (save block 1); the live map DS:0556
// restored by save_unpack_visibility_bits exe 0x6A054 matched; tests: SavedWorldRestoreTests
// C: the blocks 19..22 (the party's spell memory, GameWorld.Spells) are read by ReadSpellMemory and written by SavedBanks; every bank-0 block 17..60 is modelled; what the bank return
// also sets that nothing in the C# reads is listed at LoadRebuild. The saved free lists, counts, order head, registers and
// time equal the original's at its restore return and after its whole load (tests: LoaderReplayTests, LoaderEventReplayTests)
public static class SavedWorld
{
    // save blocks of the engine words (the maintainers' notes (not published), the maintainers' notes (not published)): the catalog's free heads and counts, the order
    // head, the item free head, the money and time, the trigger pool and its heads
    internal const int OrderSlotsHead = 10;
    internal const int ActiveOrderHead = 11;
    internal const int ActorsHead = 12;
    internal const int ItemsHead = 13;
    internal const int ReservedHead = 14;
    internal const int ActorsCount = 15;
    internal const int ReservedCount = 16;
    internal const int TriggerPool = 37;
    internal const int Money = 38;
    internal const int Time = 39;
    internal const int TriggerFreeHead = 50;
    internal const int FirstTriggerHead = 51;

    // name slot and block: the mode 43, the event tile and layer 40..42, the region context 44, the selected actor, event actor,
    // target and second target 45..48, the reference 49
    internal static readonly (int Slot, int Block)[] RegisterBlocks =
        [(0x20, 43), (0x21, 40), (0x22, 41), (0x23, 42), (0x24, 44), (0x25, 45), (0x26, 46), (0x27, 47), (0x28, 48), (0x2B, 49)];

    public const int Actors = 1;
    public const int Orders = 2;
    internal const int PathBlock = 4;
    public const int MapFlags = 9;
    public const int EffectList = 23;
    public const int EffectCount = 25;
    internal const int QueuedEffects = 24;
    private const int QueuedEventsFirst = 26;
    private const int QueuedEventsSecond = 27;
    private const int QueuedEventCounts = 28;
    public const int Region = 17;
    public const int Statuses = 18;
    internal const int PlaneSize = 1568;

    /// <summary>The region the save is in (block 17).</summary>
    public static int RegionNumber(SaveBank bank)
    {
        ArgumentNullException.ThrowIfNull(bank);
        return bank.Blocks.TryGetValue(Region, out var block) ? BinaryPrimitives.ReadUInt16LittleEndian(block)
            : throw new InvalidDataException("The save has no region block.");
    }

    /// <summary>The world without a live map, its registers kept in the given name cells.</summary>
    public static GameWorld Read(SaveBank bank, GffArchive gplData, IScriptNames names, IScriptWorld services) =>
        Read(bank, gplData, null, names as WorldRegisters ?? new WorldRegisters(names), services);

    /// <param name="region">the save's region archive (RGNnn.GFF), or null for no live map</param>
    /// <param name="registers">the registers the script machine uses as its name slots</param>
    /// <param name="services">the host's services (time, sound, music, fights, requests not ported yet)</param>
    public static GameWorld Read(SaveBank bank, GffArchive gplData, GffArchive? region, WorldRegisters registers, IScriptWorld services)
    {
        ArgumentNullException.ThrowIfNull(bank);
        var actors = bank.Blocks.TryGetValue(Actors, out var block) ? (byte[])block.Clone()
            : throw new InvalidDataException("The save has no actor block.");
        var objects = SavedObjects.Read(bank, gplData);
        var actorTable = new ActorTable(actors);
        var orders = ReadOrders(bank);
        var triggers = ReadTriggers(bank);
        DecodeScriptReferences(gplData, orders, triggers);
        var visible = new VisibleObjects(ReadVisible(bank));
        var effects = new ActorEffects(ReadEffects(bank), UnportedEffectServices.Instance);
        var freeLists = ReadFreeLists(bank, objects);
        ReadRegisters(bank, registers);
        var resolver = new OrderSlotResolver(objects, actorTable, orders, freeLists, visible, registers, effects);
        var world = new GameWorld(objects, actorTable, registers, triggers, services, resolver)
        {
            Effects = effects,
            Statuses = ReadStatuses(bank),
            Paths = ReadPaths(bank),
            Map = region is null ? null : LiveMap(RegionMap.Read(region).Grid, bank),
            Region = bank.Blocks.ContainsKey(Region) ? (short)RegionNumber(bank) : (short)0,
        };
        ReadTime(bank, world);
        ReadSpellMemory(bank, world);
        return world;
    }

    /// <summary>
    /// The world as the original leaves it after loading a numbered save: everything <see cref="Read(SaveBank, GffArchive, GffArchive?, WorldRegisters, IScriptWorld)"/>
    /// takes from the blocks, the actor creation services attached (the saved free lists kept), and the actors rebuilt
    /// (<see cref="LoadRebuild"/>).
    /// </summary>
    /// <param name="resources">the game's resources: object definitions, creature records, animations</param>
    // orig: save_restore_bank exe 0x68DDE and save_copy_from_disk exe 0x69218
    public static GameWorld Restore(SaveBank bank, GffArchive gplData, GffArchive? region, WorldRegisters registers, IScriptWorld services,
        IResourceSource resources)
    {
        var world = RestoreBank(bank, gplData, region, registers, services, resources, out _);
        LoadRebuild.Invalidate(world);
        return world;
    }

    /// <summary>The world at the return of the bank restore (exe 0x69287), before the numbered-save wrapper's own pass.</summary>
    /// <param name="builder">the actor builder the rebuild used</param>
    /// <param name="builderCalls">receives the rebuild's builder calls in order, or null</param>
    // orig: save_restore_bank exe 0x68DDE
    public static GameWorld RestoreBank(SaveBank bank, GffArchive gplData, GffArchive? region, WorldRegisters registers, IScriptWorld services,
        IResourceSource resources, out ActorBuilder builder, List<LoadRebuild.BuilderCall>? builderCalls = null)
    {
        ArgumentNullException.ThrowIfNull(resources);
        var world = Read(bank, gplData, region, registers, services);
        ActorCreationServices.Attach(world, resources, ObjectReclaimer.For(world), null, out builder);
        LoadRebuild.RestoreBank(world, builder, builderCalls);
        return world;
    }

    /// <summary>
    /// The region's grid with the saved flags put back: bit x * 98 + y (least significant first) of the first plane
    /// sets or clears 0x40, of the second plane 0x80.
    /// </summary>
    // orig: save_unpack_visibility_bits exe 0x6A054 matched
    public static RegionGrid LiveMap(RegionGrid grid, SaveBank bank)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(bank);
        var map = new RegionGrid(grid.Bytes.ToArray());
        if (!bank.Blocks.TryGetValue(MapFlags, out var planes) || planes.Length < 2 * PlaneSize)
        {
            throw new InvalidDataException("The save has no complete map flag block.");
        }
        var bit = 0;
        for (var x = 0; x < RegionGrid.Width; x++)
        {
            for (var y = 0; y < RegionGrid.Height; y++, bit++)
            {
                var mask = 1 << (bit % 8);
                Apply(map, x, y, RegionGrid.Flag40, (planes[bit / 8] & mask) != 0);
                Apply(map, x, y, RegionGrid.Flag80, (planes[PlaneSize + bit / 8] & mask) != 0);
            }
        }
        return map;
    }

    private static void Apply(RegionGrid map, int x, int y, byte flag, bool on)
    {
        if (on)
        {
            RegionGrid.SetFlag(map, x, y, flag);
        }
        else
        {
            RegionGrid.ClearFlag(map, x, y, flag);
        }
    }

    // orig: SAVE block 2, 48 records of 19 bytes at 3972:08A6, the active list's head (DS:4D78) from block 11; the headers DS:4C4E
    // are not saved (they start cleared)
    // DIVERGENCE: a save without block 11 gets the head derived from the links (a list of one record is lost)
    private static OrderTable ReadOrders(SaveBank bank)
    {
        if (!bank.Blocks.TryGetValue(Orders, out var block) || block.Length != OrderTable.Slots * OrderTable.RecordSize)
        {
            throw new InvalidDataException($"The save has no order block of {OrderTable.Slots * OrderTable.RecordSize} bytes.");
        }
        var head = Word(bank, ActiveOrderHead) ?? Enumerable.Range(0, OrderTable.Slots).Select(slot => slot * OrderTable.RecordSize)
            .Where(at => block[at + 17] == OrderTable.Unlinked && block[at + 18] != OrderTable.Unlinked)
            .Select(at => at / OrderTable.RecordSize).DefaultIfEmpty(-1).First();
        return new OrderTable((byte[])block.Clone(), head, new byte[OrderTable.Slots * OrderTable.HeaderSize]);
    }

    // orig: SAVE block 4, the path table 3972:0366 (48 records of 28 bytes: save_state_04, 1344 bytes); a save without the block gets a zeroed table
    // (verified against the bank-return stage of every restore contract, tests: LoaderReplayTests)
    private static PathTable ReadPaths(SaveBank bank) =>
        bank.Blocks.TryGetValue(PathBlock, out var block) && block.Length == PathTable.Slots * PathTable.RecordSize ? new PathTable((byte[])block.Clone()) : new PathTable();

    // orig: SAVE block 23, 192 records of 10 bytes at 3BF6:0106, and block 25, the count DS:1E24; a save without them has no effects
    // C: GameWorld replaces UnportedEffectServices with EffectServices; the clock and the queued events (4010:0357) are read by ReadTime and
    // SavedBanks.TimeBlocks
    private static EffectTable ReadEffects(SaveBank bank)
    {
        if (!bank.Blocks.TryGetValue(EffectList, out var records) || !bank.Blocks.TryGetValue(EffectCount, out var count)
            || records.Length != EffectTable.BlockSize || count.Length != 2)
        {
            return new EffectTable();
        }
        var used = BinaryPrimitives.ReadInt16LittleEndian(count);
        return used is >= 0 and <= EffectTable.Capacity ? new EffectTable((byte[])records.Clone(), used)
            : throw new InvalidDataException($"The save holds {used} effects; the list takes {EffectTable.Capacity}.");
    }

    // orig: SAVE blocks 26 and 27 (the timed event queues, 100 and 50 rows of 17 bytes at 4010:0352 and its neighbour), 28 (their two counts,
    // DS:2FC6) and 24 (the queued-effect pool, 84 records of 3 bytes at 3BF6:000A; its working count DS:1E26 is not saved and is 0 after a
    // load). The clock is block 39 (the time register). A save without all three queue blocks has empty queues
    /// <summary>The party's spell and psionic memory: blocks 19 (3800:0168), 20 (37F0:0077), 21 (37F0:0000) and 22 (DS:4AFD).</summary>
    // orig: save_restore_bank exe 0x68DDE reads the four blocks raw into those addresses
    internal const int SpellBytesBlock = 19, PsionicBytesBlock = 20, SphereBlockNumber = 21, CounterBlockNumber = 22;

    internal static void ReadSpellMemory(SaveBank bank, GameWorld world)
    {
        if (bank.Blocks.TryGetValue(SpellBytesBlock, out var spells) && bank.Blocks.TryGetValue(PsionicBytesBlock, out var psionics)
            && bank.Blocks.TryGetValue(SphereBlockNumber, out var spheres) && bank.Blocks.TryGetValue(CounterBlockNumber, out var counters)
            && spells.Length == SpellMemory.SpellBlock && psionics.Length == SpellMemory.PsionicBlock && spheres.Length == SpellMemory.SphereBlock
            && counters.Length == SpellMemory.CounterBlock)
        {
            world.Spells.Load(spells, psionics, spheres, counters);
        }
    }

    internal static void ReadTime(SaveBank bank, GameWorld world)
    {
        if (bank.Blocks.TryGetValue(QueuedEventsFirst, out var queue0) && bank.Blocks.TryGetValue(QueuedEventsSecond, out var queue1)
            && bank.Blocks.TryGetValue(QueuedEventCounts, out var counts) && queue0.Length == SaveBlocks.Get(QueuedEventsFirst).Capacity && queue1.Length == SaveBlocks.Get(QueuedEventsSecond).Capacity && counts.Length == 4)
        {
            bank.Blocks.TryGetValue(QueuedEffects, out var pool);
            world.Time.Load(queue0, queue1, BinaryPrimitives.ReadInt16LittleEndian(counts), BinaryPrimitives.ReadInt16LittleEndian(counts.AsSpan(2)),
                pool is { Length: QueuedEffectPool.BlockSize } ? pool : null);
        }
    }

    /// <summary>The time blocks of a world as the original writes them: 24 (the pool), 26 and 27 (the queues) and 28 (their counts).</summary>
    // orig: save_serialize_bank exe 0x68C64 copying the bound buffers; the clock (block 39) is the time register's
    public static IReadOnlyDictionary<int, byte[]> TimeBlocks(GameWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);
        var counts = new byte[4];
        BinaryPrimitives.WriteInt16LittleEndian(counts, (short)world.Time.Queue.Count(0));
        BinaryPrimitives.WriteInt16LittleEndian(counts.AsSpan(2), (short)world.Time.Queue.Count(1));
        return new Dictionary<int, byte[]>
        {
            [QueuedEffects] = world.Time.Pool.ToBlock(),
            [QueuedEventsFirst] = world.Time.Queue.Rows(0),
            [QueuedEventsSecond] = world.Time.Queue.Rows(1),
            [QueuedEventCounts] = counts,
        };
    }

    // orig: SAVE block 18, the 51 recorded statuses at 3972:0333; a save without a block of that size has none recorded
    private static NpcStatuses ReadStatuses(SaveBank bank) =>
        bank.Blocks.TryGetValue(Statuses, out var block) && block.Length == NpcStatuses.Size ? new NpcStatuses((byte[])block.Clone()) : new NpcStatuses();

    // orig: SAVE block 8, the active records of the 10,000-byte allocation DS:6690; the rest is zero
    private static byte[] ReadVisible(SaveBank bank)
    {
        var records = new byte[VisibleObjects.Capacity * VisibleObjects.RecordSize];
        if (bank.Blocks.TryGetValue(SaveBlocks.VisibleObjects, out var block))
        {
            block.AsSpan(0, Math.Min(block.Length, records.Length)).CopyTo(records);
        }
        return records;
    }

    // a block's first signed word, or null when the save lacks the block
    private static short? Word(SaveBank bank, int number) =>
        bank.Blocks.TryGetValue(number, out var block) && block.Length >= 2 ? BinaryPrimitives.ReadInt16LittleEndian(block) : null;

    private static int? Long(SaveBank bank, int number) =>
        bank.Blocks.TryGetValue(number, out var block) && block.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(block) : null;

    // orig: SAVE blocks 10, 14, 12 (the heads DS:4D70, 4D72, 4D74), 16 and 15 (the counts DS:4C48, 4C4A) and 13 (the item head
    // DS:4D76, which the object store holds); the lists run through the catalog's index words, which the save carries
    // DIVERGENCE: a save without all six words keeps the lists empty and the item head unset, and ActorCreationServices rebuilds them
    private static CatalogFreeLists ReadFreeLists(SaveBank bank, ObjectStore objects)
    {
        var lists = new CatalogFreeLists(objects);
        if (Word(bank, OrderSlotsHead) is { } orderSlots && Word(bank, ReservedHead) is { } reserved && Word(bank, ActorsHead) is { } actors
            && Word(bank, ReservedCount) is { } reservedCount && Word(bank, ActorsCount) is { } actorsCount && Word(bank, ItemsHead) is { } items)
        {
            lists.Restore(orderSlots, reserved, actors, reservedCount, actorsCount);
            objects.FreeItemRecord = items;
        }
        return lists;
    }

    // orig: SAVE blocks 38 (money, 3781:0357), 39 (time, 3781:035B) and the slot words of RegisterBlocks; a block the save lacks
    // leaves its register at the value it has
    internal static void ReadRegisters(SaveBank bank, WorldRegisters registers)
    {
        foreach (var (slot, block) in RegisterBlocks)
        {
            if (Word(bank, block) is { } value)
            {
                registers.Write(slot, value);
            }
        }
        if (Long(bank, Money) is { } money)
        {
            registers.Money = money;
        }
        if (Long(bank, Time) is { } time)
        {
            registers.Time = time;
        }
    }

    // orig: SAVE block 37 (the 200 nodes of 13 bytes at DS:42CC), 50 (the free head, 3781:032D) and 51..60 (the ten list heads,
    // 377E:0005..0017, in list order). The nodes' entries are saved as GPLI reference ids (DecodeScriptReferences)
    // DIVERGENCE: a save without the pool and its words gets an empty table
    private static TriggerTable ReadTriggers(SaveBank bank)
    {
        if (!bank.Blocks.TryGetValue(TriggerPool, out var pool) || pool.Length != GameWorld.TriggerCapacity * TriggerTable.NodeSize
            || Word(bank, TriggerFreeHead) is not { } freeHead)
        {
            return new TriggerTable(GameWorld.TriggerCapacity);
        }
        var heads = new Dictionary<TriggerList, short>();
        var lists = Enum.GetValues<TriggerList>().Order().ToArray();
        for (var i = 0; i < lists.Length; i++)
        {
            heads[lists[i]] = Word(bank, FirstTriggerHead + i) ?? TriggerTable.End;
        }
        return new TriggerTable((byte[])pool.Clone(), freeHead, heads);
    }

    /// <summary>The script reference table GPLI/1 of GPLDATA.GFF: six-byte records (id, entry, chunk).</summary>
    public static readonly GffTag ReferenceType = GffTag.Parse("GPLI");

    /// <summary>
    /// Puts back the script references a save holds as ids: the idle and visibility entries of the active order records (+8/+10,
    /// their chunks +12/+14) and the entry of every trigger node in use (+0, its chunk +2). Each id is looked up in GPLI/1 and the
    /// first record with it gives the entry and the chunk; a reference no record names keeps its words.
    /// </summary>
    // orig: save_decode_gpli_references exe 0x69B8F matched (bank 0: include_globals 1), called by save_restore_bank after the reads;
    // the record count is the chunk's size / 6, compared signed; the trigger loop skips a node whose chunk word (+2) is 0
    // the triggers are the global table: only bank 0 (include_globals 1) converts them, the region banks pass includeGlobals false
    // C: the original's "offset" and "segment" are the reference's entry and chunk (the maintainers' notes (not published), the maintainers' notes (not published))
    // DIVERGENCE: a missing or empty GPLI/1 leaves every reference as saved (the original calls its message handler)
    public static void DecodeScriptReferences(GffArchive gplData, OrderTable orders, TriggerTable triggers, bool includeGlobals = true)
    {
        ArgumentNullException.ThrowIfNull(gplData);
        ArgumentNullException.ThrowIfNull(orders);
        ArgumentNullException.ThrowIfNull(triggers);
        var table = gplData.ReadChunk(ReferenceType, 1);
        if (table is null || table.Length < 6)
        {
            return;
        }
        var count = (short)(table.Length / 6);
        (short Entry, short Chunk)? Find(short id)
        {
            for (var i = 0; i < count; i++)
            {
                if (BinaryPrimitives.ReadInt16LittleEndian(table.AsSpan(i * 6)) == id)
                {
                    return (BinaryPrimitives.ReadInt16LittleEndian(table.AsSpan(i * 6 + 2)), BinaryPrimitives.ReadInt16LittleEndian(table.AsSpan(i * 6 + 4)));
                }
            }
            return null;
        }
        for (var slot = (int)orders.Head; slot != -1; slot = (sbyte)orders.Next(slot))
        {
            for (var j = 0; j < 2; j++)
            {
                var visibility = j == 1;
                if (Find((short)orders.Entry(slot, visibility)) is { } found)
                {
                    orders.SetScript(slot, visibility, found.Entry, found.Chunk);
                }
            }
        }
        for (var node = 0; includeGlobals && node < GameWorld.TriggerCapacity; node++)
        {
            var (chunk, entry) = triggers.Script(node);
            if (chunk != 0 && Find((short)entry) is { } found)
            {
                triggers.SetScript(node, found.Chunk, found.Entry);
            }
        }
    }
}
