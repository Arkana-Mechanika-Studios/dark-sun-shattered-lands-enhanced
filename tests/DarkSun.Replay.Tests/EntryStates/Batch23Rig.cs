using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// the recorded function entries: a world over the cells a captured call observed. The catalog, the four record pools, the actor table, the name registers and the free lists are
/// loaded only where the bundle observed them (a byte it did not observe is zero here, and the original did not read it); after the C# ran, every cell it holds is compared
/// with the original's exit bytes where those were observed, and every changed write of the original must lie in a compared cell.
/// </summary>
internal sealed class Batch23Rig
{
    public required GameWorld World { get; init; }
    public required EntryState State { get; init; }
    public required PowersEntryCase Case { get; init; }
    public required byte[] Items { get; init; }
    public required byte[] Combat { get; init; }
    public required byte[] Characters { get; init; }
    public required byte[] Templates { get; init; }
    public required int ItemAt { get; init; }
    public required int CombatAt { get; init; }
    public required int CharacterAt { get; init; }
    public required int TemplateAt { get; init; }
    public OrderTable? Orders { get; init; }
    public PathTable? Paths { get; init; }
    public VisibleObjects? Visible { get; init; }
    public byte[]? Grid { get; init; }
    public int GridAt { get; init; }
    public required byte[] ActorBytes { get; init; }
    public List<string> Differences { get; } = [];
    public int IgnoredTail { get; private set; }
    public List<(int Start, int End)> Homed { get; } = [];

    public static int Ds(int offset) => Far.Image(0x4356, offset);

    public static byte[] Observed(EntryRam ram, int linear, int length)
    {
        var bytes = new byte[length];
        for (var i = 0; i < length; i++)
        {
            if (ram.Covers(linear + i, 1))
            {
                bytes[i] = ram.Bytes[linear + i];
            }
        }
        return bytes;
    }

