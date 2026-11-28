using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>A state the loader cannot replay: the cause names the field or structure the C# lacks.</summary>
internal sealed class WorldLoaderLimit(string message) : Exception(message);

/// <summary>The runtime addresses of the World subsystem's cells (segments of the image, relocated by <see cref="Far.ImageToRuntime"/>).</summary>
internal static class WorldRam
{
    /// <summary>The data segment 4356 (DS).</summary>
    public static int Ds(int offset) => Far.Image(0x4356, offset);

    /// <summary>The VM and name segment 3781.</summary>
    public static int Vm(int offset) => Far.Image(0x3781, offset);

    /// <summary>The engine cells 377E:xxxx (the name slots 0x20..0x25) and 377B:xxxx (the event cells).</summary>
    public static int Names(int offset) => Far.Image(0x377E, offset);

    public static int Events(int offset) => Far.Image(0x377B, offset);

    /// <summary>The object catalog 3972:0C36: 524 three-byte entries.</summary>
    public static int Catalog => Far.Image(0x3972, 0xC36);

    public const int CatalogBytes = (ObjectStore.ReferenceHandle + 4) * 3;

    public const int ActorTableAt = 0x6694;

    /// <summary>The cells of the name slots 0x20..0x2C (segment, offset, bytes).</summary>
    public static readonly (int Slot, int Linear, int Width)[] NameCells =
    [
        (0x20, Names(0x19), 2), (0x21, Names(0x1B), 2), (0x22, Names(0x1D), 2), (0x23, Names(0x1F), 2), (0x24, Names(0x21), 2),
        (0x25, Vm(0x369), 2), (0x26, Vm(0x367), 2), (0x27, Vm(0x365), 2), (0x28, Vm(0x363), 2), (0x29, Vm(0x35B), 4), (0x2A, Vm(0x357), 4),
        (0x2B, Vm(0x35F), 2), (0x2C, Vm(0x361), 2),
    ];
}

/// <summary>
/// A captured World call with typed readers over its entry RAM and the comparison against its exit RAM. A C# model is built only from
/// bytes the bundle observed (the reads throw otherwise); a replay lists the cells the C# holds after the call (<see cref="Projection"/>) and the
/// cells the original wrote that the C# has no home for, which are named.
/// </summary>
internal sealed class WorldEntryCase(EntryState state)
{
    public EntryState State { get; } = state;

    public EntryRam Entry => State.Entry;

    /// <summary>The call's return address is a far one (4 bytes) for the overlay functions, a near one for the code of the main segments.</summary>
    public int Argument(int index, bool far)
    {
        var frame = State.Payload.GetProperty("stack_frame");
        var at = frame.GetProperty("ss").GetInt32() * 16 + frame.GetProperty("entry_sp").GetInt32() + (far ? 4 : 2) + 2 * index;
        return (int)Entry.Integer(at, 2, false, $"argument {index}");
    }

    public int Word(int linear, string what) => (int)Entry.Integer(linear, 2, false, what);

    public short Signed(int linear, string what) => (short)Entry.Integer(linear, 2, true, what);

    public byte[] Bytes(int linear, int length, string what) => Entry.Read(linear, length, what);

    /// <summary>A far pointer cell as a linear address.</summary>
    public int Pointer(int linear, string what) => Far.Linear(Entry.Integer(linear, 4, false, what));

    /// <summary>The AX the original returned.</summary>
    public int ReturnedWord => (int)(State.ReturnedEax & 0xFFFF);

