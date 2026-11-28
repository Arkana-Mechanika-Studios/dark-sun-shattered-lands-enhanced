using DarkSun.Core.Frontend;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>The button menu popup (sub_5F861 from its assembly and sub_5F6F0, matched C). No original case captured them; the expectations are worked out from the code.</summary>
public sealed class ButtonMenuTests
{
    private sealed class Messages(params GuiMessage[] messages) : IGuiMessageSource
    {
        private readonly Queue<GuiMessage> _queue = new(messages);

        public GuiMessage Next() => _queue.Dequeue();
    }

    private sealed class Templates : IWindowTemplates
    {
        public Dictionary<int, GuiOpenWindow> Windows { get; } = [];

        public GuiOpenWindow? Read(int id) => Windows.GetValueOrDefault(id);
    }

    private sealed class Backdrop : IPartyPresentation
    {
        public List<string> Drawn { get; } = [];

        public void DrawInterfaceBitmap(int number, int x, int y, int mode) => Drawn.Add($"{number} at {x},{y}");
    }

    private sealed class Rig
    {
        public Rig(params GuiMessage[] messages)
        {
            Manager = new ManagerRig();
            World = PartyScreenRulesTests.PartyWorld();
            World.SceneMode = 1;
            Dispatcher = new GuiDispatcher(Manager.Windows, Manager.KeyTarget);
            Popups = new PopupWindows(World, Manager.Manager, Dispatcher, Manager.Display, mode => Modes.Add(mode));
            Menu = new PopupButtonMenu();
            var services = new GuiManagerServices(Manager.Windows, Manager.KeyTarget, Manager.Interaction, Manager.ClipState, Manager.Clips, Manager.Draw, Manager.Cursor, Manager.Pointer,
                Manager.Highlight, Manager.Surfaces, Manager.Font, Manager.Errors, Manager.Display, 319);
            Templates.Windows[ButtonMenu.LargeWindow] = Popup(ButtonMenu.LargeButtons);
            Templates.Windows[ButtonMenu.SmallWindow] = Popup(ButtonMenu.SmallButtons);
            var s = new ButtonMenuServices(World, Popups, Menu, Manager.Manager, services, Dispatcher, Queue, new Messages(messages), Templates,
                (window, x, y) =>
                {
                    Placed.Add((x, y));
                    window!.X = x;
                    window.Y = y;
                    Manager.Windows.Windows.Insert(0, window);
                    return 0;
                }, (resource, kind) => Cursors.Add((resource, kind)), Presentation, mode => Modes.Add(mode), () => Free, message => Fatal.Add(message));
            Menu = Menu;
            Buttons = new ButtonMenu(s);
        }

        public ManagerRig Manager { get; }

        public GameWorld World { get; }

        public GuiDispatcher Dispatcher { get; }

        public PopupWindows Popups { get; }

        public PopupButtonMenu Menu { get; }

        public InputQueue Queue { get; } = new(500);

        public Templates Templates { get; } = new();

        public Backdrop Presentation { get; } = new();

        public List<(int X, int Y)> Placed { get; } = [];

        public List<(int, int)> Cursors { get; } = [];

        public List<int> Modes { get; } = [];

        public List<int> Fatal { get; } = [];

        public uint Free { get; set; } = uint.MaxValue;

        public ButtonMenu Buttons { get; }

        // a popup window: the cancel button, the title and three answer buttons with room for 24 characters of label
        private static GuiOpenWindow Popup(int first)
        {
            var label = new string('\0', 24);
            GuiControlRecord[] controls =
            [
                new("BUTN", ButtonMenu.CancelControl, 0, 0, 20, 10, Label: label),
                new("BUTN", ButtonMenu.TitleControl, 0, 0, 20, 10, Label: label),
                new("BUTN", first, 0, 0, 20, 10, Label: label),
                new("BUTN", first + 1, 0, 0, 20, 10, Label: label),
                new("BUTN", first + 2, 0, 0, 20, 10, Label: label),
            ];
            var window = new GuiOpenWindow(new GuiControls(controls)) { Id = (uint)first, Frame = new GuiRectangle(0, 0, 99, 59), Body = new GuiControlRecord("WIND", 0, 0, 0, 100, 60) };
            window.Clip.SetToRectangle(new GuiRectangle(0, 0, 319, 199));
            foreach (var control in controls)
            {
                window.Controls.Update(control, c => c with { Callback = window });
            }
            return window;
        }