    /// <summary>The rig over the entry cells; null with <paramref name="missing"/> when the private objects or the game folder are not here.</summary>
    public static Batch23Rig? Build(EntryIndex index, string function, string id, int words, out string missing, Action<string>? log = null, bool full = false, Func<PowersEntryCase, ActorEffects?>? effects = null)
    {
        missing = "";
        var (state, why) = index.Open(function, id);
        if (state is null)
        {
            missing = "not replayed: " + why;
            return null;
        }
        if (GameDirectory.Locate() is not { } folder)
        {
            missing = "not replayed: no game folder (the object layout comes from GPLDATA.GFF)";
            return null;
        }
        var c = PowersEntryCase.Load(state, words);
        var ram = state.Entry;
        var itemAt = Far.Linear(ram.Integer(Ds(0x165D), 4, false, "DS:165D"));
        var combatAt = Far.Linear(ram.Integer(Ds(0x1665), 4, false, "DS:1665"));
        var characterAt = Far.Linear(ram.Integer(Ds(0x1661), 4, false, "DS:1661"));
        var templateAt = Far.Linear(ram.Integer(Ds(0x1669), 4, false, "DS:1669"));
        // each pool ends where the next one starts (the pools sit back to back in the heap)
        int Room(int at, int stride, int records) => new[] { itemAt, combatAt, characterAt, templateAt }.Where(x => x > at).DefaultIfEmpty(int.MaxValue).Min() is var next
            ? Math.Min(records, (int)Math.Min(next - (long)at, int.MaxValue) / stride) * stride : 0;
        var items = Observed(ram, itemAt, Room(itemAt, 21, 400));
        var combat = Observed(ram, combatAt, Room(combatAt, 58, 42));
        var characters = Observed(ram, characterAt, Room(characterAt, 71, 20));
        var templates = Observed(ram, templateAt, 1000 * 20);
        var catalog = Observed(ram, WorldRam.Catalog, WorldRam.CatalogBytes);
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        var store = new ObjectStore(library.ReadObjectLayout(), catalog, [items, combat, null, characters, templates]);
        var registers = new WorldRegisters();
        foreach (var (slot, linear, width) in WorldRam.NameCells)
        {
            if (ram.Covers(linear, width))
            {
                registers.Write(slot, (int)ram.Integer(linear, width, true, $"name slot 0x{slot:X2}"));
            }
        }
        var actorBytes = Observed(ram, WorldRam.Ds(WorldRam.ActorTableAt), ActorTable.Capacity * ActorTable.RecordSize);
        var actors = new ActorTable(actorBytes);
        short Word(int offset) => ram.Covers(Ds(offset), 2) ? (short)ram.Integer(Ds(offset), 2, true, $"DS:{offset:X}") : (short)-1;
        GameWorld world;
        OrderTable? orders = null;
        PathTable? paths = null;
        VisibleObjects? visible = null;
        byte[]? grid = null;
        var gridAt = 0;
        if (full)
        {
            var lists = new CatalogFreeLists(store);
            lists.Restore(Word(0x4D70), Word(0x4D72), Word(0x4D74), Word(0x4C48), Word(0x4C4A));
            orders = new OrderTable(Observed(ram, Far.Image(0x3972, 0x8A6), OrderTable.Slots * OrderTable.RecordSize), Word(0x4D78), Observed(ram, Ds(0x4C4E), OrderTable.Slots * OrderTable.HeaderSize));
            paths = new PathTable(Observed(ram, Far.Image(0x3972, 0x366), PathTable.Slots * PathTable.RecordSize));
            var visibleAt = ram.Covers(Ds(0x6690), 4) ? Far.Linear(ram.Integer(Ds(0x6690), 4, false, "the visible records pointer")) : 0;
            visible = new VisibleObjects(Observed(ram, visibleAt, VisibleObjects.Capacity * VisibleObjects.RecordSize))
            {
                Count = Word(0x1F72), ScanCursor = Word(0x57C8), ScanStart = Word(0x57CA),
            };
            visible.LoadWindow(Word(0x574A), Word(0x5748), Word(0x5746), Word(0x5744));
            var resolver = new OrderSlotResolver(store, actors, orders, lists, visible, registers, NoEffectReferences.Instance);
            if (ram.Covers(Ds(0x556), 4) && ram.Integer(Ds(0x556), 4, false, "the grid pointer") != 0)
            {
                gridAt = Far.Linear(ram.Integer(Ds(0x556), 4, false, "the grid pointer"));
                grid = Observed(ram, gridAt, RegionGrid.Cells);
            }
            world = new GameWorld(store, actors, registers, new TriggerTable(8), new LoggedScriptWorld(log ?? (_ => { })), resolver)
            {
                Map = grid is null ? null : new RegionGrid(grid),
                Paths = paths,
                Effects = effects?.Invoke(c),
            };
            var tiles = world.Placer.PartyTiles;
            for (var member = 0; member < tiles.Length; member++)
            {
                tiles[member] = (Word(0x546 + 4 * member), Word(0x548 + 4 * member));
            }
            (world.Engine.View.X, world.Engine.View.Y) = (Word(0x1178), Word(0x117A));
            world.Engine.Animations.CommandsEnabled = Word(0x1F80) != 0;
            world.Engine.Animations.ResourcesEnabled = Word(0x1F82) != 0;
            world.Engine.Input.UpdateMode = Word(0x11B8);
            world.Engine.Animations.Clock = ram.Covers(Ds(0x11D6), 4) ? (uint)ram.Integer(Ds(0x11D6), 4, false, "the clock DS:11D6") : 0;
        }
        else
        {
            world = new GameWorld(store, actors, registers, new TriggerTable(8), new LoggedScriptWorld(log ?? (_ => { }))) { Effects = effects?.Invoke(c) };
        }
        store.FreeItemRecord = Word(0x4D76);
        world.Resolver.FreeLists.Restore(Word(0x4D70), Word(0x4D72), Word(0x4D74), Word(0x4C48), Word(0x4C4A));
        return new Batch23Rig
        {
            World = world, State = state, Case = c, Items = items, Combat = combat, Characters = characters, Templates = templates,
            ItemAt = itemAt, CombatAt = combatAt, CharacterAt = characterAt, TemplateAt = templateAt,
            Orders = orders, Paths = paths, Visible = visible, Grid = grid, GridAt = gridAt, ActorBytes = actorBytes,
        };
    }

    /// <summary>A span the C# holds against the original's exit bytes; only bytes the exit observed are compared.</summary>
    public void Compare(string what, ReadOnlySpan<byte> ours, int linear)
    {
        Homed.Add((linear, linear + ours.Length));
        var exit = State.Exit;
        var found = 0;
        for (var i = 0; i < ours.Length && found < 8; i++)
        {
            if (exit.Covers(linear + i, 1) && exit.Bytes[linear + i] != ours[i])
            {
                Differences.Add($"{what} +{i:X} (at {linear + i:X5}): original {exit.Bytes[linear + i]:X2}, C# {ours[i]:X2}");
                found++;
            }
        }
    }

