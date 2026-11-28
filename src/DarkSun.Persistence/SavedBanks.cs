using System.Buffers.Binary;
using DarkSun.Content.Gff;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Persistence;

/// <summary>
/// The encoders from a world to the blocks of a save bank, as the original's bank writer (save_serialize_bank) finds them in memory:
/// blocks 1 to 16 for every bank (the actor cache, the orders, the catalog, the paths, the three record pools, the visible records, the
/// visibility bit planes and the seven list words), and for bank 0 also the blocks 17 to 60 the world models. A block the world does not
/// model keeps the bytes the bank it replaces held (a bank with none gets zeros), so a read and a write give the same bank back.
/// </summary>
// orig: save_serialize_bank sub_721D4 exe 0x68C64 (matched, the unpublished byte-exact C reconstruction), save_pack_visibility_bits exe 0x69FBE,
// save_encode_gpli_references exe 0x69978 (the unpublished byte-exact C reconstruction); the inverse of SavedWorld.Read; tests: SavedBanksTests
// C: every bank-0 block 17..60 is modelled (the blocks 29..36 are the ScriptVariables'; without one they are kept as read); the archive writes
// (delete and write of each chunk) are SaveGame's
public static class SavedBanks
{
    /// <summary>The blocks a region bank holds.</summary>
    public const int RegionBankBlocks = SaveBlocks.BlocksInOtherBanks;

    /// <summary>
    /// Replaces the entries of the active order records (and, with <paramref name="includeGlobals"/>, of the global trigger nodes in use)
    /// by the id of the first GPLI/1 record naming them and their chunk; a reference no record names keeps its words. The conversion is in
    /// place, as the original's.
    /// </summary>
    // orig: save_encode_gpli_references exe 0x69978 matched: the active list from DS:4D78 along the next links (+18, a signed char),
    // entry +8 / +10 against the record's offset and chunk +12 / +14 against its segment, the id replacing the entry; then the 200 nodes of 13
    // bytes at DS:42CC whose chunk word (+2) is not 0, entry +0 against offset
    // C: the record count is the chunk's size / 6, compared signed, as the decode's
    // DIVERGENCE: a missing or empty GPLI/1 encodes nothing (the original calls its message handler); a list that loops back on itself stops
    // after 256 records instead of running forever
    public static void EncodeScriptReferences(GffArchive gplData, OrderTable orders, TriggerTable triggers, bool includeGlobals)
    {
        ArgumentNullException.ThrowIfNull(gplData);
        ArgumentNullException.ThrowIfNull(orders);
        ArgumentNullException.ThrowIfNull(triggers);
        var table = gplData.ReadChunk(SavedWorld.ReferenceType, 1);
        if (table is null || table.Length < 6)
        {
            return;
        }
        var count = (short)(table.Length / 6);
        short Word(int record, int field) => BinaryPrimitives.ReadInt16LittleEndian(table.AsSpan(record * 6 + field * 2));
        var steps = 0;
        for (var slot = (int)orders.Head; slot != -1 && (uint)slot < OrderTable.Slots && steps++ < 256; slot = (sbyte)orders.Next(slot))
        {
            for (var j = 0; j < 2; j++)
            {
                var visibility = j == 1;
                var (entry, chunk) = ((short)orders.Entry(slot, visibility), orders.Chunk(slot, visibility));
                for (var i = 0; i < count; i++)
                {
                    if (entry == Word(i, 1) && chunk == Word(i, 2))
                    {
                        orders.SetScript(slot, visibility, Word(i, 0), chunk);
                        break;
                    }
                }
            }
        }
        for (var node = 0; includeGlobals && node < GameWorld.TriggerCapacity; node++)
        {
            var (chunk, entry) = triggers.Script(node);
            if (chunk == 0)
            {
                continue;
            }
            for (var i = 0; i < count; i++)
            {
                if ((short)entry == Word(i, 1) && chunk == Word(i, 2))
                {
                    triggers.SetScript(node, chunk, Word(i, 0));
                    break;
                }
            }
        }
    }

