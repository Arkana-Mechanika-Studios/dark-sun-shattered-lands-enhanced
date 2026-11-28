using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// The object and actor World functions of the recorded function entries: the hit test in a view sub_25F2F exe 0x1B32F, the actor reclaim sub_2ED17 exe 0x24117,
/// the visible-list dropper sub_2EEAC exe 0x242AC and the overlay object reclaimer sub_7343B exe 0x69ECB. Every call is loaded from typed cells of the entry RAM (the
/// full world of <see cref="WorldEntryCase.FullWorld"/> over the player's object layout, with its animation and bitmap caches), run through the ported method and compared
/// with the original's exit state.
/// </summary>
public sealed class Batch21WorldReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private delegate string? Handler(WorldEntryCase c, Projection p, ObjectLayout layout);

    private static readonly Dictionary<int, Handler> Handlers = new()
    {
        [0x1B32F] = HitTest,
        [0x24117] = Reclaim,
        [0x242AC] = DropVisible,
        [0x69ECB] = DropObjects,
    };

    public static IEnumerable<object[]> States() => Index.Functions
        .Where(f => f.Backend == "fequiv_rt" && f.Batch == "cr17-entry-batch21" && Handlers.ContainsKey(f.FileOffset))
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Theory]
    [MemberData(nameof(States))]
    public void AWorldCallReplaysToTheOriginalsExitState(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        if (GameDirectory.Locate() is not { } folder)
        {
            output.WriteLine("not replayed: no game folder (the object layout comes from GPLDATA.GFF)");
            return;
        }
        var layout = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF")))).ReadObjectLayout();
        var projection = new Projection();
        var difference = Handlers[state.FileOffset](new WorldEntryCase(state), projection, layout) ?? projection.Compare(state);
        output.WriteLine($"{function} {id}: {difference ?? "equal"}; written cells with no C# home: [{string.Join(", ", projection.HomelessNames)}]");
        Assert.Null(difference);
    }

    [Fact]
    public void AWrongExitCellIsReportedAsADifference()
    {
        var (state, missing) = Index.Open("sub_2ED17", "b21-f024117-state00");
        if (state is null || GameDirectory.Locate() is not { } folder)
        {
            output.WriteLine("not replayed: " + (missing ?? "no game folder"));
            return;
        }
        var layout = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF")))).ReadObjectLayout();
        // the original's exit has the visible count (DS:1F72) one off
        var bytes = (byte[])state.Exit.Bytes.Clone();
        bytes[WorldRam.Ds(0x1F72)]++;
        var projection = new Projection();
        var changed = state.With(exit: state.Exit.WithBytes(bytes));
        var difference = Handlers[changed.FileOffset](new WorldEntryCase(changed), projection, layout) ?? projection.Compare(changed);
        Assert.Contains("visible count", difference);
    }

    private static string? Same(string what, long expected, long actual) => expected == actual ? null : $"{what}: the C# gives {actual:X}, the original {expected:X}";

    /// <summary>A full world over the player's layout with the animation and bitmap caches, the commands gate and the item pool; the removal has no screen.</summary>
    private static GameWorld World(WorldEntryCase c, ObjectLayout layout)
    {
        var world = c.FullWorld(TriggerEntryCells.Table(c.State, observed: true), layout);
        c.LoadAnimations(world);
        // the item records' free head DS:4D76, which the object store holds
        world.Objects.FreeItemRecord = c.Signed(WorldRam.Ds(0x4D76), "the free item record DS:4D76");
        world.RemovalServices = NullRemovalServices.Instance;
        return world;
    }

    /// <summary>The cells the removal family leaves: the actor and visible records, the catalog and its free lists, the pools and the order records.</summary>
    private static void RemovalCells(WorldEntryCase c, Projection p, GameWorld world)
    {
        p.Cell("the actor table", WorldRam.Ds(WorldRam.ActorTableAt), world.Actors.Records.ToArray());
        var visible = world.Resolver.Visible;
        p.Cell("the visible records", c.Pointer(WorldRam.Ds(0x6690), "the visible records pointer"), visible.Records.ToArray());
        p.Word("the visible count DS:1F72", WorldRam.Ds(0x1F72), visible.Count);
        p.Cell("the object catalog", WorldRam.Catalog, world.Objects.Catalog.ToArray());
        var lists = world.Resolver.FreeLists;
        p.Word("order slot head DS:4D70", WorldRam.Ds(0x4D70), lists.Head(CatalogList.OrderSlots));
        p.Word("reserved head DS:4D72", WorldRam.Ds(0x4D72), lists.Head(CatalogList.Reserved));
        p.Word("actors head DS:4D74", WorldRam.Ds(0x4D74), lists.Head(CatalogList.Actors));
        p.Word("reserved count DS:4C48", WorldRam.Ds(0x4C48), lists.Count(CatalogList.Reserved));
        p.Word("actors count DS:4C4A", WorldRam.Ds(0x4C4A), lists.Count(CatalogList.Actors));
        p.Word("free item record head DS:4D76", WorldRam.Ds(0x4D76), world.Objects.FreeItemRecord);
        p.Cell("the order records", Far.Image(0x3972, 0x8A6), world.Orders.Records.ToArray());
        p.Cell("the order headers", WorldRam.Ds(0x4C4E), world.Orders.Headers.ToArray());
        p.Word("the active order head DS:4D78", WorldRam.Ds(0x4D78), world.Orders.Head);
        p.Cell("the item pool", c.Pointer(WorldRam.Ds(0x165D), "the item pool pointer"), world.Objects.Pool(ObjectKind.Item)!);
        p.Cell("the combat pool", c.Pointer(WorldRam.Ds(0x1665), "the combat pool pointer"), world.Objects.Pool(ObjectKind.Combatant)!);
        p.Cell("the character pool", c.Pointer(WorldRam.Ds(0x1661), "the character pool pointer"), world.Objects.Pool(ObjectKind.Character)!);
        var cache = world.Engine.Animations.Cache!;
        for (var slot = 0; slot < AnimationCache.Slots; slot++)
        {
            var at = WorldRam.Ds(0x6450 + 9 * slot);
            p.Cell($"animation slot {slot} use count and resource", at, [(byte)cache.References(slot), .. BitConverter.GetBytes((ushort)cache.Resource(slot))]);
            p.Cell($"animation slot {slot} command count", at + 7, BitConverter.GetBytes((ushort)cache.CommandCount(slot)));
        }
        if (c.Grid().Grid is not null)
        {
            p.Cell("the region grid", c.Grid().At, world.Map!.Bytes.ToArray());
        }
        // the object search's latches the release leaves (the last field type 377C:0005, the last field address DS:42C8 and error DS:42D0): the C# keeps no far address
        p.Homeless("the last field type 377C:0005", Far.Image(0x377C, 5), 1);
        p.Homeless("the last field address and error DS:42C8", WorldRam.Ds(0x42C8), 10);
    }

    // orig: sub_25F2F exe 0x1B32F (ObjectAtPoint.FindInView, matched C seg 1587): six unused words, then the point as one dword (x low, y high); the answer is sub_30752's AX, the
    // owner of the topmost sprite under the point; the walk leaves the draw cursor DS:57C8 and the range start DS:57CA
    private static string? HitTest(WorldEntryCase c, Projection p, ObjectLayout layout)
    {
        var world = World(c, layout);
        var point = c.Argument(6, far: true) | (c.Argument(7, far: true) << 16);
        var found = new ObjectAtPoint(world, new RamBitmapData(c)).FindInView(point);
        var visible = world.Resolver.Visible;
        p.Word("the draw cursor DS:57C8", WorldRam.Ds(0x57C8), visible.ScanCursor);
        p.Word("the range start DS:57CA", WorldRam.Ds(0x57CA), visible.ScanStart);
        p.Word("the view window least x DS:574A", WorldRam.Ds(0x574A), visible.Window.MinX);
        p.Word("the view window least y DS:5748", WorldRam.Ds(0x5748), visible.Window.MinY);
        p.Word("the view window greatest x DS:5746", WorldRam.Ds(0x5746), visible.Window.MaxX);
        p.Word("the view window greatest y DS:5744", WorldRam.Ds(0x5744), visible.Window.MaxY);
        // the word the memory manager stamps when the sprite's bitmap is made resident (sub_3096A -> the resource call res:20752): the host's memory, not the world's
        p.Homeless("the resident bitmap's stamp 1CA34", 0x1CA34, 2);
        return Same("AX", c.ReturnedWord, (ushort)found);
    }

    /// <summary>The bitmap resources of the bitmap cache (records at 3E60:0000: the id word and the far pointer at +0A), as far as the bundle observed them.</summary>
    private sealed class RamBitmapData(WorldEntryCase c) : IBitmapData
    {
        public byte[]? Resource(int bitmap)
        {
            var used = c.Word(WorldRam.Ds(0x1F84), "the bitmap slots in use DS:1F84");
            for (var slot = 0; slot < used; slot++)
            {
                if (c.Word(WorldEntryCase.BitmapRecord(slot), "a bitmap slot's id") != bitmap)
                {
                    continue;
                }
                var at = Far.Linear(c.Entry.Integer(WorldEntryCase.BitmapRecord(slot) + 0xA, 4, false, "a bitmap slot's data pointer"));
                var length = 0;
                for (var step = 1 << 20; step > 0; step >>= 1)
                {
                    if (at + length + step <= c.Entry.Bytes.Length && c.Entry.Covers(at, length + step))
                    {
                        length += step;
                    }
                }
                return c.Entry.Read(at, length, "the bitmap resource");
            }
            return null;
        }
    }

    // orig: sub_2ED17 exe 0x24117 (ActorRemoval.Reclaim): (actor, repaint, mode) far; AX is 1 when the actor was released
    private static string? Reclaim(WorldEntryCase c, Projection p, ObjectLayout layout)
    {
        var world = World(c, layout);
        var released = world.Removal.Reclaim(c.Argument(0, far: true), c.Argument(1, far: true), c.Argument(2, far: true));
        RemovalCells(c, p, world);
        return Same("AX", c.ReturnedWord & 0xFF, released ? 1 : 0);
    }

    // orig: sub_2EEAC exe 0x242AC (VisibleDropper.DropVisible): (class, any distance, remove at once) far
    private static string? DropVisible(WorldEntryCase c, Projection p, ObjectLayout layout)
    {
        var world = World(c, layout);
        new VisibleDropper(world).DropVisible(c.Argument(0, far: true), c.Argument(1, far: true), c.Argument(2, far: true));
        RemovalCells(c, p, world);
        return null;
    }

    // orig: sub_7343B exe 0x69ECB (ObjectReclaimer.DropObjects): (level, kind) far
    private static string? DropObjects(WorldEntryCase c, Projection p, ObjectLayout layout)
    {
        var world = World(c, layout);
        new ObjectReclaimer(world.Objects, world.Actors, world.Resolver.Visible, world.Registers, world.Removal, NoReclaimer.Instance)
            .DropObjects(c.Argument(0, far: true), c.Argument(1, far: true));
        RemovalCells(c, p, world);
        return null;
    }
}
