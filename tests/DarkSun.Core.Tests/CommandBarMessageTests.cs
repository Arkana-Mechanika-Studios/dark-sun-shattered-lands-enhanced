using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>
/// The command bar's opener (sub_6B757) and message callback (sub_6B2B0), both symbolic assembly read against the disassembly. No original case captured them; the expectations are
/// worked out from the code.
/// </summary>
public sealed class CommandBarMessageTests
{
    private sealed class Rig
    {
        public Rig(short sceneMode = 1, short partyMode = 0)
        {
            Base = new EffectScreenOpenerTests.Rig(sceneMode);
            World = Base.World;
            World.InterfaceData = ExecutableRig.Data((0xC7D, string.Empty), (0xCFB, "GAME"), (0xCF0, "COMBAT"), (0xD0C, "SAVE"), (0xD11, "QUIT"), (0xD16, "CANCEL"),
                (0xC7E, "FILE"), (0xD1D, "FCOMBAT"), (0xD2F, "LOAD"), (0xD34, "QUIT TO TITLE"));
            Window = Bar();
            Window.Controls.StateChanged = (id, state) => States.Add($"{id:X}={state}");
            Base.Canvas.Controls = Window.Controls;
            var screen = Base.Services with
            {
                OpenWindow = (template, x, y, callback) =>
                {
                    Base.Opened.Add($"{template:X} {x},{y}");
                    Window.X = x;
                    Window.Y = y;
                    Window.MessageCallback = callback;
                    Base.Manager.Windows.Windows.Insert(0, Window);
                    return Opened ? Window : null;
                },
                PartyMode = () => partyMode,
                Fatal = message => Fatal.Add(message),
            };
            Services = new CommandBarServices(screen, new ScreenHandles(_ => 1, _ => 2, _ => 3, 0x61CBD), (surface, frame, both) => Log.Add($"frame {surface} {frame} {both}"),
                (x, y, title, cancel, labels) =>
                {
                    Menus.Add($"{x},{y} {title} {cancel} [{string.Join("|", labels.Select(label => label ?? "-"))}]");
                    return Answers.Count > 0 ? Answers.Dequeue() : 0;
                },
                (message, closer) =>
                {
                    Log.Add($"hud {message[0]}/{message.KeyWord:X} closer {(closer is null ? "none" : "set")}");
                    return 0;
                },
                slot => Log.Add($"spells {slot}"), slot => Log.Add($"effects {slot}"), () => Log.Add("options"), () => Log.Add("load"), () => Log.Add("save"), () => Log.Add("stop"),
                slot => Log.Add($"highlight {slot}"));
        }

        public EffectScreenOpenerTests.Rig Base { get; }

        public GameWorld World { get; }

        public GuiOpenWindow Window { get; }

        public CommandBarServices Services { get; }

        public bool Opened { get; set; } = true;

        public List<string> Log { get; } = [];

        public List<string> States { get; } = [];

        public List<string> Menus { get; } = [];

        public List<int> Fatal { get; } = [];

        public Queue<int> Answers { get; } = new();

        public CommandBarWindow Bar_ => World.CommandBar;

        public int Press(int control) => World.CommandBar.Message(GuiMessage.ControlPressed(control), Services);

        // the bar's window: the buttons of both rows, the help line, the followers' button and the screen buttons
        private static GuiOpenWindow Bar()
        {
            var controls = new List<GuiControlRecord>();
            for (var id = CommandBarWindow.BarControl; id <= CommandBarWindow.LastButton + 1; id++)
            {
                controls.Add(new GuiControlRecord(GuiControlTag.Apfm, id, 0, 0, 10, 10));
            }
            for (var id = CommandBarWindow.FirstSecondButton; id <= CommandBarWindow.LastSecondButton; id++)
            {
                controls.Add(new GuiControlRecord(GuiControlTag.Apfm, id, 0, 0, 10, 10));
            }
            foreach (var id in new[] { CommandBarWindow.FollowersControl, CommandBarWindow.StatisticsButton, CommandBarWindow.GameMenuButton, CommandBarWindow.FileMenuButton,
                CommandBarWindow.OptionsButton, CommandBarWindow.MapButton, CommandBarWindow.CentreButton, CommandBarWindow.ExitButton, CommandBarWindow.ExploreButton,
                CommandBarWindow.ScenesButton, CommandBarWindow.CombatButton, CommandBarWindow.InventoryButton, CommandBarWindow.SpellsButton, CommandBarWindow.BarEffectsButton, 0x2843 })
            {
                controls.Add(new GuiControlRecord("BUTN", id, 0, 0, 20, 10, Label: new string('\0', 8)));
            }
            var window = new GuiOpenWindow(new GuiControls(controls)) { Id = 7, Frame = new GuiRectangle(0, 0, 99, 59), Body = new GuiControlRecord("WIND", 0, 0, 0, 100, 60) };
            window.Clip.SetToRectangle(new GuiRectangle(0, 0, 319, 199));
            return window;
        }
    }