    /// <summary>
    /// The two bit planes of block 9 (1,568 bytes each, bit x * 98 + y): the first holds the cells with flag 40 and without flag 20, the second the
    /// cells with flag 80. Without a map every cell reads as flag 40 set.
    /// </summary>
    // orig: save_pack_visibility_bits exe 0x69FBE matched (sub_243CC, sub_2443B and sub_24404 over the live map DS:0556); the inverse of SavedWorld.LiveMap
    public static byte[] PackVisibility(RegionGrid? map)
    {
        var planes = new byte[2 * SavedWorld.PlaneSize];
        var bit = 0;
        for (var x = 0; x < RegionGrid.Width; x++)
        {
            for (var y = 0; y < RegionGrid.Height; y++, bit++)
            {
                var mask = (byte)(1 << (bit % 8));
                if (RegionGrid.GetFlag40(map, x, y) != 0 && RegionGrid.GetFlag20(map, x, y) == 0)
                {
                    planes[bit / 8] |= mask;
                }
                if (RegionGrid.GetFlag80(map, x, y) != 0)
                {
                    planes[SavedWorld.PlaneSize + bit / 8] |= mask;
                }
            }
        }
        return planes;
    }

    /// <summary>
    /// The blocks the original's bank writer sends to the archive for a bank, from the world as it is now (the references are not converted
    /// here: <see cref="Serialize"/> does that around this).
    /// </summary>
    /// <param name="previous">the bank being replaced: the unmodelled blocks of bank 0 keep its bytes</param>
    /// <param name="variables">the script variables (blocks 29..36) of a host that holds them outside the world, or null to keep the previous ones</param>
    /// <param name="engineBlocks">the bytes of the engine blocks 19..22 (552, 136, 28 and 120 bytes) of a host that models them (the party's spell memory and the
    /// like), by block number; null, or a null result, keeps the previous bank's bytes</param>
    // orig: save_serialize_bank exe 0x68C64: the block table's sources (save_bind_blocks exe 0x69082) at each block's table length, the visible
    // block at visible_object_count * 8 bytes (a 16-bit shift)
    // orig: sub_725F2 exe 0x69082 (mapped by the gap audit: this reproduces it)
    public static IReadOnlyDictionary<int, byte[]> Blocks(GameWorld world, int bank, SaveBank? previous = null, ScriptVariables? variables = null,
        Func<int, byte[]?>? engineBlocks = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        var blocks = new Dictionary<int, byte[]>();
        PutCommonBlocks(world, blocks);
        if (bank == 0)
        {
            PutBankZeroBlocks(world, blocks, previous, variables, engineBlocks);
        }
        return blocks;
    }

    // a block's bytes at the block's capacity (the visible-object block at its own length)
    private static void PutBlock(Dictionary<int, byte[]> blocks, int number, ReadOnlySpan<byte> bytes) =>
        blocks[number] = Fit(bytes, number == SaveBlocks.VisibleObjects ? bytes.Length : SaveBlocks.Get(number).Capacity);

    // the blocks 1 to 16 every bank holds: the actors, orders, objects, paths, visibility and the catalog's list heads and counts
    private static void PutCommonBlocks(GameWorld world, Dictionary<int, byte[]> blocks)
    {
        void Put(int number, ReadOnlySpan<byte> bytes) => PutBlock(blocks, number, bytes);

        Put(SavedWorld.Actors, world.Actors.Records);
        Put(SavedWorld.Orders, world.Orders.Records);
        Put(SavedObjects.Catalog, world.Objects.Catalog);
        Put(SavedWorld.PathBlock, world.Paths.Records);
        Put(SavedObjects.Combatants, world.Objects.Pool(ObjectKind.Combatant) ?? []);
        Put(SavedObjects.Characters, world.Objects.Pool(ObjectKind.Character) ?? []);
        Put(SavedObjects.Items, world.Objects.Pool(ObjectKind.Item) ?? []);
        var visible = world.Resolver.Visible;
        Put(SaveBlocks.VisibleObjects, visible.Records[..Math.Min((ushort)(visible.Count << 3), visible.Records.Length)]);
        Put(SavedWorld.MapFlags, PackVisibility(world.Map));
        var lists = world.Resolver.FreeLists;
        Put(SavedWorld.OrderSlotsHead, Word(lists.Head(CatalogList.OrderSlots)));
        Put(SavedWorld.ActiveOrderHead, Word(world.Orders.Head));
        Put(SavedWorld.ActorsHead, Word(lists.Head(CatalogList.Actors)));
        Put(SavedWorld.ItemsHead, Word((short)world.Objects.FreeItemRecord));
        Put(SavedWorld.ReservedHead, Word(lists.Head(CatalogList.Reserved)));
        Put(SavedWorld.ActorsCount, Word(lists.Count(CatalogList.Actors)));
        Put(SavedWorld.ReservedCount, Word(lists.Count(CatalogList.Reserved)));
    }