    public ObjectStore Objects(byte[]? combat = null)
    {
        var catalog = Bytes(WorldRam.Catalog, WorldRam.CatalogBytes, "the object catalog");
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        return new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]), catalog, [null, combat, null, null, null]);
    }

    /// <summary>The catalog with the combat pool (DS:1665) and the character pool (DS:1661), as <see cref="FullWorld"/> holds them.</summary>
    public ObjectStore ObjectsWithCharacters()
    {
        var characters = Bytes(Pointer(WorldRam.Ds(0x1661), "the character pool pointer"), 20 * 71, "the character pool");
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        return new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]),
            Bytes(WorldRam.Catalog, WorldRam.CatalogBytes, "the object catalog"), [null, CombatPool(), null, characters, null]);
    }

    /// <summary>The catalog with the pools the entry holds (combat DS:1665, characters DS:1661) over a given layout (the player's GPLX/1 one).</summary>
    public ObjectStore ObjectsFor(ObjectLayout layout)
    {
        var characters = Bytes(Pointer(WorldRam.Ds(0x1661), "the character pool pointer"), 20 * 71, "the character pool");
        var store = new ObjectStore(layout, Bytes(WorldRam.Catalog, WorldRam.CatalogBytes, "the object catalog"), [null, CombatPool(), null, characters, null]);
        // the far address of the last successful field access (DS:42C8): vm_read_complex is fatal while it is null. Only whether it is set is replayed;
        // the store's own record of the field stays unknown (a placeholder) until the replay makes an access
        if (FieldPointerSet())
        {
            store.LastField = (ObjectKind.None, 0, 0);
        }
        return store;
    }

    private bool FieldPointerSet() => Entry.Integer(WorldRam.Ds(0x42C8), 4, false, "the last field address") != 0;

    /// <summary>The combat record pool the far pointer DS:1665 names.</summary>
    public byte[] CombatPool() => Bytes(Pointer(WorldRam.Ds(0x1665), "the combat pool pointer"), CombatState.Pool * 58, "the combat pool");

    public ActorTable Actors() => new(Bytes(WorldRam.Ds(WorldRam.ActorTableAt), ActorTable.Capacity * ActorTable.RecordSize, "the actor table"));

    /// <summary>The region grid the far pointer DS:0556 names, or null for no grid.</summary>
    public (RegionGrid? Grid, int At) Grid()
    {
        var pointer = Entry.Integer(WorldRam.Ds(0x556), 4, false, "the grid pointer");
        return pointer == 0 ? (null, 0)
            : (new RegionGrid(Bytes(Far.Linear(pointer), RegionGrid.Cells, "the region grid")), Far.Linear(pointer));
    }

    /// <summary>The registers over fresh cells, loaded from the name slots' cells.</summary>
    public WorldRegisters Registers()
    {
        var registers = new WorldRegisters();
        foreach (var (slot, linear, width) in WorldRam.NameCells)
        {
            registers.Write(slot, (int)Entry.Integer(linear, width, true, $"name slot 0x{slot:X2}"));
        }
        return registers;
    }

    /// <summary>The name slots as projection cells.</summary>
    public static void RegisterCells(Projection projection, WorldRegisters registers, params int[] slots)
    {
        foreach (var (slot, linear, width) in WorldRam.NameCells.Where(c => slots.Length == 0 || slots.Contains(c.Slot)))
        {
            var bytes = new byte[width];
            if (width == 4)
            {
                BinaryPrimitives.WriteInt32LittleEndian(bytes, registers.Read(slot));
            }
            else
            {
                BinaryPrimitives.WriteInt16LittleEndian(bytes, (short)registers.Read(slot));
            }
            projection.Cell($"name slot 0x{slot:X2}", linear, bytes);
        }
    }

    /// <summary>A world over the loaded actors, catalog, combat pool, grid, party tiles and registers (the trigger table is the caller's).</summary>
    /// <param name="names">name cells the registers live in (a script machine's, for a replay that runs a script), instead of cells loaded from the entry RAM</param>
    public GameWorld World(TriggerTable? triggers = null, IScriptNames? names = null)
    {
        var world = new GameWorld(Objects(CombatPool()), Actors(), names is null ? Registers() : new WorldRegisters(names), triggers ?? new TriggerTable(0),
            new LoggedScriptWorld(_ => { }))
        {
            Map = Grid().Grid,
        };
        var tiles = world.Placer.PartyTiles;
        for (var member = 0; member < tiles.Length; member++)
        {
            tiles[member] = (Signed(WorldRam.Ds(0x546 + 4 * member), "a party tile x"), Signed(WorldRam.Ds(0x548 + 4 * member), "a party tile y"));
        }
        return world;
    }

    /// <summary>
    /// A world with the order records (3972:08A6, head DS:4D78, headers DS:4C4E), the path records (3972:0366), the free lists, the visible records
    /// (the far pointer DS:6690), the character and combat pools (DS:1661 / DS:1665), the clock DS:11D6, the view origin DS:1178 and the animation gates.
    /// </summary>
    /// <param name="layout">the player's object layout (GPLX/1), when the world needs the item pool (DS:165D, 400 records of 21 bytes) and its field offsets (batch 21)</param>
    public GameWorld FullWorld(TriggerTable? triggers = null, ObjectLayout? layout = null)
    {
        var combat = CombatPool();
        var characters = Bytes(Pointer(WorldRam.Ds(0x1661), "the character pool pointer"), 20 * 71, "the character pool");
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var items = layout is null ? null : Bytes(Pointer(WorldRam.Ds(0x165D), "the item pool pointer"), 400 * 21, "the item pool");
        var objects = new ObjectStore(layout ?? new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]),
            Bytes(WorldRam.Catalog, WorldRam.CatalogBytes, "the object catalog"), [items, combat, null, characters, null]);
        var actors = Actors();
        var registers = Registers();
        var lists = new CatalogFreeLists(objects);
        lists.Restore(Signed(WorldRam.Ds(0x4D70), "the order-slot head"), Signed(WorldRam.Ds(0x4D72), "the reserved head"),
            Signed(WorldRam.Ds(0x4D74), "the actors head"), Signed(WorldRam.Ds(0x4C48), "the reserved count"), Signed(WorldRam.Ds(0x4C4A), "the actors count"));
        var orders = new OrderTable(Bytes(Far.Image(0x3972, 0x8A6), OrderTable.Slots * OrderTable.RecordSize, "the order records"),
            Signed(WorldRam.Ds(0x4D78), "the active order head"), Bytes(WorldRam.Ds(0x4C4E), OrderTable.Slots * OrderTable.HeaderSize, "the order headers"));
        var visible = new VisibleObjects(Bytes(Pointer(WorldRam.Ds(0x6690), "the visible records pointer"), VisibleObjects.Capacity * VisibleObjects.RecordSize,
            "the visible records"))
        {
            Count = Word(WorldRam.Ds(0x1F72), "the visible count DS:1F72"),
            ScanCursor = Signed(WorldRam.Ds(0x57C8), "the draw cursor DS:57C8"),
            ScanStart = Signed(WorldRam.Ds(0x57CA), "the range start DS:57CA"),
        };
        visible.LoadWindow(Signed(WorldRam.Ds(0x574A), "the window least x DS:574A"), Signed(WorldRam.Ds(0x5748), "the window least y DS:5748"),
            Signed(WorldRam.Ds(0x5746), "the window greatest x DS:5746"), Signed(WorldRam.Ds(0x5744), "the window greatest y DS:5744"));
        var resolver = new OrderSlotResolver(objects, actors, orders, lists, visible, registers, NoEffectReferences.Instance);
        var world = new GameWorld(objects, actors, registers, triggers ?? new TriggerTable(0), new LoggedScriptWorld(_ => { }), resolver)
        {
            Map = Grid().Grid,
            Paths = new PathTable(Bytes(Far.Image(0x3972, 0x366), PathTable.Slots * PathTable.RecordSize, "the path records")),
        };
        var tiles = world.Placer.PartyTiles;
        for (var member = 0; member < tiles.Length; member++)
        {
            tiles[member] = (Signed(WorldRam.Ds(0x546 + 4 * member), "a party tile x"), Signed(WorldRam.Ds(0x548 + 4 * member), "a party tile y"));
        }
        world.Engine.Animations.Clock = (uint)Entry.Integer(WorldRam.Ds(0x11D6), 4, false, "the clock DS:11D6");
        world.Engine.Animations.CommandsEnabled = Word(WorldRam.Ds(0x1F80), "the animation gate DS:1F80") != 0;
        world.Engine.Animations.ResourcesEnabled = Word(WorldRam.Ds(0x1F82), "the animation resources DS:1F82") != 0;
        (world.Engine.View.X, world.Engine.View.Y) = (Signed(WorldRam.Ds(0x1178), "the view x DS:1178"), Signed(WorldRam.Ds(0x117A), "the view y DS:117A"));
        return world;
    }

    /// <summary>
    /// The animation machinery of a full world, from the entry RAM: the animation cache's nine-byte slot records at DS:6450 (use count, resource word, the far
    /// pointer to the command stream, the command count) and the selector tables behind the far pointer DS:57CC (64 rows of 72 bytes); the bitmap cache's
    /// sixteen-byte records at 3E60:0000 (id word, size, offset, the far pointer to the bitmap at +0A), DS:1F84 of them in use; the ON/OFF option DS:11AC and
    /// the update rectangles at DS:57D0 (10 bytes each, handed back through <see cref="Rectangles"/>).
    /// </summary>
    public void LoadAnimations(GameWorld world)
    {
        var cache = new AnimationCache(new NoAnimationResources(), world.Engine.Animations);
        for (var slot = 0; slot < AnimationCache.Slots; slot++)
        {
            var at = WorldRam.Ds(0x6450 + 9 * slot);
            var count = Word(at + 7, $"the command count of animation slot {slot}");
            var pointer = Entry.Integer(at + 3, 4, false, $"the command stream of animation slot {slot}");
            cache.Set(slot, (byte)Entry.Integer(at, 1, false, "the use count"), (ushort)Word(at + 1, "the resource"),
                count > 0 && pointer != 0 ? Bytes(Far.Linear(pointer), count * 8, $"the command stream of animation slot {slot}") : null, (ushort)count);
        }
        Bytes(Pointer(WorldRam.Ds(0x57CC), "the selector tables pointer"), AnimationCache.Slots * AnimationCache.HeaderSize, "the selector tables").CopyTo(cache.Headers, 0);
        var used = Word(WorldRam.Ds(0x1F84), "the bitmap slots in use DS:1F84");
        var sizes = new RamBitmaps(this, used);
        world.BitmapSizes = sizes;
        for (var slot = 0; slot < used; slot++)
        {
            world.Bitmaps.Bind(slot, Word(BitmapRecord(slot), "a bitmap slot's id"));
        }
        world.CombatState.AnimationMode = Signed(WorldRam.Ds(0x11AC), "the animations option DS:11AC");
    }

    public static int BitmapRecord(int slot) => Far.Image(0x3E60, 16 * slot);

    /// <summary>The update rectangles the pass leaves at DS:57D0, loaded into the stepping (all 321, so the ones the call does not mark stay as they were).</summary>
    public void LoadRectangles(AnimationStepping stepping)
    {
        for (var slot = 0; slot < stepping.Rectangles.Count; slot++)
        {
            var at = WorldRam.Ds(0x57D0 + 10 * slot);
            stepping.LoadRectangle(slot, new UpdateRect(Signed(at, "x"), Signed(at + 2, "y"), Signed(at + 4, "width"), Signed(at + 6, "height"), Word(at + 8, "actor")));
        }
    }

    /// <summary>The rectangles as the 10-byte records of DS:57D0.</summary>
    public static byte[] Rectangles(AnimationStepping stepping) =>
        [.. stepping.Rectangles.SelectMany(r => new[] { r.X, r.Y, r.Width, r.Height, r.Actor }.SelectMany(v => BitConverter.GetBytes((short)v)))];

    private sealed class NoAnimationResources : IResourceSource
    {
        public byte[]? Read(ResourceKind kind, int resource) => null;
    }

    /// <summary>
    /// The bitmaps of the bitmap cache, by id: a record whose id word matches names the far pointer at +0A; the bitmap holds its frame count at +4, a dword
    /// offset per frame from +6, and each frame's width and height words at its offset (sub_1FF06 exe 0x1F306, gfx_bitmap_width / height).
    /// </summary>
    private sealed class RamBitmaps(WorldEntryCase c, int used) : IBitmapSizes
    {
        private int? Base(int bitmap)
        {
            for (var slot = 0; slot < used; slot++)
            {
                if (c.Word(BitmapRecord(slot), "a bitmap slot's id") == bitmap)
                {
                    return Far.Linear(c.Entry.Integer(BitmapRecord(slot) + 0xA, 4, false, "a bitmap slot's data pointer"));
                }
            }
            return null;
        }

        public int? FrameCount(int bitmap) => Base(bitmap) is { } at ? c.Word(at + 4, "the bitmap's frame count") : null;

        public (int Width, int Height)? FrameSize(int bitmap, int frame)
        {
            if (Base(bitmap) is not { } at || (uint)frame >= (uint)c.Word(at + 4, "the bitmap's frame count"))
            {
                return null;
            }
            var record = at + (int)c.Entry.Integer(at + 6 + 4 * frame, 4, false, "the frame's offset");
            return (c.Word(record, "the frame's width"), c.Word(record + 2, "the frame's height"));
        }
    }

    /// <summary>The trigger table the far pointer DS:42CC names, with the free head 3781:032D and the given list heads.</summary>
    public TriggerTable Triggers(IReadOnlyDictionary<TriggerList, short> heads) => new(
        Bytes(Pointer(WorldRam.Ds(0x42CC), "the trigger pool pointer"), GameWorld.TriggerCapacity * TriggerTable.NodeSize, "the trigger pool"),
        Signed(WorldRam.Vm(0x32D), "the trigger free head"), heads);
}