        public static string Label(GuiOpenWindow window, int control) => window.Controls.Button(control)!.Label.TrimEnd('\0');
    }

    [Fact]
    public void AnAnswerButtonEndsTheMenuWithItsNumberAndThePopupIsTakenDown()
    {
        var rig = new Rig(GuiMessage.ControlPressed(ButtonMenu.LargeButtons + 1));

        var answer = rig.Buttons.Run(40, 30, "Pick one", 1, "Yes", "No", "Maybe");

        Assert.Equal(2, answer);
        var window = rig.Templates.Windows[ButtonMenu.LargeWindow];
        Assert.Equal([(40, 30)], rig.Placed);
        Assert.Equal(["Yes", "No", "Maybe", "Pick one"], new[] { ButtonMenu.LargeButtons, ButtonMenu.LargeButtons + 1, ButtonMenu.LargeButtons + 2, ButtonMenu.TitleControl }.Select(c => Rig.Label(window, c)));
        Assert.Equal([(byte)'Y', (byte)'N', (byte)'M'], rig.Menu.Hotkeys);
        Assert.False(rig.Menu.CancelRefused);
        Assert.Null(rig.Popups.Popup);
        Assert.Equal(0, rig.Popups.PopupSuspendedScene);
        Assert.Equal([(ButtonMenu.DefaultCursor, 1)], rig.Cursors);
        Assert.Empty(rig.Fatal);
    }

    [Fact]
    public void TheTitleIsCutToTwentyCharactersAndTheBackdropIsDrawnAtTheWindow()
    {
        var rig = new Rig(GuiMessage.ControlPressed(ButtonMenu.LargeButtons));

        rig.Buttons.Run(40, 30, "A title of more than twenty characters", 1, "Yes");

        var window = rig.Templates.Windows[ButtonMenu.LargeWindow];
        Assert.Equal("A title of more than ", Rig.Label(window, ButtonMenu.TitleControl)[..20] + " ");
        Assert.Equal(20, Rig.Label(window, ButtonMenu.TitleControl).Length);
        Assert.Contains("13 at 40,30", rig.Presentation.Drawn);
    }

    [Fact]
    public void AMissingOrEmptyLabelDimsItsButtonAndGivesNoHotkey()
    {
        var rig = new Rig(GuiMessage.ControlPressed(ButtonMenu.LargeButtons));

        rig.Buttons.Run(0, 0, "T", 1, "Yes", "", null);

        var window = rig.Templates.Windows[ButtonMenu.LargeWindow];
        Assert.Equal([(byte)'Y', (byte)0, (byte)0], rig.Menu.Hotkeys);
        Assert.Equal("", Rig.Label(window, ButtonMenu.LargeButtons + 1));
        Assert.Equal("", Rig.Label(window, ButtonMenu.LargeButtons + 2));
        // the state 0 (lit) of the first button, 1 (dimmed: the inert flag) of the others, left as the menu set them before the pressed look of the answer
        Assert.Equal(0, window.Controls.Button(ButtonMenu.LargeButtons)!.Flags & 0x4000);
        Assert.Equal(0x4000, window.Controls.Button(ButtonMenu.LargeButtons + 1)!.Flags & 0x4000);
    }

    [Fact]
    public void ACancelThatIsNotAllowedIsRefusedAndTheCancelButtonDimmed()
    {
        var rig = new Rig(GuiMessage.ControlPressed(ButtonMenu.LargeButtons));

        rig.Buttons.Run(0, 0, "T", 0, "Yes");

        Assert.True(rig.Menu.CancelRefused);
        var window = rig.Templates.Windows[ButtonMenu.LargeWindow];
        Assert.Equal(0x4000, window.Controls.Button(ButtonMenu.CancelControl)!.Flags & 0x4000);
    }