    // the blocks 17 to 60 only bank 0 holds: what was read stays unless the world models it
    private static void PutBankZeroBlocks(GameWorld world, Dictionary<int, byte[]> blocks, SaveBank? previous, ScriptVariables? variables, Func<int, byte[]?>? engineBlocks)
    {
        void Put(int number, ReadOnlySpan<byte> bytes) => PutBlock(blocks, number, bytes);

        for (var number = RegionBankBlocks + 1; number <= SaveBlocks.Count; number++)
        {
            blocks[number] = previous is not null && previous.Blocks.TryGetValue(number, out var kept)
                ? Fit(kept, SaveBlocks.Get(number).Capacity) : new byte[SaveBlocks.Get(number).Capacity];
        }
        var (spells, psionics, spheres, counters) = world.Spells.Save();
        Put(SavedWorld.SpellBytesBlock, spells);
        Put(SavedWorld.PsionicBytesBlock, psionics);
        Put(SavedWorld.SphereBlockNumber, spheres);
        Put(SavedWorld.CounterBlockNumber, counters);
        for (var number = 19; number <= 22; number++)
        {
            if (engineBlocks?.Invoke(number) is { } engine)
            {
                Put(number, engine);
            }
        }
        Put(SavedWorld.Region, Word(world.Region));
        Put(SavedWorld.Statuses, world.Statuses.Bytes);
        if (world.Effects is { } effects)
        {
            Put(SavedWorld.EffectList, effects.Table.Bytes);
            Put(SavedWorld.EffectCount, Word(effects.Table.Count));
        }
        foreach (var (number, bytes) in SavedWorld.TimeBlocks(world))
        {
            Put(number, bytes);
        }
        if (variables is not null)
        {
            foreach (var (number, bytes) in SavedScriptVariables.Write(variables))
            {
                Put(number, bytes);
            }
        }
        Put(SavedWorld.TriggerPool, world.Triggers.Pool);
        var money = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(money, world.Registers.Money);
        Put(SavedWorld.Money, money);
        var time = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(time, world.Registers.Time);
        Put(SavedWorld.Time, time);
        foreach (var (slot, number) in SavedWorld.RegisterBlocks)
        {
            Put(number, Word((short)world.Registers.Read(slot)));
        }
        Put(SavedWorld.TriggerFreeHead, Word((short)world.Triggers.FreeHead));
        var triggerLists = Enum.GetValues<TriggerList>().Order().ToArray();
        for (var i = 0; i < triggerLists.Length; i++)
        {
            Put(SavedWorld.FirstTriggerHead + i, Word(world.Triggers.Head(triggerLists[i])));
        }
    }

    /// <summary>
    /// The bank the original's bank writer would write for the world: the script references encoded as ids around the copy and decoded again
    /// afterwards in the world itself (as the original does, so an entry that is no reference id but equals one changes there too).
    /// </summary>
    /// <param name="gplData">GPLDATA.GFF, whose GPLI/1 holds the reference ids</param>
    /// <param name="previous">the bank being replaced (its unmodelled blocks are kept), or null</param>
    // orig: save_serialize_bank sub_721D4 exe 0x68C64 (bank, caption): pack the visibility bits, encode the references (include_globals only for
    // bank 0), write each block, decode the references
    public static SaveBank Serialize(GameWorld world, GffArchive gplData, int bank, SaveBank? previous = null, ScriptVariables? variables = null,
        Func<int, byte[]?>? engineBlocks = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(gplData);
        if (bank < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bank), bank, "A bank is not negative.");
        }
        var includeGlobals = bank == 0;
        EncodeScriptReferences(gplData, world.Orders, world.Triggers, includeGlobals);
        IReadOnlyDictionary<int, byte[]> blocks;
        try
        {
            blocks = Blocks(world, bank, previous, variables, engineBlocks);
        }
        finally
        {
            SavedWorld.DecodeScriptReferences(gplData, world.Orders, world.Triggers, includeGlobals);
        }
        return new SaveBank(bank, blocks);
    }

    private static byte[] Word(short value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteInt16LittleEndian(bytes, value);
        return bytes;
    }

    // a block is written at the table's length: a longer allocation is cut, a shorter one has nothing after its end
    private static byte[] Fit(ReadOnlySpan<byte> bytes, int length)
    {
        var fitted = new byte[length];
        bytes[..Math.Min(bytes.Length, length)].CopyTo(fitted);
        return fitted;
    }
}
