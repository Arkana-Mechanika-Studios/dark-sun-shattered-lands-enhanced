using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// the recorded function entries, the World functions: each captured call is loaded into the C# from typed fields
/// (<see cref="WorldEntryCase"/>), run through the ported method or the smallest seam that exposes it, and compared with the original's exit
/// state: the returned value and every cell the C# holds. A state whose private objects are missing returns early with the reason; a cell
/// the original writes that the C# has no field for is named in the test output (<see cref="Projection.Homeless"/>).
/// </summary>
public sealed partial class WorldEntryReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    /// <summary>A function's replay: registers its projected cells and returns the difference in the returned value, or null.</summary>
    private delegate string? Handler(WorldEntryCase c, Projection p);

    private static readonly Dictionary<int, Handler> Handlers = new()
    {
        [0x9247] = (c, p) => Dispatch(c, p, tile: true),
        [0x938E] = (c, p) => Dispatch(c, p, tile: false),
        [0xE987] = RouteLength,
        [0xEB12] = ClearPlan,
        [0x198A1] = (c, p) => GridFlag(c, p, set: true),
        [0x1992E] = (c, p) => GridFlag(c, p, set: false),
        [0x199A9] = PartyMarks,
        [0x1D56C] = ResumeInput,
        [0x1F537] = (c, p) => Pop(c, p, CatalogList.Actors),
        [0x1FC70] = (c, p) => Pop(c, p, CatalogList.Reserved),
        [0x26B6C] = MarkRectangle,
        [0x1AF10] = ActorStep,
        [0x1E8E4] = AnimationPass,
        [0x1D54C] = (c, p) => InputMode(c, p, save: true),
        [0x1D597] = (c, p) => InputMode(c, p, save: false),
        [0x24F1F] = CommandStep,
        [0x256D9] = ActorAnimate,
        [0x25A0C] = StepPass,
        [0x23336] = EngineInit,
        // batches 11 and 12: the handlers are in WorldEntryReplayTests.Batches1112.cs
        [0x1E5F9] = ScreenDirectionOf,
        [0x1F84A] = OrderKind,
        [0x221EE] = ClearSyncMarks,
        [0x6A700] = (c, p) => PartyJoinLeave(c, join: true),
        [0x6A710] = (c, p) => PartyJoinLeave(c, join: false),
        [0x6B07D] = PartyAiClear,
        [0x1F545] = PassHours,
        [0x5DD71] = (c, p) => SpellList(c, learnable: true),
        [0x5DE88] = (c, p) => SpellList(c, learnable: false),
        [0x6AA2D] = StatRoll,
        [0x812E9] = Census,
        [0x281C0] = ClockStart,
        [0x6AF15] = CatalogReset,
        [0x6A9EC] = SkillRoll,
    };

    public static IEnumerable<object[]> States() => Index.Functions
        .Where(f => f.Backend == "fequiv_rt" && f.Subsystem == "World" && Handlers.ContainsKey(f.FileOffset) && (f.Batch is "cr17-entry-batch04" or "cr17-entry-batch06" || f.Batch == "cr17-entry-batch07" && f.FileOffset != 0x938E || f.Batch is "cr17-entry-batch11" or "cr17-entry-batch12"))
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Fact]
    public void TheIndexNamesTheFourteenWorldFunctionsOfBatchesFourAndSix()
    {
        var world = Index.Functions.Where(f => f.Subsystem == "World" && f.Batch is "cr17-entry-batch04" or "cr17-entry-batch06").ToList();
        Assert.Equal([0x9247, 0x938E, 0xE987, 0xEB12, 0x198A1, 0x1992E, 0x199A9, 0x1AF10, 0x1E8E4, 0x1F537, 0x26B6C, 0x1D56C, 0x1FC70, 0x23336],
            world.Select(f => f.FileOffset));
        Assert.All(world, f => Assert.Equal(4, f.Cases.Count));
    }

    [Fact]
    public void TheIndexNamesBatchSevensTenFunctionsWithFourStatesEach()
    {
        // 0x938E and 0x9400 (the box dispatcher and its matcher-runner) replay with a script machine, 0xA86B (EndCompare) in Cr17EntryReplayTests, the rest here
        var seven = Index.Functions.Where(f => f.Batch == "cr17-entry-batch07").ToList();
        Assert.Equal([0x938E, 0x9400, 0xA86B, 0x1D54C, 0x1D56C, 0x1D597, 0x1E8E4, 0x24F1F, 0x256D9, 0x25A0C], seven.Select(f => f.FileOffset));
        Assert.All(seven, f => Assert.Equal(4, f.Cases.Count));
        Assert.All(seven.Where(f => f.FileOffset is not (0x938E or 0x9400 or 0xA86B)), f => Assert.True(Handlers.ContainsKey(f.FileOffset)));
    }

    [Fact]
    public void AWrongAnimationCellIsReportedAsADifference()
    {
        var (state, missing) = Index.Open("sub_2FB1F", "b07-f024f1f-state00");
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        // the original's exit has the stepped actor's animation tick one off (the actor table cell DS:6694 + 32 * 259 + 0x1C)
        var bytes = (byte[])state.Exit.Bytes.Clone();
        bytes[WorldRam.Ds(WorldRam.ActorTableAt + 32 * 259 + 0x1C)]++;
        var (_, difference) = Run(state.With(exit: state.Exit.WithBytes(bytes)));
        Assert.Contains("the actor table differs", difference);
    }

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
        var (projection, difference) = Run(state);
        output.WriteLine($"{function} {id}: {difference ?? "equal"}; written cells with no C# home: [{string.Join(", ", projection.HomelessNames)}]");
        Assert.Null(difference);
    }

    public static IEnumerable<object[]> TriggerStates() => Index.Functions
        .Where(f => f.Backend == "fequiv_rt" && f.Batch == "cr17-entry-batch07" && f.FileOffset is 0x938E or 0x9400)
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    /// <summary>The name cells a world's registers live in: the script machine's, bound when the machine exists.</summary>
    private sealed class BoundNames : IScriptNames
    {
        public IScriptNames? Machine { get; set; }
        public int Read(int slot) => Machine!.Read(slot);
        public void Write(int slot, int value) => Machine!.Write(slot, value);
    }

    /// <summary>
    /// Batch 7's box states: the matcher found the node and the script ran (chunk 137 entry 3013, the player's cached script). The machine, the world's
    /// registers and the trigger table are the entry state's; the dispatcher (0x938E) or the matcher-runner (0x9400) is run on them, the script executes
    /// through the machine, and the returned byte, every machine cell, the trigger table and the event cells are compared with the original's exit.
    /// </summary>
    [Theory]
    [MemberData(nameof(TriggerStates))]
    public void ABoxTriggerThatRanAScriptReplaysToTheOriginalsExitState(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        if (GameDirectory.Locate() is null)
        {
            output.WriteLine("not replayed: no game folder (the script chunks come from GPLDATA.GFF)");
            return;
        }
        var (outcome, homeless) = ReplayBox(state);
        output.WriteLine($"{function} {id}: {outcome ?? "equal"}; writes to cells the C# does not model: [{homeless}]");
        Assert.Null(outcome);
    }

    private static (string? Outcome, string Homeless) ReplayBox(EntryState state)
    {
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(GameDirectory.Locate()!, "GPLDATA.GFF"))));
        var loaded = VmEntryCase.Build(state, library, TriggerEntryCells.Homes(state));
        Assert.True(loaded.Refusal is null, $"{state.Id}: {loaded.Refusal}");
        var c = new WorldEntryCase(state);
        var names = new BoundNames();
        var table = TriggerEntryCells.Table(state);
        var world = c.World(table, names);
        var head = (short)c.Argument(0, far: false);
        Func<ScriptMachine, string?> call = machine =>
        {
            names.Machine = machine.Names;
            var events = new ScriptEvents(machine, world) { Enabled = c.Word(Far.Image(0x377C, 0xB), "the script gate 377C:000B") == 2 };
            bool ran;
            if (state.FileOffset == 0x938E)
            {
                ran = events.BoxDispatch(head, c.Argument(1, false), (short)c.Argument(2, false), (short)c.Argument(3, false), (short)c.Argument(4, false));
            }
            else
            {
                // orig: sub_14000 reads the event cells: the x at 377B:0003, the y at DS:427A, the priority at 377B:0001
                ran = events.RunBox(head, c.Signed(WorldRam.Events(3), "the event x 377B:0003"), c.Signed(WorldRam.Ds(0x427A), "the event y DS:427A"),
                    c.Signed(WorldRam.Events(1), "the event priority 377B:0001"));
            }
            return Returned("whether a script ran", state.ReturnedEax & 0xFF, ran ? 1 : 0) ?? TriggerEntryCells.Compare(state, table);
        };
        var outcome = new ScriptVmReplayTests.Case(loaded.Case, loaded.Pool, library) { World = world }.Run(state.FileOffset, [], null, call);
        return (outcome, string.Join(", ", loaded.WritesWithoutHome));
    }

    private static EntryState WithReturnedFlipped(EntryState state)
    {
        var text = new System.Text.RegularExpressions.Regex("\"eax\":([0-9]+)").Replace(state.Payload.GetRawText(), m => "\"eax\":" + (long.Parse(m.Groups[1].Value) ^ 1), 1);
        using var doc = System.Text.Json.JsonDocument.Parse(text);
        return new EntryState { Function = state.Function, FileOffset = state.FileOffset, Id = state.Id, Entry = state.Entry, Exit = state.Exit, Payload = doc.RootElement.Clone() };
    }

    [Fact]
    public void AWrongNameCellOrReturnedByteOfABoxStateIsReportedAsADifference()
    {
        var (state, missing) = Index.Open("sub_13F8E", "b07-f00938e-state01");
        if (state is null || GameDirectory.Locate() is null)
        {
            output.WriteLine("not replayed: " + (missing ?? "no game folder"));
            return;
        }
        // the original's exit has the event actor (3781:0367, name slot 0x26) one off
        var bytes = (byte[])state.Exit.Bytes.Clone();
        bytes[Far.Image(0x3781, 0x367)]++;
        Assert.NotNull(ReplayBox(state.With(exit: state.Exit.WithBytes(bytes))).Outcome);
        // and the returned byte flipped: the script did not run
        Assert.Contains("whether a script ran", ReplayBox(WithReturnedFlipped(state)).Outcome);
    }

    private static (Projection Projection, string? Difference) Run(EntryState state)
    {
        var projection = new Projection();
        var difference = Handlers[state.FileOffset](new WorldEntryCase(state), projection) ?? projection.Compare(state);
        return (projection, difference);
    }

    [Fact]
    public void AWrongExitByteIsReportedAsADifference()
    {
        var (state, missing) = Index.Open("sub_2A137", "b04-f01f537-state00");
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        // the original's exit has the actors' in-use count one off
        var bytes = (byte[])state.Exit.Bytes.Clone();
        bytes[WorldRam.Ds(0x4C4A)]++;
        var (_, difference) = Run(state.With(exit: state.Exit.WithBytes(bytes)));
        Assert.Contains("in-use count", difference);
        // a write the C# has no cell for is refused, not dropped
        var projection = new Projection();
        Assert.Contains("no cell", projection.Compare(state));
    }

    private static string? Returned(string what, long expected, long actual) =>
        expected == actual ? null : $"{what}: the C# returns {actual:X}, the original {expected:X}";

    // orig: sub_13E47 exe 0x9247 (tile) and sub_13F8E exe 0x938E (box): trigger_dispatch(head, actor, x, y, priority), near; the byte it returns is
    // whether a script ran. Its stores of the priority (377B:0001), the x argument (377B:0003) and the y argument (DS:427A) are cells the C# does not model.
    private static string? Dispatch(WorldEntryCase c, Projection p, bool tile)
    {
        var (head, actor, x, y, priority) = ((short)c.Argument(0, far: false), c.Argument(1, false), (short)c.Argument(2, false), (short)c.Argument(3, false),
            (short)c.Argument(4, false));
        var list = tile ? TriggerList.MoveTile : TriggerList.MoveBox;
        var world = c.World(c.Triggers(new Dictionary<TriggerList, short> { [list] = head }));
        // the machine is not reached: a match would run a script, which these captured calls do not do (the call list has only the matcher)
        var events = new ScriptEvents(null!, world) { Enabled = c.Word(Far.Image(0x377C, 0xB), "the script gate 377C:000B") == 2 };
        var ran = tile ? events.TileDispatch(head, actor, x, y, priority) : events.BoxDispatch(head, actor, x, y, priority);
        WorldEntryCase.RegisterCells(p, world.Registers, 0x21, 0x22, 0x23, 0x26, 0x27, 0x28);
        p.Homeless("event priority and x 377B:0001/0003", WorldRam.Events(1), 4);
        p.Homeless("event y DS:427A", WorldRam.Ds(0x427A), 2);
        return Returned("whether a script ran", c.State.ReturnedEax & 0xFF, ran ? 1 : 0);
    }

    private static RouteFrame Frame(WorldEntryCase c, int planAt)
    {
        var frame = new RouteFrame();
        LoadFrame(c, frame, planAt);
        return frame;
    }

    private static void LoadFrame(WorldEntryCase c, RouteFrame frame, int planAt)
    {
        var bytes = c.Bytes(WorldRam.Ds(planAt - 2 * RouteFrame.PlanAt), RouteFrame.Length * 2, "the path service's frame");
        for (var i = 0; i < RouteFrame.Length; i++)
        {
            frame.Words[i] = BitConverter.ToInt16(bytes, 2 * i);
        }
    }

    private static string? Words(Projection p, string name, RouteFrame frame, int planAt)
    {
        var bytes = new byte[RouteFrame.Length * 2];
        for (var i = 0; i < RouteFrame.Length; i++)
        {
            BitConverter.GetBytes(frame.Words[i]).CopyTo(bytes, 2 * i);
        }
        p.Cell(name, WorldRam.Ds(planAt - 2 * RouteFrame.PlanAt), bytes);
        return null;
    }

    // orig: sub_19587 exe 0x9587.. (RouteBuilder.RouteLength): the pointer is the route's first node, the frame's route words are 2 * RouteAt bytes on from its start
    private static string? RouteLength(WorldEntryCase c, Projection p)
    {
        var pointer = c.Argument(0, far: true);
        var builder = new RouteBuilder(Frame(c, pointer - (RouteFrame.RouteAt - RouteFrame.PlanAt) * 2), () => null);
        return Returned("the route length", c.ReturnedWord, builder.RouteLength());
    }

    // orig: sub_19712 exe 0xEB12 (RouteBuilder.ClearPlan): a pointer to the plan and the node count
    private static string? ClearPlan(WorldEntryCase c, Projection p)
    {
        var (pointer, count) = (c.Argument(0, far: true), c.Argument(1, far: true));
        var frame = Frame(c, pointer);
        new RouteBuilder(frame, () => null).ClearPlan(count);
        return Words(p, "the path service's frame", frame, pointer);
    }

    // orig: sub_244A1 exe 0x198A1 (flag 80 set) and sub_2452E exe 0x1992E (flag 80 clear): (x, y) far, the cell is DS:0556's grid + y * 128 + x
    private static string? GridFlag(WorldEntryCase c, Projection p, bool set)
    {
        var (grid, at) = c.Grid();
        var (x, y) = (c.Argument(0, far: true), c.Argument(1, far: true));
        if (set)
        {
            RegionGrid.SetFlag(grid, x, y, RegionGrid.Flag80);
        }
        else
        {
            RegionGrid.ClearFlag(grid, x, y, RegionGrid.Flag80);
        }
        if (grid is not null)
        {
            p.Cell("the region grid", at, grid.Bytes.ToArray());
        }
        return null;
    }

    // orig: sub_245A9 exe 0x199A9: the living party members' tiles get the occupied flags back (NoncombatWalk.PartyMarks)
    private static string? PartyMarks(WorldEntryCase c, Projection p)
    {
        var world = c.World();
        NoncombatWalk.PartyMarks(world, clear: false);
        if (world.Map is not null)
        {
            p.Cell("the region grid", c.Grid().At, world.Map.Bytes.ToArray());
        }
        return null;
    }

    // orig: sub_2816C exe 0x1D56C (InputControl.Resume): DS:11B8 is the current input mode, DS:4C25 the saved one
    private static string? ResumeInput(WorldEntryCase c, Projection p)
    {
        var input = new InputControl(NullRequestHost.Instance)
        {
            UpdateMode = c.Signed(WorldRam.Ds(0x11B8), "the input mode DS:11B8"),
            ControlMode = c.Signed(WorldRam.Ds(0x4C25), "the saved input mode DS:4C25"),
            CursorSource = c.Signed(WorldRam.Ds(0x4979), "the cursor source DS:4979"),
            CursorResource = c.Signed(WorldRam.Ds(0x497E), "the cursor resource DS:497E"),
        };
        input.Resume();
        p.Word("the input mode DS:11B8", WorldRam.Ds(0x11B8), input.UpdateMode);
        p.Word("the saved input mode DS:4C25", WorldRam.Ds(0x4C25), input.ControlMode);
        p.Word("the cursor resource DS:497E", WorldRam.Ds(0x497E), input.CursorResource);
        return null;
    }

    // orig: sub_2A137 exe 0x1F537 (the actors list, head DS:4D74, count DS:4C4A) and sub_2A870 exe 0x1FC70 (the reserved list, head DS:4D72, count DS:4C48):
    // sub_2A87E's pop, returning the handle; the catalog's index word of the handle popped is cleared
    private static string? Pop(WorldEntryCase c, Projection p, CatalogList list)
    {
        var store = c.Objects();
        var lists = new CatalogFreeLists(store);
        lists.Restore(c.Signed(WorldRam.Ds(0x4D70), "the order-slot head"), c.Signed(WorldRam.Ds(0x4D72), "the reserved head"),
            c.Signed(WorldRam.Ds(0x4D74), "the actors head"), c.Signed(WorldRam.Ds(0x4C48), "the reserved count"), c.Signed(WorldRam.Ds(0x4C4A), "the actors count"));
        var handle = lists.Pop(list);
        p.Cell("the object catalog", WorldRam.Catalog, store.Catalog.ToArray());
        p.Word("the order-slot list head DS:4D70", WorldRam.Ds(0x4D70), lists.Head(CatalogList.OrderSlots));
        p.Word("the reserved list head DS:4D72", WorldRam.Ds(0x4D72), lists.Head(CatalogList.Reserved));
        p.Word("the actors list head DS:4D74", WorldRam.Ds(0x4D74), lists.Head(CatalogList.Actors));
        p.Word("the reserved in-use count DS:4C48", WorldRam.Ds(0x4C48), lists.Count(CatalogList.Reserved));
        p.Word("the actors in-use count DS:4C4A", WorldRam.Ds(0x4C4A), lists.Count(CatalogList.Actors));
        return Returned("the handle", (short)c.ReturnedWord, (short)handle);
    }

    // orig: sub_3176C exe 0x26B6C (AnimationStepping.MarkRectangle): (actor, slot) far; the 10-byte record at DS:57D0 + slot * 10 is x, y, width, height, actor
    private static string? MarkRectangle(WorldEntryCase c, Projection p)
    {
        var world = c.World();
        world.Engine.Animations.CommandsEnabled = c.Word(WorldRam.Ds(0x1F80), "the animation gate DS:1F80") != 0;
        var stepping = new AnimationStepping(world, NullWorldUpdateHost.Instance, () => 0, _ => { })
        {
            TickPending = c.Word(WorldRam.Ds(0x1F7E), "the tick word DS:1F7E") != 0,
        };
        var (actor, slot) = (c.Argument(0, far: true), c.Argument(1, far: true));
        if (slot >= stepping.Rectangles.Count)
        {
            throw new WorldLoaderLimit($"the slot {slot} lies beyond the C# list");
        }
        var at = WorldRam.Ds(0x57D0 + 10 * slot);
        stepping.LoadRectangle(slot, new UpdateRect(c.Signed(at, "x"), c.Signed(at + 2, "y"), c.Signed(at + 4, "width"), c.Signed(at + 6, "height"), c.Word(at + 8, "actor")));
        stepping.MarkRectangle(actor, slot);
        var r = stepping.Rectangles[slot];
        p.Cell("the update rectangle", at, [.. new[] { r.X, r.Y, r.Width, r.Height, r.Actor }.SelectMany(v => BitConverter.GetBytes((short)v))]);
        return null;
    }

    /// <summary>The order path service's words, from the entry RAM, and its planning frame (the 1580 bytes of actor_run_order_path's stack frame) at a data-segment offset.</summary>
    private static void LoadPathService(WorldEntryCase c, GameWorld world, int frameBase)
    {
        var path = world.PathService;
        LoadFrame(c, path.Frame, frameBase + 2 * RouteFrame.PlanAt);
        path.Builder.Diagonal = c.Signed(WorldRam.Ds(0x1F8), "the diagonal word DS:01F8");
        path.Builder.Attempts = c.Signed(WorldRam.Ds(0x1FA), "the attempts word DS:01FA");
        path.Builder.SetFootprint(c.Signed(WorldRam.Ds(0x1650), "the footprint half width DS:1650"), c.Signed(WorldRam.Ds(0x1652), "the footprint depth DS:1652"));
        path.SelectedDirection = c.Signed(WorldRam.Ds(0x165B), "the selected direction DS:165B");
        path.LastFarPlan = (uint)c.Entry.Integer(WorldRam.Ds(0x164C), 4, false, "the last far plan DS:164C");
    }

    private static void PathServiceCells(Projection p, GameWorld world)
    {
        var path = world.PathService;
        p.Word("the diagonal word DS:01F8", WorldRam.Ds(0x1F8), path.Builder.Diagonal);
        p.Word("the attempts word DS:01FA", WorldRam.Ds(0x1FA), path.Builder.Attempts);
        p.Word("the footprint half width DS:1650", WorldRam.Ds(0x1650), path.Builder.Footprint.Half);
        p.Word("the footprint depth DS:1652", WorldRam.Ds(0x1652), path.Builder.Footprint.Depth);
        p.Word("the selected direction DS:165B", WorldRam.Ds(0x165B), path.SelectedDirection);
        p.Cell("the last far plan DS:164C", WorldRam.Ds(0x164C), BitConverter.GetBytes(path.LastFarPlan));
    }

    // orig: sub_25B10 exe 0x1AF10 (ActorStep.Run): (actor, x, y) far. The path service's planning memory is the stack frame of actor_run_order_path, 1580 bytes
    // at DS:F7F0 for these calls (the stale bytes it holds are read by the route copy); the path and order records, the footprint DS:1650/1652, the
    // diagonal and attempt words DS:01F8/01FA, the selected direction DS:165B and the marker 3931:0001 are the cells it leaves
    private static string? ActorStep(WorldEntryCase c, Projection p)
    {
        var world = c.FullWorld();
        var path = world.PathService;
        LoadPathService(c, world, 0xF7F0);
        var marker = Far.Image(0x3931, 1);
        var step = new Core.World.ActorStep(world) { Marker = c.Signed(marker, "the marker 3931:0001") };
        var result = step.Run(c.Argument(0, far: true), (short)c.Argument(1, far: true), (short)c.Argument(2, far: true));
        if (c.Grid().Grid is not null)
        {
            p.Cell("the region grid", c.Grid().At, world.Map!.Bytes.ToArray());
        }
        p.Cell("the path records", Far.Image(0x3972, 0x366), world.Paths.Records.ToArray());
        p.Cell("the order records", Far.Image(0x3972, 0x8A6), world.Orders.Records.ToArray());
        p.Word("the active order head DS:4D78", WorldRam.Ds(0x4D78), world.Orders.Head);
        p.Word("the diagonal word DS:01F8", WorldRam.Ds(0x1F8), path.Builder.Diagonal);
        p.Word("the attempts word DS:01FA", WorldRam.Ds(0x1FA), path.Builder.Attempts);
        p.Word("the footprint half width DS:1650", WorldRam.Ds(0x1650), path.Builder.Footprint.Half);
        p.Word("the footprint depth DS:1652", WorldRam.Ds(0x1652), path.Builder.Footprint.Depth);
        p.Word("the selected direction DS:165B", WorldRam.Ds(0x165B), path.SelectedDirection);
        p.Cell("the last far plan DS:164C", WorldRam.Ds(0x164C), BitConverter.GetBytes(path.LastFarPlan));
        p.Word("the marker 3931:0001", marker, step.Marker);
        return Returned("whether something was ordered", c.ReturnedWord, result);
    }

    private sealed class RecordingUpdateHost : IWorldUpdateHost
    {
        public List<string> Calls { get; } = [];
        public void PlaySound(byte sound) => Calls.Add($"sound {sound}");
        public void Introduced(int actor) => Calls.Add($"introduced {actor}");
        public void HuntArrived(int tileX, int tileY) => Calls.Add("hunt");
        public void Greeted(int actor, int target) => Calls.Add("greeted");
        public void Changed(IReadOnlyList<UpdateRect> rectangles) => Calls.Add($"changed {rectangles.Count}");
    }

    /// <summary>
    /// A full world with the animation cache and the bitmap cache (<see cref="WorldEntryCase.LoadAnimations"/>), the update rectangles, the tick word DS:1F7E
    /// and the active actor DS:4979, under a world update whose host records what the pass asks of it.
    /// </summary>
    private static (GameWorld World, WorldUpdate Update, RecordingUpdateHost Host) AnimationWorld(WorldEntryCase c)
    {
        // the trigger table of the entry state when it was observed (a step that ends runs the move event, which looks the tile up in it)
        var table = TriggerEntryCells.Table(c.State, observed: true);
        var world = c.FullWorld(table);
        c.LoadAnimations(world);
        world.Engine.Input.CursorSource = c.Signed(WorldRam.Ds(0x4979), "the active actor DS:4979");
        var host = new RecordingUpdateHost();
        var events = new ScriptEvents(null!, world) { Enabled = c.Word(Far.Image(0x377C, 0xB), "the script gate 377C:000B") == 2 };
        world.MovementHost = new ScriptMovementHost(events);
        var update = new WorldUpdate(world, events) { Host = host, TickPending = c.Word(WorldRam.Ds(0x1F7E), "the tick word DS:1F7E") != 0 };
        c.LoadRectangles(update.Stepping);
        // the planning frame of actor_run_order_path lies a fixed depth under the return address of the call (the pass, sub_306DC, sub_318B2 and the service's
        // own frame sit between): 0x678 bytes. Batch 7's state00 shows it: the stale output nodes the route copy read are DS:FC30..FC78, nodes 3 to 15 of a
        // frame at DS:F7CE, and its entry SP is DS:FE46
        LoadPathService(c, world, c.State.Payload.GetProperty("stack_frame").GetProperty("entry_sp").GetInt32() - 0x678);
        return (world, update, host);
    }

    /// <summary>
    /// The cells the animation pass family leaves: the tick word, the actor and visible records, the update rectangles, the active actor and (for a step that
    /// ends, which plans the actor's next one) the cells of the order path service, the move event's cells and the awareness pass's.
    /// </summary>
    private static void AnimationCells(WorldEntryCase c, Projection p, GameWorld world, WorldUpdate update)
    {
        p.Word("the tick word DS:1F7E", WorldRam.Ds(0x1F7E), update.TickPending ? 1 : 0);
        p.Cell("the actor table", WorldRam.Ds(WorldRam.ActorTableAt), world.Actors.Records.ToArray());
        p.Cell("the visible records", c.Pointer(WorldRam.Ds(0x6690), "the visible records pointer"), world.Resolver.Visible.Records.ToArray());
        p.Cell("the update rectangles", WorldRam.Ds(0x57D0), WorldEntryCase.Rectangles(update.Stepping));
        p.Word("the active actor DS:4979", WorldRam.Ds(0x4979), world.Engine.Input.CursorSource);
        p.Cell("the path records", Far.Image(0x3972, 0x366), world.Paths.Records.ToArray());
        p.Cell("the order records", Far.Image(0x3972, 0x8A6), world.Orders.Records.ToArray());
        p.Word("the active order head DS:4D78", WorldRam.Ds(0x4D78), world.Orders.Head);
        if (c.Grid().Grid is not null)
        {
            p.Cell("the region grid", c.Grid().At, world.Map!.Bytes.ToArray());
        }
        PathServiceCells(p, world);
        var visible = world.Resolver.Visible;
        p.Word("the draw cursor DS:57C8", WorldRam.Ds(0x57C8), visible.ScanCursor);
        p.Word("the range start DS:57CA", WorldRam.Ds(0x57CA), visible.ScanStart);
        p.Word("the view window least x DS:574A", WorldRam.Ds(0x574A), visible.Window.MinX);
        p.Word("the view window least y DS:5748", WorldRam.Ds(0x5748), visible.Window.MinY);
        p.Word("the view window greatest x DS:5746", WorldRam.Ds(0x5746), visible.Window.MaxX);
        p.Word("the view window greatest y DS:5744", WorldRam.Ds(0x5744), visible.Window.MaxY);
        WorldEntryCase.RegisterCells(p, world.Registers, 0x21, 0x22, 0x23, 0x26, 0x27, 0x28);
        p.Homeless("event priority and x 377B:0001/0003", WorldRam.Events(1), 4);
        p.Homeless("event y DS:427A", WorldRam.Ds(0x427A), 2);
        p.Homeless("the marker 3931:0001", Far.Image(0x3931, 1), 2);
    }

    // orig: sub_294E4 exe 0x1E8E4 (WorldUpdate.AnimationPass): (includeMoving) far; the pass over the actors, the redraw, and the completion of the steps that ended
    private static string? AnimationPass(WorldEntryCase c, Projection p)
    {
        var (world, update, _) = AnimationWorld(c);
        update.AnimationPass(c.Argument(0, far: true) != 0);
        AnimationCells(c, p, world, update);
        return null;
    }

    // orig: sub_2FB1F exe 0x24F1F (AnimationStepping.Step): (the actor's record, DS:6694 + 32 * actor, as a near pointer; the command record as a far pointer)
    private static string? CommandStep(WorldEntryCase c, Projection p)
    {
        var (world, update, _) = AnimationWorld(c);
        var record = c.Argument(0, far: true) - WorldRam.ActorTableAt;
        var command = c.Bytes(Far.Linear((long)c.Argument(2, far: true) << 16 | (uint)c.Argument(1, far: true)), 8, "the command record");
        update.Stepping.Step(record / ActorTable.RecordSize, command);
        AnimationCells(c, p, world, update);
        return record % ActorTable.RecordSize == 0 ? null : "the actor pointer is not on a record";
    }

    // orig: sub_302D9 exe 0x256D9 (AnimationStepping.Animate): (view x, view y, right, bottom, actor, rectangle index) far words; returns bit 1 (a rectangle) and bit 2 (in view)
    private static string? ActorAnimate(WorldEntryCase c, Projection p)
    {
        var (world, update, _) = AnimationWorld(c);
        var a = Enumerable.Range(0, 6).Select(i => c.Argument(i, far: true)).ToArray();
        var result = update.Stepping.Animate((short)a[0], (short)a[1], (short)a[2], (short)a[3], a[4], a[5]);
        AnimationCells(c, p, world, update);
        return Returned("the animation result", c.ReturnedWord, result);
    }

    // orig: sub_3060C exe 0x25A0C (AnimationStepping.Pass): (view x, view y, include moving, a near pointer to the changed word, mode); returns the rectangle count
    private static string? StepPass(WorldEntryCase c, Projection p)
    {
        var (world, update, _) = AnimationWorld(c);
        var a = Enumerable.Range(0, 5).Select(i => c.Argument(i, far: true)).ToArray();
        var count = update.Stepping.Pass((short)a[0], (short)a[1], a[2] != 0, out var changed, (short)a[4]);
        AnimationCells(c, p, world, update);
        p.Word("the changed word", WorldRam.Ds(a[3]), changed ? 1 : 0);
        return Returned("the rectangle count", c.ReturnedWord, count);
    }

    private static InputControl Input(WorldEntryCase c) => new(NullRequestHost.Instance)
    {
        UpdateMode = c.Signed(WorldRam.Ds(0x11B8), "the input mode DS:11B8"),
        ControlMode = c.Signed(WorldRam.Ds(0x4C25), "the saved input mode DS:4C25"),
        CursorSource = c.Signed(WorldRam.Ds(0x4979), "the cursor source DS:4979"),
        CursorResource = c.Signed(WorldRam.Ds(0x497E), "the cursor resource DS:497E"),
    };

    // orig: sub_2814C exe 0x1D54C (InputControl.SaveMode, matched) and sub_28197 exe 0x1D597 (InputControl.Set, matched): (mode) far
    private static string? InputMode(WorldEntryCase c, Projection p, bool save)
    {
        var input = Input(c);
        var mode = (short)c.Argument(0, far: true);
        if (save)
        {
            input.SaveMode(mode);
        }
        else
        {
            input.Set(mode);
        }
        p.Word("the input mode DS:11B8", WorldRam.Ds(0x11B8), input.UpdateMode);
        p.Word("the saved input mode DS:4C25", WorldRam.Ds(0x4C25), input.ControlMode);
        p.Word("the cursor resource DS:497E", WorldRam.Ds(0x497E), input.CursorResource);
        return null;
    }

    // orig: sub_2DF36 exe 0x23336 (WorldEngineInit.Run): 0 when the engine runs already (the word DS:1F80 is exactly 1)
    private static string? EngineInit(WorldEntryCase c, Projection p)
    {
        var world = c.World();
        var gate = c.Word(WorldRam.Ds(0x1F80), "the animation gate DS:1F80");
        world.Engine.Animations.CommandsEnabled = gate == 1;
        var result = new WorldEngineInit(world).Run();
        p.Word("the animation gate DS:1F80", WorldRam.Ds(0x1F80), world.Engine.Animations.CommandsEnabled ? 1 : 0);
        p.Cell("the actor table", WorldRam.Ds(WorldRam.ActorTableAt), world.Actors.Records.ToArray());
        return Returned("whether the engine started", c.ReturnedWord, result);
    }
}