    [Fact]
    public void TheCancelButtonAnswersZero()
    {
        var rig = new Rig(GuiMessage.ControlPressed(ButtonMenu.CancelControl));

        Assert.Equal(0, rig.Buttons.Run(0, 0, "T", 1, "Yes"));
    }

    [Fact]
    public void AKeyThatIsAHotkeyAnswersThroughTheMenuCallbackOnlyWhenTheWaitReturnsIt()
    {
        // a close message (kind 1) ends the wait with 0 and goes to the callback, which does not answer it: the wait goes on to the control message
        var rig = new Rig(GuiMessage.CloseRequest(), GuiMessage.ControlPressed(ButtonMenu.LargeButtons + 2));

        Assert.Equal(3, rig.Buttons.Run(0, 0, "T", 1, "Yes", "No", "Maybe"));
    }

    [Fact]
    public void TheSmallWindowAndItsButtonsAreUsedWhenMemoryIsShort()
    {
        var rig = new Rig(GuiMessage.ControlPressed(ButtonMenu.SmallButtons + 1)) { Free = 0x2000 };

        var answer = rig.Buttons.Run(5, 6, "T", 1, "Yes", "No");

        Assert.Equal(2, answer);
        Assert.Equal("No", Rig.Label(rig.Templates.Windows[ButtonMenu.SmallWindow], ButtonMenu.SmallButtons + 1));
    }

    [Fact]
    public void WithLessThanTheLowMemoryTheFatalExitIsCalled()
    {
        var rig = new Rig { Free = 0x800 };

        Assert.Equal(ButtonMenu.LargeWindow, rig.Buttons.OpenPopup());

        Assert.Equal([0x3D4], rig.Fatal);
        Assert.Null(rig.Popups.Popup);
    }

    [Fact]
    public void AMissingTemplateIsTheFatalExit()
    {
        var rig = new Rig();
        rig.Templates.Windows.Clear();

        rig.Buttons.OpenPopup();

        Assert.Equal([0x3D4], rig.Fatal);
    }

    [Fact]
    public void OpeningThePopupSuspendsTheSceneUnlessItIsSuspendedAlready()
    {
        var rig = new Rig();

        rig.Buttons.OpenPopup();
        Assert.Equal(1, rig.Popups.PopupSuspendedScene);
        Assert.Equal(2, rig.World.SceneMode);

        var again = new Rig();
        again.World.SceneMode = 2;
        again.Buttons.OpenPopup();
        Assert.Equal(0, again.Popups.PopupSuspendedScene);
    }

    [Fact]
    public void ThePositionIsKeptAndTheInputQueueIsFlushed()
    {
        var rig = new Rig(GuiMessage.ControlPressed(ButtonMenu.LargeButtons));
        rig.Queue.Append([1, 0, 4, 0]);
        Assert.False(rig.Queue.IsEmpty);

        rig.Buttons.Run(11, 22, "T", 1, "Yes");

        Assert.True(rig.Queue.IsEmpty);
        Assert.Equal((11, 22), (rig.Buttons.X, rig.Buttons.Y));
    }

    [Fact]
    public void TheDefaultFatalExitThrows()
    {
        var rig = new Rig();
        rig.Templates.Windows.Clear();
        var s = new ButtonMenuServices(rig.World, rig.Popups, rig.Menu, rig.Manager.Manager,
            new GuiManagerServices(rig.Manager.Windows, rig.Manager.KeyTarget, rig.Manager.Interaction, rig.Manager.ClipState, rig.Manager.Clips, rig.Manager.Draw, rig.Manager.Cursor,
                rig.Manager.Pointer, rig.Manager.Highlight, rig.Manager.Surfaces, rig.Manager.Font, rig.Manager.Errors, rig.Manager.Display, 319),
            rig.Dispatcher, rig.Queue, new Messages(), rig.Templates, (_, _, _) => 0, (_, _) => { }, rig.Presentation, _ => { });

        Assert.Throws<ScriptFatalException>(() => new ButtonMenu(s).OpenPopup());
    }
}
