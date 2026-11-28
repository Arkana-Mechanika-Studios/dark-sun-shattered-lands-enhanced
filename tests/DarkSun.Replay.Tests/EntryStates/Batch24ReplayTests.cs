using DarkSun.Content;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// the recorded function entries, the PartyScreens and InventoryParts functions: the action window's close sub_691A0 (exe 0x5F260) and its callback's close event sub_691F7 (0x5F2B7),
/// the command bar's hover callback sub_6B91D (0x61CBD) and help line sub_6BB1A (0x61EBA), the item hover text sub_772EA (0x6E12A) and the secondary owner's cell callback sub_8A8E0
/// (0x82F20). The original's states run over cached or occluded displays: the help line is a cache hit (the sum DS:5435 equals the text's), the windows are objects of the
/// window manager's heap the C# does not hold. Each replay compares every cell the C# models and names the ranges of the window manager's own records it does not (<see cref="Projection.Homeless"/>);
/// no pixel claim is made. The Powers pair is in Batch24PowersReplayTests.
/// </summary>
public sealed class Batch24ReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private static int Ds(int offset) => Far.Image(0x4356, offset);

    public static IEnumerable<object[]> States(int offset) => Index.Functions.Where(f => f.Backend == "fequiv_rt" && f.Batch == "cr17-entry-batch24" && f.FileOffset == offset)
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    public static IEnumerable<object[]> CloseStates() => States(0x5F260);

    public static IEnumerable<object[]> MenuStates() => States(0x5F2B7);

    public static IEnumerable<object[]> HoverStates() => States(0x61CBD);

    public static IEnumerable<object[]> HelpStates() => States(0x61EBA);

    public static IEnumerable<object[]> DescribeStates() => States(0x6E12A);

    public static IEnumerable<object[]> CellStates() => States(0x82F20);

    [Fact]
    public void TheIndexNamesBatchTwentyFoursEightFunctionsWithFourStatesEach()
    {
        var batch = Index.Functions.Where(f => f.Batch == "cr17-entry-batch24").ToList();
        Assert.Equal(8, batch.Count);
        Assert.Equal([0x5F260, 0x5F2B7, 0x61CBD, 0x61EBA, 0x6E12A, 0x7897B, 0x809A2, 0x82F20], batch.Select(f => f.FileOffset).Order());
        Assert.All(batch, f => Assert.Equal(4, f.Cases.Count));
    }

    private (PowersEntryCase? Case, EntryState? State) Open(string function, string id, int words)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return (null, null);
        }
        Assert.Null(state.ContractProblem());
        var c = PowersEntryCase.Load(state, words);
        Assert.Null(c.ExitProblem());
        return (c, state);
    }

    private static string? Same(string what, long expected, long actual) => expected == actual ? null : $"{what}: original {expected:X}, C# {actual:X}";

    private static byte[] ExecutableBytes(out string? missing)
    {
        missing = null;
        if (GameDirectory.Locate() is not { } game)
        {
            missing = "not replayed: no game folder (the interface texts come from DSUN.EXE)";
            return [];
        }
        return TestInputs.ReadGameFile(Path.Combine(game, "DSUN.EXE"));
    }

    private static string CString(EntryRam ram, int linear)
    {
        var text = new List<char>();
        for (var at = linear; ram.Covers(at, 1) && ram.Bytes[at] != 0; at++)
        {
            text.Add((char)ram.Bytes[at]);
        }
        return new string([.. text]);
    }

    /// <summary>The controls of a window object of the window manager's heap: its records of 30 bytes carry the tag at +4, the id at +8 and the four stored corner words at +0x10.</summary>
    private static GuiControls HeapControls(EntryRam ram, int window)
    {
        var records = new List<GuiControlRecord>();
        for (var at = window; at < window + 0x1800; at++)
        {
            if (!ram.Covers(at, 30) || ram.Bytes[at + 4] != (byte)'A' || ram.Bytes[at + 5] != (byte)'P' || ram.Bytes[at + 6] != (byte)'F' || ram.Bytes[at + 7] != (byte)'M')
            {
                continue;
            }
            short Word(int offset) => (short)ram.Integer(at + offset, 2, true, "a control word");
            var (left, top, right, bottom) = (Word(0x10), Word(0x12), Word(0x14), Word(0x16));
            records.Add(new GuiControlRecord(GuiControlTag.Apfm, Word(8), left, top, right - left + 1, bottom - top + 1, StoredRectangle: new GuiRectangle(left, top, right, bottom)));
        }
        return new GuiControls(records);
    }

    private sealed class Canvas(int left, int top, GuiControls? controls) : IWindowCanvas
    {
        public List<string> Calls { get; } = [];
        public int Left => left;
        public int Top => top;
        public GuiControls Controls => controls ?? throw new NotSupportedException("the state holds no control records");
        public GuiColors Colors => throw new NotSupportedException();
        public int TextColor => 0;
        public int ShadeColor => 0;
        public (int X, int Y) PointerPosition() => (0, 0);
        public void SetMode(int mode) { }
        public void FillRectangle(int l, int t, int r, int b, int color) => Calls.Add("FillRectangle");
        public void FormatText(int x, int y, string format, params object[] arguments) => Calls.Add("FormatText");
        public int TextWidth(string text) => 0;
        public void Present(int l, int t, int r, int b) => Calls.Add("Present");
        public void Redraw() => Calls.Add("Redraw");
        public void SetControlText(int control, string text) => Calls.Add($"SetControlText {control} \"{text}\"");
        public void SetTextBox(int control, string text) => Calls.Add("SetTextBox");
        public void Refresh() => Calls.Add("Refresh");
    }

    // the cells the window manager and the drawing keep for a window (the z-order records, its object in the heap, the clipping and update lists): nothing in the C# stands for them
    private static void WindowManager(Projection p)
    {
        p.Homeless("the window manager's list head 00FE:000B", 0x090EB, 4);
        p.Homeless("the window manager's cells DS:9E18..A374", Ds(0x9E18), 0xA374 - 0x9E18);
        p.Homeless("the window objects and their lists 7B13:0000..7C5F", 0x83230, 0x84700 - 0x83230);
    }

    private static void QueueCells(Projection p, InputQueue queue)
    {
        var cells = new byte[6];
        BitConverter.GetBytes(queue.Free).CopyTo(cells, 0);
        BitConverter.GetBytes(queue.Head).CopyTo(cells, 2);
        BitConverter.GetBytes(queue.Tail).CopyTo(cells, 4);
        p.Cell("the input queue DS:3CDC", Ds(0x3CDC), cells);
    }

    // the close of the object action window: the lifetime cells the C# owns are the window (3839:0000), the target DS:0844, the input queue DS:3CDC.. and the scene cells
    private (GameWorld World, InputQueue Queue, bool Held) CloseWorld(PowersEntryCase c)
    {
        var world = c.World();
        world.SceneMode = (short)c.Word(0x4356, 0x0BC9, "the scene mode DS:0BC9");
        world.WorldEnabled = c.Word(0x4356, 0x0BB6, "the world gate DS:0BB6") != 0;
        var queue = new InputQueue((short)c.Word(0x4356, 0x3CDA, "the queue capacity DS:3CDA"));
        queue.Restore((short)c.Word(0x4356, 0x3CDC, "free DS:3CDC"), (short)c.Word(0x4356, 0x3CDE, "head DS:3CDE"), (short)c.Word(0x4356, 0x3CE0, "tail DS:3CE0"), 0);
        var held = c.Ram.Integer(Far.Image(0x3839, 0), 4, false, "the window 3839:0000") != 0;
        world.ActionWindow.Window = held ? new Canvas(0, 0, null) : null;
        world.ActionWindow.Target = (short)c.Word(0x4356, 0x0844, "the target DS:0844");
        world.ActionWindow.FlushInput = queue.FlushInput;
        return (world, queue, held);
    }

    private static void CloseCells(Projection p, GameWorld world, InputQueue queue)
    {
        p.Cell("the window 3839:0000", Far.Image(0x3839, 0), new byte[4]);
        p.Word("the target DS:0844", Ds(0x0844), world.ActionWindow.Target);
        QueueCells(p, queue);
        p.Word("the scene mode DS:0BC9", Ds(0x0BC9), world.SceneMode);
        p.Word("the world gate DS:0BB6", Ds(0x0BB6), world.WorldEnabled ? 1 : 0);
        // DIVERGENCE (ActionWindow.Free): DS:11A4 is the host's; the original clears it with the window
        p.Homeless("the active window DS:11A4 (the host's)", Ds(0x11A4), 4);
        p.Homeless("the display hold DS:0BBD", Ds(0x0BBD), 4);
        WindowManager(p);
    }

    // orig: sub_691A0 exe 0x5F260 (ActionWindow.Close): sub_691AF (the window closed and forgotten, DS:0844 = 0x270F, the keyboard flush), then sub_27CC9 (GameWorld.ResumeScene)
    [Theory]
    [MemberData(nameof(CloseStates))]
    public void AnActionWindowCloseReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 0) is not { Case: { } c, State: { } state })
        {
            return;
        }
        var (world, queue, held) = CloseWorld(c);
        var closed = 0;
        world.ActionWindow.Closed = _ => closed++;
        world.ActionWindow.Close();
        var p = new Projection();
        CloseCells(p, world, queue);
        var outcome = held && closed != 1 ? "the C# did not close the window once" : p.Compare(state);
        output.WriteLine($"{function} {id}: window held {held}, closed {closed}, target {world.ActionWindow.Target:X}, scene {world.SceneMode}, queue free {queue.Free} -> {outcome ?? "equal"}; unmodelled: {string.Join("; ", p.HomelessNames)}");
        Assert.Null(outcome);
    }

    // orig: sub_691F7 exe 0x5F2B7 (ActionMenu.Message): the event 1 (close request) is sub_691A0 and the answer 0xFFFF
    [Theory]
    [MemberData(nameof(MenuStates))]
    public void AnActionMenuCloseRequestReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 12) is not { Case: { } c, State: { } state })
        {
            return;
        }
        Assert.Equal(1, c.Args[0]);
        var (world, queue, held) = CloseWorld(c);
        var menu = new ActionMenu(world, new ActionMenuServices(null!, null!, null!, null!, null!, null!, null!, null!, null!));
        var returned = menu.Message(GuiMessage.Of([.. c.Args.Select(w => (int)w)]));
        var p = new Projection();
        CloseCells(p, world, queue);
        var outcome = Same("AX", c.Ax, (ushort)returned) ?? p.Compare(state);
        output.WriteLine($"{function} {id}: event 1, window held {held}, answer {(short)returned} -> {outcome ?? "equal"}; unmodelled: {string.Join("; ", p.HomelessNames)}");
        Assert.Null(outcome);
    }

    // orig: sub_6B91D exe 0x61CBD (CommandBarWindow.Hover): the control 0x27D9 entered (action 2) clears the help line (a no-op once it shows the default, DS:497C = 1) and sets the input control mode 0,
    // whose cursor resource is the cell DS:497E
    [Theory]
    [MemberData(nameof(HoverStates))]
    public void ACommandBarEnterReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 12) is not { Case: { } c, State: { } state })
        {
            return;
        }
        var exe = ExecutableBytes(out var missing);
        if (missing is not null)
        {
            output.WriteLine(missing);
            return;
        }
        Assert.Equal(2, c.Args[2]);
        var world = c.World();
        world.InterfaceData = PartsData.FromExecutable(exe);
        world.HudText.DescriptionIsDefault = c.Word(0x4356, 0x497C, "DS:497C") == 1;
        world.Engine.Input.CursorResource = (short)c.Word(0x4356, 0x497E, "the cursor resource DS:497E");
        var barPointer = c.Ram.Integer(Far.Image(0x38CC, 0), 4, false, "the bar window 38CC:0000");
        Assert.NotEqual(0L, barPointer);
        var at = Far.Linear(barPointer);
        var canvas = new Canvas((short)c.Ram.Integer(at + 0x96, 2, true, "the window left"), (short)c.Ram.Integer(at + 0x98, 2, true, "the window top"), HeapControls(c.Ram, at));
        var bar = new CommandBarWindow(world) { Window = canvas, IsOpen = true };
        var returned = bar.Hover(GuiMessage.Of([.. c.Args.Select(w => (int)w)]));
        var p = new Projection();
        p.Word("the help line default DS:497C", Ds(0x497C), world.HudText.DescriptionIsDefault ? 1 : 0);
        p.Word("the cursor resource DS:497E", Ds(0x497E), world.Engine.Input.CursorResource);
        var outcome = Same("AX", c.Ax, (ushort)returned) ?? (canvas.Calls.Count == 0 ? null : "the C# drew on a help line the original found current") ?? p.Compare(state);
        output.WriteLine($"{function} {id}: control {c.Args[1]:X} entered, cursor {world.Engine.Input.CursorResource:X} -> {outcome ?? "equal"}");
        Assert.Null(outcome);
    }

    // orig: sub_6BB1A exe 0x61EBA (CommandBarWindow.ShowHelp(window, control, text)): sub_7914D, whose cache compares the text's sum with DS:5435 and returns when they agree
    [Theory]
    [MemberData(nameof(HelpStates))]
    public void ACachedHelpLineReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 5) is not { Case: { } c, State: { } state })
        {
            return;
        }
        var a = c.Args;
        var text = CString(c.Ram, Far.Linear(((long)a[4] << 16) | a[3]));
        var world = c.World();
        world.HudText.DescriptionSum = (short)c.Word(0x4356, 0x5435, "the description sum DS:5435");
        var canvas = new Canvas(0, 0, null);
        new CommandBarWindow(world).ShowHelp(canvas, a[2], text);
        var p = new Projection();
        p.Word("the description sum DS:5435", Ds(0x5435), world.HudText.DescriptionSum);
        var outcome = canvas.Calls.Count == 0 ? p.Compare(state) : "the C# drew a line the original found cached";
        output.WriteLine($"{function} {id}: control {a[2]:X}, text \"{text}\" (cached, sum {world.HudText.DescriptionSum}) -> {outcome ?? "equal"}");
        Assert.Null(outcome);
    }

    private sealed class Messages : IInventoryPresentation
    {
        public List<string> Lines { get; } = [];
        public void Message(string text) => Lines.Add(text);
        public void DrawCellFrame(int cell, int bitmap) { }
        public void DrawCellItem(int cell) { }
        public void DrawPortraits(int actor) { }
    }

    private static short TextSum(string text) => text.Aggregate((short)0, (sum, ch) => (short)(sum + (sbyte)(byte)ch));

    // the objects of the call as the item hover reads them (the item, template and name pools) and the interface texts of DSUN.EXE
    private Batch23Rig? ItemRig(string function, string id, int words, byte[] exe)
    {
        var rig = Batch23Rig.Build(Index, function, id, words, out var missing);
        if (rig is null)
        {
            output.WriteLine(missing);
            return null;
        }
        Assert.Null(rig.State.ContractProblem());
        Assert.Null(rig.Case.ExitProblem());
        var names = Batch23Rig.Observed(rig.State.Entry, Far.Linear(rig.State.Entry.Integer(Ds(0x166D), 4, false, "the name pool DS:166D")), 25 * 1500);
        rig.World.Objects.Load(ReadOnlySpan<byte>.Empty, new Dictionary<ObjectKind, byte[]> { [ObjectKind.Name] = names });
        rig.World.InterfaceData = PartsData.FromExecutable(exe);
        return rig;
    }

    private static byte[] Graph(EntryRam ram, long pointer) => Batch23Rig.Observed(ram, Far.Linear(pointer), InventoryState.GraphBytes);

    // orig: sub_772EA exe 0x6E12A (ItemHover.Describe(cell)): the text of the item in the character's cell goes to sub_772D1 -> sub_7914D, which finds its sum equal to DS:5435
    [Theory]
    [MemberData(nameof(DescribeStates))]
    public void AnItemHoverTextReplaysToTheOriginalsExitState(string function, string id)
    {
        var exe = ExecutableBytes(out var missing);
        if (missing is not null)
        {
            output.WriteLine(missing);
            return;
        }
        if (ItemRig(function, id, 1, exe) is not { } rig)
        {
            return;
        }
        var ram = rig.State.Entry;
        var state = rig.World.Inventory.State;
        state.SelectedActor = (short)rig.Case.Word(0x3931, 0x25B, "the selected actor 3931:025B");
        for (var k = 0; k < 4; k++)
        {
            if (ram.Covers(Ds(0x541A + 4 * k), 4) && ram.Integer(Ds(0x541A + 4 * k), 4, false, "a character graph pointer") != 0)
            {
                state.CharacterGraphs[k] = Graph(ram, ram.Integer(Ds(0x541A + 4 * k), 4, false, "a character graph pointer"));
            }
        }
        var cellMap = Far.Linear(ram.Integer(Ds(0x540C), 4, false, "the cell map DS:540C"));
        for (var k = 0; k < InventoryState.Cells; k++)
        {
            state.CellMap[k] = ram.Covers(cellMap + 2 * k, 2) ? (short)ram.Integer(cellMap + 2 * k, 2, true, "a cell word") : (short)-1;
        }
        var messages = new Messages();
        rig.World.Inventory.Presentation = messages;
        var cell = rig.Case.Args[0];
        var text = rig.World.ItemHover.Describe(cell);
        rig.CompareObjects();
        var sum = (short)rig.Case.Word(0x4356, 0x5435, "the description sum DS:5435");
        if (TextSum(text) != sum)
        {
            rig.Differences.Add($"the text \"{text}\" sums to {TextSum(text)}, the cache the original found says {sum}");
        }
        if (messages.Lines.Count != 1 || messages.Lines[0] != text)
        {
            rig.Differences.Add("the C# did not hand the text to the message line once");
        }
        rig.Homed.Add((Ds(0x5435), Ds(0x5435) + 2));
        var unhomed = rig.Unhomed();
        output.WriteLine($"{function} {id}: cell {cell} -> \"{text}\": {(rig.Differences.Count == 0 ? "equal" : string.Join("; ", rig.Differences))}; unmapped writes [{string.Join(", ", unhomed)}]");
        Assert.Empty(rig.Differences);
        Assert.Empty(unhomed);
    }

    // orig: sub_8A8E0 exe 0x82F20 (SecondaryOwnerCells.CellEvent): the pointer entering a cell (action 2) draws its frame and describes its item, or the empty cell's message DS:2ED2
    [Theory]
    [MemberData(nameof(CellStates))]
    public void ASecondaryCellEnterReplaysToTheOriginalsExitState(string function, string id)
    {
        var exe = ExecutableBytes(out var missing);
        if (missing is not null)
        {
            output.WriteLine(missing);
            return;
        }
        if (ItemRig(function, id, 12, exe) is not { } rig)
        {
            return;
        }
        var ram = rig.State.Entry;
        var a = rig.Case.Args;
        Assert.Equal(2, a[2]);
        var cells = rig.World.SecondaryCells;
        cells.Graph = Graph(ram, ram.Integer(Ds(0x542E), 4, false, "the owner's graph DS:542E"));
        for (var k = 0; k < SecondaryOwnerCells.Cells; k++)
        {
            cells.CellNodes[k] = (short)ram.Integer(Ds(0x9408 + 2 * k), 2, true, "a cell word DS:9408");
        }
        rig.World.Inventory.State.Currency = (uint)ram.Integer(Far.Image(0x3781, 0x357), 4, false, "the money 3781:0357");
        var detailsOpen = ram.Integer(Far.Image(0x40DF, 0), 4, false, "the details window 40DF:0000") != 0;
        var windowPointer = ram.Integer(Far.Image(0x3B6A, 0x3C), 4, false, "the inventory window 3B6A:003C");
        cells.Window = windowPointer != 0 ? HeapControls(ram, Far.Linear(windowPointer)) : new GuiControls([]);
        var messages = new Messages();
        rig.World.Inventory.Presentation = messages;
        var returned = cells.CellEvent(GuiMessage.Of([.. a.Select(w => (int)w)]));
        rig.CompareObjects();
        if (returned != 0)
        {
            rig.Differences.Add($"the answer: original 0, C# {returned}");
        }
        var number = a[1] - SecondaryOwnerCells.ControlBase;
        var occupied = cells.CellNodes[number - SecondaryOwnerCells.FirstDisplayCell] != SecondaryOwnerCells.Empty;
        if (messages.Lines.Count != 1)
        {
            rig.Differences.Add($"the C# gave the message line {messages.Lines.Count} texts");
        }
        else
        {
            var sum = (short)rig.Case.Word(0x4356, 0x5435, "the description sum DS:5435");
            if (TextSum(messages.Lines[0]) != sum)
            {
                rig.Differences.Add($"the text \"{messages.Lines[0]}\" sums to {TextSum(messages.Lines[0])}, the cache the original found says {sum}");
            }
        }
        rig.Homed.Add((Ds(0x5435), Ds(0x5435) + 2));
        var unhomed = rig.Unhomed();
        output.WriteLine($"{function} {id}: control {a[1]:X}, occupied {occupied}, details window pointer set {detailsOpen} (the C# holds none: the frame choice is a cached draw): \"{messages.Lines.FirstOrDefault()}\": {(rig.Differences.Count == 0 ? "equal" : string.Join("; ", rig.Differences))}; unmapped writes [{string.Join(", ", unhomed)}]");
        Assert.Empty(rig.Differences);
        Assert.Empty(unhomed);
    }
}