    // ---- the opener

    [Fact]
    public void TheSceneIsSuspendedTheBackgroundDrawnAndTheWindowOpenedAtItsPlace()
    {
        var rig = new Rig();

        rig.Bar_.Open(rig.Services);

        Assert.Equal(2, rig.World.SceneMode);
        Assert.Equal(["frame 1 1 0"], rig.Log);
        Assert.Equal(["mode 2"], rig.Base.Log.Take(1));
        Assert.Equal(["2904 55,42"], rig.Base.Opened);
        Assert.True(rig.Bar_.IsOpen);
        Assert.Same(rig.Window, rig.Bar_.GuiWindow);
        Assert.Same(rig.Base.Canvas, rig.Bar_.Window);
    }

    [Fact]
    public void TheButtonsOfBothRowsGetTheHoverCallbackAndTheDrawHookIsSet()
    {
        var rig = new Rig();

        rig.Bar_.Open(rig.Services);

        foreach (var id in Enumerable.Range(CommandBarWindow.BarControl, 11).Concat(Enumerable.Range(CommandBarWindow.FirstSecondButton, 7)))
        {
            Assert.Equal(0x61CBDu, rig.Window.Controls.Find(GuiControlTag.Apfm, id)!.UserData);
        }
        Assert.NotNull(rig.Window.BeforeControlsCallback);
        Assert.Equal(3, rig.Window.BeforeControlsCallback!(rig.Window));
    }

    [Fact]
    public void TheHelpLineIsClearedAndTheCursorIsTheWaitCursor()
    {
        var rig = new Rig();
        rig.World.HudText.DescriptionIsDefault = false;

        rig.Bar_.Open(rig.Services);

        Assert.True(rig.World.HudText.DescriptionIsDefault);
        Assert.Contains("cursor 1771 1", rig.Base.Log);
    }

    [Fact]
    public void TheFollowersButtonIsPressedThenReleasedWhileTheFollowersAreNotPlaced()
    {
        var rig = new Rig();

        rig.Bar_.Open(rig.Services);

        Assert.Equal(["2849=4", "2849=5"], rig.States);
    }

    [Fact]
    public void TheFollowersButtonIsHiddenThenShownWhileTheFollowersArePlaced()
    {
        var rig = new Rig();
        rig.World.PlaceFollowers = true;

        rig.Bar_.Open(rig.Services);

        Assert.Equal(["2849=1", "2849=0"], rig.States);
    }

    [Fact]
    public void ThePartyModeHidesTheFollowersButtonAfterwards()
    {
        var rig = new Rig(partyMode: 1);

        rig.Bar_.Open(rig.Services);

        Assert.Equal(["2849=4", "2849=5", "2849=1"], rig.States);
    }

    [Fact]
    public void AWindowThatCannotBeMadeEndsInTheFatalExitAndTheBarStaysClosed()
    {
        var rig = new Rig { Opened = false };

        rig.Bar_.Open(rig.Services);

        Assert.Equal([0xD3C], rig.Fatal);
        Assert.False(rig.Bar_.IsOpen);
    }

    // ---- the callback

    private static Rig OpenRig(short sceneMode = 1)
    {
        var rig = new Rig(sceneMode);
        rig.Bar_.Open(rig.Services);
        rig.Log.Clear();
        rig.States.Clear();
        rig.Base.Log.Clear();
        return rig;
    }

    [Fact]
    public void ACloseRequestTakesTheBarAwayAndAnswersMinusOne()
    {
        var rig = OpenRig();

        var answer = rig.Bar_.Message(GuiMessage.CloseRequest(), rig.Services);

        Assert.Equal(-1, answer);
        Assert.False(rig.Bar_.IsOpen);
    }

    [Fact]
    public void TabIsIgnoredAndAnyOtherKeyGoesToTheCommonCallbackWithTheBarsCloser()
    {
        var rig = OpenRig();

        Assert.Equal(0, rig.Bar_.Message(GuiMessage.KeyPressed(0xF09), rig.Services));
        Assert.Empty(rig.Log);

        Assert.Equal(0, rig.Bar_.Message(GuiMessage.KeyPressed(0x1E61), rig.Services));
        Assert.Equal(["hud 6/1E61 closer set"], rig.Log);
    }

