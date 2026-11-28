using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>The effect screen's opener (sub_866C7, symbolic assembly read against the disassembly). No original case captured it; the expectations are worked out from the code.</summary>
public sealed class EffectScreenOpenerTests
{
    internal sealed class Pieces : IPieceBitmap
    {
        public int Width(int frame) => 10;

        public int Height(int frame) => 10;

        public void Draw(int x, int y, int frame)
        {
        }
    }

    private const uint ListHandle = 0x7EC97;

    internal sealed class Rig
    {
        public Rig(short sceneMode = 1)
        {
            Manager = new ManagerRig();
            World = PartyScreenRulesTests.PartyWorld();
            World.SceneMode = sceneMode;
            Screen = new EffectScreen(World);
            Dispatcher = new GuiDispatcher(Manager.Windows, Manager.KeyTarget);
            var services = new GuiManagerServices(Manager.Windows, Manager.KeyTarget, Manager.Interaction, Manager.ClipState, Manager.Clips, Manager.Draw, Manager.Cursor, Manager.Pointer,
                Manager.Highlight, Manager.Surfaces, Manager.Font, Manager.Errors, Manager.Display, 319);
            Window = Template();
            Canvas = new PartsCanvas();
            var s = new ScreenOpenServices(Manager.Manager, services, Dispatcher, new InputQueue(500), Manager.Display,
                (template, x, y, callback) =>
                {
                    Opened.Add($"{template:X} {x},{y}");
                    Window.X = x;
                    Window.Y = y;
                    Window.MessageCallback = callback;
                    return Window;
                }, _ => Canvas, mode => Log.Add($"mode {mode}"), (resource, kind) => Log.Add($"cursor {resource:X} {kind}"), () => Log.Add("backdrop"),
                index =>
                {
                    Log.Add($"pieces {index}");
                    return Frames;
                }, () => Log.Add("enable"), () => 2, () => 2);
            Services = s;
            Opener = new EffectScreenOpener(Screen, s, new ScreenHandles(_ => 1, _ => 2, _ => 3, ListHandle));
        }

        public ManagerRig Manager { get; }

        public GameWorld World { get; }

        public EffectScreen Screen { get; }

        public GuiDispatcher Dispatcher { get; }

        public GuiOpenWindow Window { get; }

        public PartsCanvas Canvas { get; }

        public Pieces Frames { get; } = new();

        public List<string> Opened { get; } = [];

        public List<string> Log { get; } = [];

        public EffectScreenOpener Opener { get; }

        public ScreenOpenServices Services { get; }

        internal static GuiOpenWindow Template()
        {
            var label = new string('\0', 8);
            var controls = new List<GuiControlRecord>
            {
                new(GuiControlTag.Apfm, 0x2BCD, 0, 0, 10, 10),
                new(GuiControlTag.Apfm, 0x2BEF, 0, 0, 10, 10),
                new(GuiControlTag.Apfm, 0x2BF0, 0, 0, 10, 10),
                new(GuiControlTag.Apfm, 0x2BC0, 0, 0, 10, 10),
                new(GuiControlTag.Apfm, 0x2BFD, 0, 0, 10, 10),
                new(GuiControlTag.Apfm, 0x2C02, 0, 0, 10, 10),
                new(GuiControlTag.Apfm, 0x27E5, 0, 0, 10, 10),
                new(GuiControlTag.Apfm, 0x27E6, 0, 0, 10, 10),
                new(GuiControlTag.Apfm, 0x27EB, 0, 0, 10, 10),
            };
            foreach (var id in new[] { 0x2C2C, 0x2C29, 0x2C2A, 0x2C24, 0x2C25, 0x2C26, 0x2C27, 0x2C2F, 0x2C37, 0x2C38 })
            {
                controls.Add(new GuiControlRecord("BUTN", id, 0, 0, 20, 10, Label: label));
            }
            var window = new GuiOpenWindow(new GuiControls(controls)) { Id = 5, Frame = new GuiRectangle(0, 0, 99, 59), Body = new GuiControlRecord("WIND", 0, 0, 0, 100, 60) };
            window.Clip.SetToRectangle(new GuiRectangle(0, 0, 319, 199));
            foreach (var control in controls)
            {
                window.Controls.Update(control, c => c with { Callback = window });
            }
            return window;
        }
    }

    [Fact]
    public void TheMemberBecomesTheSelectedActorAndTheSceneIsSuspended()
    {
        var rig = new Rig();

        rig.Opener.Open(1);

        Assert.Equal(1, rig.World.Inventory.State.SelectedActor);
        Assert.Equal(1, rig.World.Screens.ActiveActor);
        Assert.False(rig.World.Screens.Refresh);
        Assert.Equal(2, rig.World.SceneMode);
    }

    [Fact]
    public void TheWindowIsOpenedWithItsBackdropFirstAndTheCursorLastAndTheFramesAreLoaded()
    {
        var rig = new Rig();

        rig.Opener.Open(1);

        Assert.Equal(["2CEC 0,9"], rig.Opened);
        Assert.Equal(["backdrop", "mode 4", "pieces 8", "enable", "cursor 1771 1"], rig.Log);
        Assert.Same(rig.Frames, rig.World.ScreenWindow.Frames);
        Assert.Same(rig.Window, rig.Opener.GuiWindow);
        Assert.Same(rig.Canvas, rig.Screen.Window);
        Assert.Same(rig.Window.Controls, rig.World.ScreenWindow.Controls);
        Assert.Equal((0, 9), (rig.World.ScreenWindow.Left, rig.World.ScreenWindow.Top));
    }