    public void Cell(string what, int offset, long ours)
    {
        Homed.Add((Ds(offset), Ds(offset) + 2));
        if (!State.Exit.Covers(Ds(offset), 2))
        {
            return;
        }
        var theirs = State.Exit.Integer(Ds(offset), 2, true, what);
        if (theirs != (short)ours)
        {
            Differences.Add($"{what} DS:{offset:X}: original {theirs}, C# {(short)ours}");
        }
    }

    /// <summary>A word of the image at a linear address.</summary>
    public void WordAt(string what, int linear, long ours)
    {
        Homed.Add((linear, linear + 2));
        if (State.Exit.Covers(linear, 2) && State.Exit.Integer(linear, 2, true, what) != (short)ours)
        {
            Differences.Add($"{what} at {linear:X5}: original {State.Exit.Integer(linear, 2, true, what)}, C# {(short)ours}");
        }
    }

    public void CompareObjects()
    {
        Compare("the object catalog", World.Objects.Catalog.ToArray(), WorldRam.Catalog);
        Compare("the item pool", Items, ItemAt);
        Compare("the combat pool", Combat, CombatAt);
        Compare("the character pool", Characters, CharacterAt);
        var lists = World.Resolver.FreeLists;
        Cell("order slot head", 0x4D70, lists.Head(CatalogList.OrderSlots));
        Cell("reserved head", 0x4D72, lists.Head(CatalogList.Reserved));
        Cell("actors head", 0x4D74, lists.Head(CatalogList.Actors));
        Cell("reserved count", 0x4C48, lists.Count(CatalogList.Reserved));
        Cell("actors count", 0x4C4A, lists.Count(CatalogList.Actors));
        Cell("first free item record DS:4D76", 0x4D76, World.Objects.FreeItemRecord);
    }

    /// <summary>The order, path, actor, visible-object and grid cells of a full world.</summary>
    /// <param name="ignoreStackTail">the path record's step list is copied whole from a stack buffer the original does not clear: the bytes after the 0xFF terminator are
    /// whatever the stack held, so they are taken from the original's exit state (and counted in <see cref="IgnoredTail"/>)</param>
    public void CompareFull(bool ignoreStackTail = false)
    {
        CompareObjects();
        Compare("the order records", Orders!.Records.ToArray(), Far.Image(0x3972, 0x8A6));
        Compare("the order headers", Orders.Headers.ToArray(), Ds(0x4C4E));
        Cell("the active order head DS:4D78", 0x4D78, Orders.Head);
        var paths = Paths!.Records.ToArray();
        if (ignoreStackTail)
        {
            for (var slot = 0; slot < PathTable.Slots; slot++)
            {
                var at = Far.Image(0x3972, 0x366) + slot * PathTable.RecordSize;
                var end = Array.IndexOf(paths, PathTable.NoDirection, slot * PathTable.RecordSize, PathTable.StepCapacity) is var t and >= 0 ? t + 1 : slot * PathTable.RecordSize + PathTable.StepCapacity;
                for (var i = end; i < slot * PathTable.RecordSize + PathTable.StepCapacity; i++)
                {
                    if (State.Exit.Covers(at + i - slot * PathTable.RecordSize, 1) && paths[i] != State.Exit.Bytes[at + i - slot * PathTable.RecordSize])
                    {
                        paths[i] = State.Exit.Bytes[at + i - slot * PathTable.RecordSize];
                        IgnoredTail++;
                    }
                }
            }
        }
        Compare("the path records", paths, Far.Image(0x3972, 0x366));
        Compare("the actor table", ActorBytes, Ds(WorldRam.ActorTableAt));
        Cell("the draw cursor DS:57C8", 0x57C8, Visible!.ScanCursor);
        Cell("the range start DS:57CA", 0x57CA, Visible.ScanStart);
        Cell("the visible count DS:1F72", 0x1F72, Visible.Count);
        if (Grid is not null)
        {
            Compare("the region grid", Grid, GridAt);
        }
    }

    /// <summary>The writes that changed a byte and lie in no compared cell.</summary>
    public List<string> Unhomed(params (int Start, int End)[] more) => [.. State.Writes()
        .Where(w => Enumerable.Range(0, w.After.Length).Any(i => w.Before[i] != w.After[i] && !Homed.Concat(more).Any(h => h.Start <= w.Linear + i && w.Linear + i < h.End)))
        .Select(w => $"{w.Linear:X5}[{w.After.Length}]")];
}