    [Fact]
    public void AControlIsPressedAndTheDisplayExchangedBeforeItsCase()
    {
        var rig = OpenRig();
        var presents = rig.Base.Manager.Log.Count(entry => entry == "present");

        rig.Press(CommandBarWindow.OptionsButton);

        Assert.Equal(["283F=4", "283F=5"], rig.States);                           // pressed by the callback, released by the options case
        Assert.True(rig.Base.Manager.Log.Count(entry => entry == "present") >= presents + 2);
        Assert.Equal(["options"], rig.Log);
        Assert.False(rig.Bar_.IsOpen);
    }

    [Fact]
    public void TheFollowersButtonIsNotPressedFirstAndDoesNothingInCombat()
    {
        var rig = OpenRig();
        rig.World.Registers.Mode = 1;

        Assert.Equal(0, rig.Press(CommandBarWindow.FollowersControl));

        Assert.Empty(rig.States);
        Assert.False(rig.World.PlaceFollowers);
    }

    [Fact]
    public void TheFollowersButtonGathersThePartyAndCyclesItsLook()
    {
        var rig = OpenRig();

        rig.Press(CommandBarWindow.FollowersControl);

        Assert.True(rig.World.PlaceFollowers);
        Assert.Equal(["2849=1", "2849=0"], rig.States);                           // the flag after the gather is set: states 1 then 0
    }

    [Fact]
    public void TheFollowersButtonDisbandsAPlacedPartyAndCyclesItsLookTheOtherWay()
    {
        var rig = OpenRig();
        rig.World.PlaceFollowers = true;

        rig.Press(CommandBarWindow.FollowersControl);

        Assert.False(rig.World.PlaceFollowers);
        Assert.Equal(["2849=4", "2849=5"], rig.States);
    }

    [Fact]
    public void TheGameMenuIsRunWithItsLabelsAndTheFirstAnswerSavesAfterStoppingTheGame()
    {
        var rig = OpenRig();
        rig.Answers.Enqueue(1);

        var answer = rig.Press(CommandBarWindow.GameMenuButton);

        Assert.Equal(0, answer);
        Assert.Equal(["92,71 GAME 1 [SAVE|QUIT|CANCEL]"], rig.Menus);
        Assert.Equal(["stop", "save"], rig.Log);
        Assert.False(rig.Bar_.IsOpen);
    }

    [Fact]
    public void TheGameMenusSecondAnswerEndsTheDialogLoopAndAnswersMinusOne()
    {
        var rig = OpenRig();
        rig.World.Screens.Dialog = true;
        rig.Answers.Enqueue(2);

        var answer = rig.Press(CommandBarWindow.GameMenuButton);

        Assert.Equal(-1, answer);
        Assert.False(rig.World.Screens.Dialog);
        Assert.False(rig.Bar_.IsOpen);
    }

    [Fact]
    public void InCombatTheGameMenuHasNoFirstLabelAndItsOwnTitle()
    {
        var rig = OpenRig();
        rig.World.Registers.Mode = 1;
        rig.Answers.Enqueue(0);

        rig.Press(CommandBarWindow.GameMenuButton);

        Assert.Equal(["92,71 COMBAT 1 [-|QUIT|CANCEL]"], rig.Menus);
    }

    [Fact]
    public void ACancelledMenuShowsTheBarAgainReleasesTheButtonAndRestoresTheFollowersButton()
    {
        var rig = OpenRig();
        rig.Answers.Enqueue(0);

        var answer = rig.Press(CommandBarWindow.GameMenuButton);

        Assert.Equal(0, answer);
        Assert.True(rig.Bar_.IsOpen);
        Assert.Equal(["283D=4", "283D=5", "2849=4", "2849=5"], rig.States);
    }

    [Fact]
    public void ACancelledMenuInCombatHidesTheFollowersButton()
    {
        var rig = OpenRig();
        rig.World.Registers.Mode = 1;
        rig.Answers.Enqueue(0);

        rig.Press(CommandBarWindow.FileMenuButton);

        Assert.Equal(["283E=4", "283E=5", "2849=1"], rig.States);
    }

