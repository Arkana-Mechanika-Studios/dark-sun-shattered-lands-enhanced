using DarkSun.Content;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Presentation.Gui;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// the recorded function entries, the PartyScreens and InventoryParts functions through the C#. Each state is loaded from the typed cells of
/// <see cref="PowersEntryCase"/>; windows and pointers the bundle holds as live GUI objects cannot be hydrated, so a state whose pointer is non-null refuses with the
/// cell's name. The writes the original made to cells the C# does not model (the window manager's records, the input ring, the host's present) are listed in the output
/// with their DS offsets, never silently dropped. A state whose private objects, game files or captured bytes are missing returns early with the reason.
/// </summary>
public sealed class PartyEntryReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private static readonly Dictionary<int, int> Arguments = new()
    {
        [0x54EB8] = 0, [0x55E98] = 0, [0x61C87] = 0, [0x61ED2] = 3, [0x71153] = 0, [0x7EB6A] = 0, [0x7EDFA] = 0,
    };

    public static IEnumerable<object[]> States() => Index.Functions.Where(f => f.Backend == "fequiv_rt" && f.Batch == "cr17-entry-batch06" && Arguments.ContainsKey(f.FileOffset))
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Fact]
    public void TheIndexNamesTheEightPartyFunctionsAndTheThreeWorldOnes()
    {
        var functions = Index.Functions.Where(f => f.Batch == "cr17-entry-batch06").Select(f => f.FileOffset).Order().ToList();
        Assert.Equal(new[] { 0x1D56C, 0x1FC70, 0x23336, 0x54EB8, 0x55E98, 0x61C87, 0x61ED2, 0x71153, 0x73EBD, 0x7EB6A, 0x7EDFA }.Order(), functions);
    }

    [Theory]
    [MemberData(nameof(States))]
    public void APartyScreenCallReplaysToTheOriginalsExitState(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        var c = PowersEntryCase.Load(state, Arguments[state.FileOffset]);
        Assert.Null(c.ExitProblem());
        var outcome = Replay(c, out var homed, out var detail);
        var unhomed = state.Writes().Where(w => !homed.Any(h => h.Start < w.Linear + w.After.Length && w.Linear < h.End))
            .Select(w => $"DS:{w.Linear - 0x4B660:X}[{w.After.Length}]").ToList();
        output.WriteLine($"{function} {id}: {outcome ?? "equal"} ({detail}); writes to cells the C# does not model: [{string.Join(", ", unhomed)}]");
        Assert.Null(outcome);
    }

    private static string? Same(string what, long expected, long actual) => expected == actual ? null : $"{what}: original {expected:X}, C# {actual:X}";

    private static string? Pointer(PowersEntryCase c, int linear, string name) =>
        c.Ram.Integer(linear, 4, false, name) == 0 ? null : $"{name} holds a live window pointer, which the loader cannot hydrate";

    private string? Replay(PowersEntryCase c, out List<(int Start, int End)> homed, out string detail)
    {
        homed = [];
        detail = "";
        var ram = c.Ram;
        var exit = c.State.Exit;
        switch (c.State.FileOffset)
        {
            case 0x61C87: // CommandBarWindow.Close: the bar pointer 38CC:0000 and the active window DS:11A4
            {
                var (bar, active) = (Far.Image(0x38CC, 0), Far.Image(0x4356, 0x11A4));
                homed = [(bar, bar + 4), (active, active + 4)];
                if ((Pointer(c, bar, "38CC:0000") ?? Pointer(c, active, "DS:11A4")) is { } why)
                {
                    return why;
                }
                var world = c.World();
                var window = new CommandBarWindow(world) { IsOpen = false };
                window.Close();
                detail = $"bar closed {!window.IsOpen}, DS:11A4 null {world.HudText.Window is null}";
                return Same("38CC:0000", exit.Integer(bar, 4, false, "exit bar"), window.IsOpen ? 1 : 0)
                    ?? Same("DS:11A4", exit.Integer(active, 4, false, "exit DS:11A4"), world.HudText.Window is null ? 0 : 1);
            }
            case 0x7EB6A: // EffectScreen.Close: DS:4970 = the member, DS:4971 + 2 * member = 4, the frame set 3931:002F and the window DS:1FE8 given up
            {
                var member = c.Word(0x3931, 0x25B, "3931:025B");
                var window = Far.Image(0x4356, 0x1FE8);
                var actor = Far.Image(0x4356, 0x4970);
                homed = [(actor, actor + 3 + 2 * 3), (0x5577F, 0x5577F + 4)];
                if (Pointer(c, window, "DS:1FE8") is { } why)
                {
                    return why;
                }
                var world = c.World();
                world.Inventory.State.SelectedActor = (short)member;
                var screen = new EffectScreen(world);
                screen.Close();
                var (rememberedActor, rememberedScreen) = (world.Screens.RememberedActor, (short)world.Screens.RememberedScreen[member & 3]);
                detail = $"member {member}: remembered actor {rememberedActor}, screen {rememberedScreen}";
                // the two shorts overlap in the original's bytes: DS:4970 (the actor) and DS:4971 + 2 * member (the screen)
                return Same("DS:4970", exit.Integer(actor, 1, false, "exit DS:4970"), (byte)rememberedActor)
                    ?? Same("DS:4971 + 2 * member", exit.Integer(actor + 1 + 2 * (member & 3), 2, false, "exit screen word"), rememberedScreen)
                    ?? Same("the frame set DS:A11F", exit.Integer(0x5577F, 4, false, "exit frame set"), world.ScreenWindow.Frames is null ? 0 : 1);
            }
            case 0x54EB8 or 0x55E98: // PopupWindows.ClosePopup / CloseGameMenu over the cells of overlay 154 (37BB) with a real GUI stack
            {
                if (GameDirectory.Locate() is not { } game)
                {
                    detail = "not replayed: no game folder (the GUI stack needs it)";
                    return null;
                }
                var popup = Far.Image(0x37BB, 0);
                var menu = Far.Image(0x37BB, 0xE);
                var details = Far.Image(0x40DF, 0);
                var modes = new List<int>();
                var world = c.World();
                var stack = GuiStack.Create(GuiGameResources.Open(game));
                var popups = new PopupWindows(world, stack.Manager, stack.Dispatcher, stack.Display, modes.Add);
                if (c.State.FileOffset == 0x54EB8)
                {
                    homed = [(popup, popup + 6)];
                    if (Pointer(c, popup, "37BB:0000") is { } why)
                    {
                        return why;
                    }
                    popups.PopupSuspendedScene = (short)c.Word(0x37BB, 4, "37BB:0004");
                    if (popups.PopupSuspendedScene == 1)
                    {
                        return "37BB:0004 is 1: the scene tail needs the live scene, which the loader cannot hydrate";
                    }
                    popups.ClosePopup();
                    detail = $"input modes [{string.Join(",", modes)}]";
                    return Same("37BB:0000", exit.Integer(popup, 4, false, "exit 37BB:0000"), popups.Popup is null ? 0 : 1)
                        ?? Same("37BB:0004", exit.Integer(popup + 4, 2, false, "exit 37BB:0004"), popups.PopupSuspendedScene)
                        ?? (modes.SequenceEqual([PopupWindows.SceneInputMode]) ? null : "the input mode set is not [4]");
                }
                homed = [(menu, menu + 4)];
                if ((Pointer(c, menu, "37BB:000E (the game menu)") ?? Pointer(c, details, "40DF:0000 (the item details)")) is { } why2)
                {
                    return why2;
                }
                popups.CloseGameMenu();
                detail = "no menu and no details window: nothing to take down";
                return popups.GameMenu is null && modes.Count == 0 ? null : "the C# changed a cell the original left";
            }
            case 0x61ED2: // CommandBarWindow.ClearHelp(window, control): the help line DS:497C
            {
                if (GameDirectory.Locate() is not { } game)
                {
                    detail = "not replayed: no game folder (the interface texts come from DSUN.EXE)";
                    return null;
                }
                var cell = Far.Image(0x4356, 0x497C);
                homed = [(cell, cell + 2)];
                var world = c.World();
                world.InterfaceData = PartsData.FromExecutable(TestInputs.ReadGameFile(Path.Combine(game, "DSUN.EXE")));
                world.HudText.DescriptionIsDefault = c.Word(0x4356, 0x497C, "DS:497C") == 1;
                var control = c.Args[2];
                var canvas = new RecordingCanvas();
                new CommandBarWindow(world).ClearHelp(canvas, control);
                detail = $"control {control:X}: {string.Join("; ", canvas.Calls)}";
                var emptyAt = Far.Image(0x4356, 0xC7D);
                var expectedCalls = control == HudText.DescriptionControl ? null : new[] { $"SetControlText {control} \"\"", "Refresh" };
                return Same("DS:497C", exit.Integer(cell, 2, false, "exit DS:497C"), world.HudText.DescriptionIsDefault ? 1 : 0)
                    ?? Same("the empty string DS:0C7D", ram.Integer(emptyAt, 1, false, "DS:0C7D"), 0)
                    ?? (expectedCalls is not null && canvas.Calls.SequenceEqual(expectedCalls) ? null : "the window calls differ from SetControlText(control, empty) and the refresh");
            }
            case 0x71153: // HudCallbacks.Main: the key 'm' (0x326D) does nothing unless the option DS:11B0 is set
            {
                var option = Far.Image(0x4356, 0x11B0);
                // the message copy on the caller's stack: word 6 is the key (read at DS:FE58)
                var key = (int)ram.Integer(0x4B660 + 0xFE58, 2, false, "the key word");
                var world = c.World();
                world.CombatInput.Lenient = ram.Integer(option, 2, false, "DS:11B0") != 0;
                var time = world.Registers.Time;
                var hud = new HudCallbacks(world, new HudServices(null!, null!, null!, null!, null!, null!, null!));
                hud.Main(GuiMessage.Of(0, 0, 0, 0, 0, 0, key), null);
                detail = $"key {key:X4}, option {ram.Integer(option, 2, false, "DS:11B0")}";
                return Same("the clock", time, world.Registers.Time);
            }
            case 0x7EDFA: // EffectScreen.Draw: the member's effect kinds and prepared powers; the counts DS:93FD, DS:93FF, DS:9401
            {
                if (GameDirectory.Locate() is not { } game)
                {
                    detail = "not replayed: no game folder (the effect kind table comes from DSUN.EXE)";
                    return null;
                }
                var member = c.Word(0x3931, 0x25B, "3931:025B");
                var counts = Far.Image(0x4356, 0x93FD);
                homed = [(counts, counts + 6)];
                var world = c.World(effects: true);
                // the member's ownership bytes 37F0:0077 + 0x22 * member (the powers 0x18..0x21 are the ones the list reads)
                c.Bytes(0x37F0, 0x77, 4 * 0x22, "the power flags").CopyTo(world.CombatState.PowerFlags, 0);
                world.Inventory.State.SelectedActor = (short)member;
                var canvas = new RecordingCanvas();
                var screen = new EffectScreen(world)
                {
                    Window = canvas,
                    KindFlags = EffectKindFlags.FromExecutable(TestInputs.ReadGameFile(Path.Combine(game, "DSUN.EXE"))),
                };
                screen.Draw();
                detail = $"member {member}: {screen.EffectCount} effects, {screen.LockedCount} locked, {screen.PreparedCount} prepared; window calls {canvas.Calls.Count}";
                return Same("DS:93FD (prepared)", exit.Integer(counts, 2, false, "exit DS:93FD"), screen.PreparedCount)
                    ?? Same("DS:93FF (locked)", exit.Integer(counts + 2, 2, false, "exit DS:93FF"), screen.LockedCount)
                    ?? Same("DS:9401 (effects)", exit.Integer(counts + 4, 2, false, "exit DS:9401"), screen.EffectCount)
                    ?? (canvas.Calls.Count == 0 && screen.EffectCount == 0 ? null : "the C# drew a button the original did not");
            }
            default:
                return $"no C# seam is mapped for exe {c.State.FileOffset:X}";
        }
    }

    private sealed class RecordingCanvas : IWindowCanvas
    {
        public List<string> Calls { get; } = [];
        public int Left => 0;
        public int Top => 0;
        public GuiControls Controls => throw new NotSupportedException();
        public GuiColors Colors => throw new NotSupportedException();
        public int TextColor => 0;
        public int ShadeColor => 0;
        public (int X, int Y) PointerPosition() => (0, 0);
        public void SetMode(int mode) { }
        public void FillRectangle(int left, int top, int right, int bottom, int color) => Calls.Add("FillRectangle");
        public void FormatText(int x, int y, string format, params object[] arguments) => Calls.Add("FormatText");
        public int TextWidth(string text) => 0;
        public void Present(int left, int top, int right, int bottom) => Calls.Add("Present");
        public void Redraw() => Calls.Add("Redraw");
        public void SetControlText(int control, string text) => Calls.Add($"SetControlText {control} \"{text}\"");
        public void SetTextBox(int control, string text) => Calls.Add("SetTextBox");
        public void Refresh() => Calls.Add("Refresh");
    }
}