/// <summary>The cells a replayed C# model holds after the call, and the original's cells nothing in the C# stands for.</summary>
internal sealed class Projection
{
    private readonly List<(string Name, int At, byte[] Bytes)> _cells = [];
    private readonly List<(string Name, int At, int Length)> _homeless = [];

    public void Cell(string name, int at, byte[] bytes) => _cells.Add((name, at, bytes));

    public void Word(string name, int at, int value) => Cell(name, at, BitConverter.GetBytes((short)value));

    /// <summary>Cells the original writes that the C# has no field for: the writes inside them are accepted and reported.</summary>
    public void Homeless(string name, int at, int length) => _homeless.Add((name, at, length));

    public IReadOnlyList<string> HomelessNames => [.. _homeless.Select(h => h.Name)];

    /// <summary>Every cell equals the original's exit bytes and every write of the original lies in a cell or a named homeless range.</summary>
    /// <returns>the first difference, or null</returns>
    public string? Compare(EntryState state)
    {
        foreach (var (name, at, bytes) in _cells)
        {
            var original = state.Exit.Read(at, bytes.Length, name);
            var differing = Enumerable.Range(0, bytes.Length).Where(i => bytes[i] != original[i]).ToList();
            if (differing.Count > 0)
            {
                return $"{name} differs in {differing.Count} bytes: " + string.Join(", ",
                    differing.Take(12).Select(i => $"+{i:X} (at {at + i:X5}) C# {bytes[i]:X2} original {original[i]:X2}"));
            }
        }
        foreach (var (linear, before, after) in state.Writes())
        {
            for (var i = 0; i < after.Length; i++)
            {
                var at = linear + i;
                if (before[i] == after[i])
                {
                    // a store of the byte the cell already held changes nothing, so a cell with no C# home needs no name for it (as in VmEntryCase)
                    continue;
                }
                if (!_cells.Any(c => at >= c.At && at < c.At + c.Bytes.Length) && !_homeless.Any(h => at >= h.At && at < h.At + h.Length))
                {
                    return $"the original wrote {at:X5} (a write of {after.Length} bytes at {linear:X5}) and the C# has no cell for it";
                }
            }
        }
        return null;
    }
}