    [Fact]
    public void TheFileMenuLoadsSavesOrQuitsToTheTitle()
    {
        var rig = OpenRig();
        rig.Answers.Enqueue(1);
        rig.Press(CommandBarWindow.FileMenuButton);
        Assert.Equal(["load"], rig.Log);
        Assert.Equal(["92,71 FILE 1 [LOAD|SAVE|QUIT TO TITLE]"], rig.Menus);

        rig = OpenRig();
        rig.Answers.Enqueue(2);
        rig.Press(CommandBarWindow.FileMenuButton);
        Assert.Equal(["save"], rig.Log);

        rig = OpenRig();
        rig.Answers.Enqueue(3);
        rig.Press(CommandBarWindow.FileMenuButton);
        Assert.True(rig.World.GameOver);
        Assert.False(rig.Bar_.IsOpen);
    }

    [Fact]
    public void TheFileMenuInCombatHasNoSaveLabel()
    {
        var rig = OpenRig();
        rig.World.Registers.Mode = 1;
        rig.Answers.Enqueue(0);

        rig.Press(CommandBarWindow.FileMenuButton);

        Assert.Equal(["92,71 FCOMBAT 1 [LOAD|-|QUIT TO TITLE]"], rig.Menus);
    }

    [Fact]
    public void TheModeButtonsSetTheInputModeCloseTheBarAndResumeTheScene()
    {
        foreach (var (button, mode) in new[] { (CommandBarWindow.ExploreButton, 1), (CommandBarWindow.ScenesButton, 2), (CommandBarWindow.CombatButton, 4) })
        {
            var rig = OpenRig();

            rig.Press(button);

            Assert.False(rig.Bar_.IsOpen);
            Assert.Equal(mode, rig.World.Engine.Input.ControlMode);
            Assert.NotEqual(2, rig.World.SceneMode);                                // the scene resumed
        }
    }

    [Fact]
    public void TheStatisticsAndInventoryButtonsCloseTheBarAndOpenTheirScreensForTheSelectedMember()
    {
        var rig = OpenRig();
        rig.World.Registers.SelectedActor = 1;

        rig.Press(CommandBarWindow.StatisticsButton);

        Assert.False(rig.Bar_.IsOpen);
        Assert.Equal(CharacterScreen.Statistics, rig.World.Screens.Open);
        Assert.Equal(1, rig.World.Screens.Actor);

        rig.World.Screens.CloseStatistics();
        rig.World.Registers.SelectedActor = 2;
        rig.Press(CommandBarWindow.InventoryButton);

        Assert.Equal(CharacterScreen.Inventory, rig.World.Screens.Open);
        Assert.Equal(2, rig.World.Screens.Actor);
    }

    [Fact]
    public void TheMapButtonClosesTheBarAndOpensTheMap()
    {
        var rig = OpenRig();

        rig.Press(CommandBarWindow.MapButton);

        Assert.False(rig.Bar_.IsOpen);
        Assert.True(rig.World.Automap.IsOpen);
    }

    [Fact]
    public void TheExitButtonCloseTheBarAndResumeTheScene()
    {
        var rig = OpenRig();

        rig.Press(CommandBarWindow.ExitButton);

        Assert.False(rig.Bar_.IsOpen);
        Assert.NotEqual(2, rig.World.SceneMode);
    }

    [Fact]
    public void TheSpellAndEffectButtonsAreLitCloseTheBarAndOpenTheirScreensForTheSelectedMember()
    {
        var rig = OpenRig();
        rig.World.Registers.SelectedActor = 2;

        rig.Press(CommandBarWindow.SpellsButton);
        rig.Press(CommandBarWindow.BarEffectsButton);

        Assert.Equal(["spells 2", "effects 2"], rig.Log);
        Assert.Equal(["2C29=4", "2C29=4", "2C2A=4", "2C2A=4"], rig.States);               // pressed by the callback for every control, again by the case
    }

    [Fact]
    public void TheCentreButtonResumesTheSceneAndHighlightsTheSelectedMemberThreeTimes()
    {
        var rig = OpenRig();
        rig.World.Registers.SelectedActor = 1;

        rig.Press(CommandBarWindow.CentreButton);

        Assert.Equal(["highlight 1", "highlight 1", "highlight 1"], rig.Log);
        Assert.False(rig.Bar_.IsOpen);
    }

    [Fact]
    public void AControlTheBarDoesNotKnowIsPressedAndNothingMore()
    {
        var rig = OpenRig();

        var answer = rig.Press(0x2000);

        Assert.Equal(0, answer);
        Assert.Empty(rig.Log);
        Assert.True(rig.Bar_.IsOpen);
    }

    [Fact]
    public void AMessageOfAnotherKindDoesNothing()
    {
        var rig = OpenRig();

        Assert.Equal(0, rig.Bar_.Message(GuiMessage.Of(3), rig.Services));
        Assert.True(rig.Bar_.IsOpen);
    }
}