    [Fact]
    public void TheListButtonsGetTheButtonHandleAndTheHelpControlsTheHelpHandle()
    {
        var rig = new Rig();

        rig.Opener.Open(1);

        var controls = rig.Window.Controls;
        Assert.Equal((uint)ListHandle, controls.Find(GuiControlTag.Apfm, 0x2BCD)!.UserData);
        Assert.Equal((uint)ListHandle, controls.Find(GuiControlTag.Apfm, 0x2BEF)!.UserData);       // the loop ends after 0x2BEF
        Assert.Equal(0u, controls.Find(GuiControlTag.Apfm, 0x2BF0)!.UserData);
        Assert.Equal(0x66, controls.Find(GuiControlTag.Apfm, 0x2BCD)!.Status & 0x66);
        foreach (var id in new[] { 0x2BC0, 0x2BFD, 0x2C02, 0x27E5, 0x27EB })
        {
            Assert.Equal(0x6FE3Du, controls.Find(GuiControlTag.Apfm, id)!.UserData);
        }
    }

    [Fact]
    public void WithTheSceneSuspendedTheFirstScreenButtonIs27E5AndNothingIsHidden()
    {
        var rig = new Rig();

        rig.Opener.Open(1);

        Assert.Equal(0x6FE3Du, rig.Window.Controls.Find(GuiControlTag.Apfm, 0x27E5)!.UserData);
        Assert.Equal(0, rig.Window.Controls.Button(0x2C2C)!.Flags & 0x4000);
    }

    [Fact]
    public void WithNoSceneTheFirstScreenButtonIs27E6AndTwoButtonsAreSetToState1()
    {
        var rig = new Rig(sceneMode: 0);

        rig.Opener.Open(1);

        Assert.Equal(0u, rig.Window.Controls.Find(GuiControlTag.Apfm, 0x27E5)!.UserData);
        Assert.Equal(0x6FE3Du, rig.Window.Controls.Find(GuiControlTag.Apfm, 0x27E6)!.UserData);
    }

    [Fact]
    public void TheMembersPortraitAndTheModeButtonArePressedAndTheLevelLabelsEmptied()
    {
        var rig = new Rig();

        rig.Opener.Open(1);

        var controls = rig.Window.Controls;
        Assert.Equal(1, controls.Button(0x2C2A)!.Status & 1);               // the state 4 sets the pressed bit
        Assert.Equal(1, controls.Button(0x2C25)!.Status & 1);               // 0x2C24 + the slot
        Assert.Equal(1, controls.Button(0x2C2F)!.Status & 1);               // 0x2C2D + the mode button
        Assert.Equal("", controls.Button(0x2C37)!.Label.TrimEnd('\0'));
    }

    [Fact]
    public void TheMembersNameIsTheHeaderInCapitals()
    {
        var rig = new Rig();
        System.Text.Encoding.Latin1.GetBytes("Rikus").CopyTo(rig.World.CombatRecords.Combatant(1)[0x28..]);

        rig.Opener.Open(1);

        Assert.Contains("control 2C36 'RIKUS'", rig.Canvas.Log);
    }

    [Fact]
    public void TheWindowIsShownTheHelpLineIsTheIdleCallbackAndTheCallbacksAreSet()
    {
        var rig = new Rig();

        rig.Opener.Open(1);

        Assert.Same(rig.Window, rig.Manager.Windows.Active);
        Assert.NotNull(rig.Dispatcher.IdleCallback);
        Assert.Contains("present", rig.Manager.Log);
    }

    [Fact]
    public void ASecondOpenReusesTheWindowAndOnlyGivesItTheMessageCallbackAgain()
    {
        var rig = new Rig();
        rig.Opener.Open(1);
        rig.Window.MessageCallback = null;

        rig.Opener.Open(2);

        Assert.Equal(["2CEC 0,9"], rig.Opened);
        Assert.NotNull(rig.Window.MessageCallback);
        Assert.Equal(2, rig.World.Inventory.State.SelectedActor);
    }

    [Fact]
    public void AWindowThatCannotBeMadeEndsTheOpening()
    {
        var rig = new Rig();
        var s = new ScreenOpenServices(rig.Manager.Manager, new GuiManagerServices(rig.Manager.Windows, rig.Manager.KeyTarget, rig.Manager.Interaction, rig.Manager.ClipState,
            rig.Manager.Clips, rig.Manager.Draw, rig.Manager.Cursor, rig.Manager.Pointer, rig.Manager.Highlight, rig.Manager.Surfaces, rig.Manager.Font, rig.Manager.Errors,
            rig.Manager.Display, 319), rig.Dispatcher, new InputQueue(500), rig.Manager.Display, (_, _, _, _) => null, _ => rig.Canvas, _ => { }, (_, _) => { }, () => { },
            _ => rig.Frames, () => { }, () => 0, () => 0);

        new EffectScreenOpener(rig.Screen, s, new ScreenHandles(_ => 0, _ => 0, _ => 0, 0)).Open(1);

        Assert.Null(rig.Screen.Window);
        Assert.Null(rig.World.ScreenWindow.Frames);
    }
}
