using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>The taking down of the overlay 154 popups (src/DarkSun.Core/World/PartyScreens/PopupWindows.cs): sub_5F7F8, sub_5FE89, sub_5FF5B and sub_607D8 from their matched C.</summary>
public sealed class PopupWindowsTests
{
    private const int SceneRunning = 1;
    private const int SceneSuspended = 2;

    private sealed class Frames : IPieceBitmap
    {
        public int Width(int frame) => 1;

        public int Height(int frame) => 1;

        public void Draw(int x, int y, int frame)
        {
        }
    }

    private sealed class Rig
    {
        public Rig(GameWorld? world = null)
        {
            Manager = new ManagerRig();
            World = world ?? PartyScreenRulesTests.PartyWorld();
            Dispatcher = new GuiDispatcher(Manager.Windows, Manager.KeyTarget);
            Modes = [];
            Popups = new PopupWindows(World, Manager.Manager, Dispatcher, Manager.Display, Modes.Add);
        }

        public ManagerRig Manager { get; }

        public GameWorld World { get; }

        public GuiDispatcher Dispatcher { get; }

        public List<int> Modes { get; }

        public PopupWindows Popups { get; }

        public List<string> Log => Manager.Log;

        public GuiOpenWindow Open(int x = 10) => Manager.AddWindow(x, 10, 40, 40);

        public int Presents => Log.Count(c => c == "present");
    }

    // the scene as a popup that suspended it leaves it: running again after the tail
    private static void SuspendScene(Rig rig) => rig.World.SceneMode = SceneSuspended;

    [Fact]
    public void TakingDownThePopupRestoresTheInputModeClosesTheWindowAndClearsTheCell()
    {
        var rig = new Rig();
        var popup = rig.Open();
        rig.Popups.Popup = popup;
        rig.Popups.ClosePopup();
        Assert.Equal([PopupWindows.SceneInputMode], rig.Modes);
        Assert.Null(rig.Popups.Popup);
        Assert.Empty(rig.Manager.Windows.Windows);
        Assert.Equal(0, rig.Presents);                                   // the scene was not suspended by the popup: nothing is exchanged
    }

    [Fact]
    public void APopupThatSuspendedTheSceneResumesItRefreshesAndExchangesTheDisplay()
    {
        var rig = new Rig();
        SuspendScene(rig);
        rig.Popups.Popup = rig.Open();
        rig.Popups.PopupSuspendedScene = 1;
        rig.Popups.ClosePopup();
        Assert.Equal(SceneRunning, rig.World.SceneMode);
        Assert.True(rig.World.WorldEnabled);
        Assert.Equal(0, rig.Popups.PopupSuspendedScene);
        Assert.Equal(2, rig.Presents);                                   // the refresh (sub_39A8E) and sub_284FD(1) each exchange the display
        Assert.Equal(1, rig.Manager.Cursor.RedrawPending);
    }

    [Fact]
    public void OnlyTheValueOneOfTheFlagResumesTheScene()
    {
        var rig = new Rig();
        SuspendScene(rig);
        rig.Popups.PopupSuspendedScene = 2;
        rig.Popups.ClosePopup();
        Assert.Equal(SceneSuspended, rig.World.SceneMode);
        Assert.Equal(0, rig.Popups.PopupSuspendedScene);
    }

    [Fact]
    public void TakingDownAPopupThatIsNotThereStillSetsTheInputModeAndAnswersNothing()
    {
        var rig = new Rig();
        rig.Popups.ClosePopup();
        Assert.Equal([4], rig.Modes);
        Assert.Null(rig.Popups.Popup);
    }

    [Fact]
    public void ClosingNoMessageWindowDoesNothingAtAll()
    {
        var rig = new Rig();
        rig.Popups.Countdown = 5;
        rig.Popups.HoldCountdown = 1;
        rig.Popups.MessageSuspendedScene = 1;
        rig.Popups.CloseMessage();
        Assert.Equal((5, 1, 1), (rig.Popups.Countdown, rig.Popups.HoldCountdown, rig.Popups.MessageSuspendedScene));
        Assert.Empty(rig.Log);
    }

    [Fact]
    public void ClosingTheMessageWindowClearsTheCountdownTheIdleCallbackAndTheWindow()
    {
        var rig = new Rig();
        rig.Dispatcher.SetIdleCallback(_ => 1);
        rig.Popups.Message = rig.Open();
        rig.Popups.Countdown = 0x2710;
        rig.Popups.HoldCountdown = 1;
        rig.Popups.CloseMessage();
        Assert.Null(rig.Popups.Message);
        Assert.Null(rig.Dispatcher.IdleCallback);
        Assert.Equal((0, 0), (rig.Popups.Countdown, rig.Popups.HoldCountdown));
        Assert.Empty(rig.Manager.Windows.Windows);
        Assert.Equal(0, rig.Presents);
    }

    [Fact]
    public void ClosingAMessageThatSuspendedTheSceneResumesItAndShowsTheScreenWindowThatIsUp()
    {
        var rig = new Rig();
        SuspendScene(rig);
        var screen = rig.Open(60);
        rig.Popups.ActiveScreenWindow = screen;
        rig.Popups.Message = rig.Open();
        rig.Popups.MessageSuspendedScene = 1;
        rig.Popups.CloseMessage();
        Assert.Equal(SceneRunning, rig.World.SceneMode);
        Assert.Equal(0, rig.Popups.MessageSuspendedScene);
        Assert.Same(screen, rig.Manager.Windows.Active);                 // the show makes the window the active one
        Assert.Equal(GuiControls.ShownWindowState, screen.Flags & 0x1F);
        // the tail (refresh and exchange), then the window's show (its own exchange) and the exchange after it
        Assert.Equal(4, rig.Presents);
    }

    [Fact]
    public void ClosingAMessageThatLeftTheSceneAloneStillShowsTheScreenWindow()
    {
        var rig = new Rig();
        var screen = rig.Open(60);
        rig.Popups.ActiveScreenWindow = screen;
        rig.Popups.Message = rig.Open();
        rig.Popups.CloseMessage();
        Assert.Equal(0, rig.World.SceneMode);
        Assert.Same(screen, rig.Manager.Windows.Active);
        Assert.Equal(2, rig.Presents);
    }

    private static GuiMessage Key(int word) => GuiMessage.Of(GuiEvent.Key, 0, 0, 0, 0, 0, word);

    private static Rig WithMessage(int countdown = 3)
    {
        var rig = new Rig();
        rig.Popups.Message = rig.Open();
        rig.Popups.Countdown = (short)countdown;
        return rig;
    }

    [Fact]
    public void ACloseRequestClosesTheMessageWindow()
    {
        var rig = WithMessage();
        Assert.Equal(-1, rig.Popups.MessageCallback(GuiMessage.Of(GuiEvent.Close)));
        Assert.Null(rig.Popups.Message);
        Assert.Equal(0, rig.Popups.Countdown);
    }

    [Fact]
    public void AKeyWordBelowNineHoldsTheCountdown()
    {
        var rig = WithMessage();
        Assert.Equal(0, rig.Popups.MessageCallback(Key(8)));
        Assert.Equal(1, rig.Popups.HoldCountdown);
        Assert.Equal(3, rig.Popups.Countdown);
        Assert.NotNull(rig.Popups.Message);
        // the held countdown does not run down on the messages that follow
        Assert.Equal(0, rig.Popups.MessageCallback(GuiMessage.Of(3)));
        Assert.Equal(3, rig.Popups.Countdown);
    }

    [Fact]
    public void AKeyWordWithTheModifierBitAndALowRestCountsTheCountdownDownOnce()
    {
        var rig = WithMessage();
        rig.Popups.HoldCountdown = 1;
        Assert.Equal(0, rig.Popups.MessageCallback(Key(0x0805)));
        Assert.Equal(0, rig.Popups.HoldCountdown);                       // the hold is cleared, and the countdown is counted down even though it was held
        Assert.Equal(2, rig.Popups.Countdown);
        Assert.NotNull(rig.Popups.Message);
    }

    [Fact]
    public void ACountdownOfZeroWrapsWhenTheModifierKeyCountsItDown()
    {
        var rig = WithMessage(0);
        rig.Popups.MessageCallback(Key(0x0800));
        Assert.Equal(-1, rig.Popups.Countdown);
        Assert.NotNull(rig.Popups.Message);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(0x1C0D)]
    [InlineData(0x0809)]
    public void AnyOtherKeyEndsTheCountdownAndClosesTheWindow(int word)
    {
        var rig = WithMessage();
        Assert.Equal(-1, rig.Popups.MessageCallback(Key(word)));
        Assert.Null(rig.Popups.Message);
        Assert.Equal(0, rig.Popups.Countdown);
        Assert.Equal(0, rig.Popups.HoldCountdown);
    }

    [Fact]
    public void AClickClosesTheWindowWithoutTouchingTheHold()
    {
        var rig = WithMessage();
        rig.Popups.HoldCountdown = 1;
        Assert.Equal(-1, rig.Popups.MessageCallback(GuiMessage.ControlPressed(5)));
        Assert.Null(rig.Popups.Message);
    }

    [Fact]
    public void AnyOtherMessageCountsTheCountdownDownAndClosesTheWindowWhenItHasRunOut()
    {
        var rig = WithMessage(2);
        Assert.Equal(0, rig.Popups.MessageCallback(GuiMessage.Of(3)));
        Assert.Equal(1, rig.Popups.Countdown);
        Assert.Equal(0, rig.Popups.MessageCallback(GuiMessage.Of(5)));
        Assert.Equal(0, rig.Popups.Countdown);
        Assert.NotNull(rig.Popups.Message);
        Assert.Equal(-1, rig.Popups.MessageCallback(GuiMessage.Of(3)));
        Assert.Null(rig.Popups.Message);
    }

    [Fact]
    public void ADeadCountdownClosesEvenWhileItIsHeld()
    {
        var rig = WithMessage(0);
        rig.Popups.HoldCountdown = 1;
        Assert.Equal(-1, rig.Popups.MessageCallback(GuiMessage.Of(4)));
        Assert.Null(rig.Popups.Message);
    }

    [Fact]
    public void ClosingTheGameMenuWithoutItsWindowOnlyClosesTheDetails()
    {
        var rig = new Rig();
        rig.Popups.GameMenuSuspendedScene = 1;
        SuspendScene(rig);
        rig.Popups.CloseGameMenu();
        Assert.Equal(SceneSuspended, rig.World.SceneMode);               // the flag is not looked at without a window
        Assert.Equal(1, rig.Popups.GameMenuSuspendedScene);
        Assert.Empty(rig.Log);
    }

    [Fact]
    public void ClosingTheGameMenuGivesUpTheFrameSetClosesTheWindowAndForgetsTheScreenWindow()
    {
        var rig = new Rig();
        var menu = rig.Open();
        rig.Popups.GameMenu = menu;
        rig.Popups.ActiveScreenWindow = menu;
        rig.World.ScreenWindow.Frames = new Frames();
        rig.Popups.CloseGameMenu();
        Assert.Null(rig.Popups.GameMenu);
        Assert.Null(rig.Popups.ActiveScreenWindow);
        Assert.Null(rig.World.ScreenWindow.Frames);
        Assert.Empty(rig.Manager.Windows.Windows);
    }

    [Fact]
    public void AGameMenuThatSuspendedTheSceneResumesItWhenItCloses()
    {
        var rig = new Rig();
        SuspendScene(rig);
        rig.Popups.GameMenu = rig.Open();
        rig.Popups.GameMenuSuspendedScene = 1;
        rig.Popups.CloseGameMenu();
        Assert.Equal(SceneRunning, rig.World.SceneMode);
        Assert.Equal(0, rig.Popups.GameMenuSuspendedScene);
        Assert.Equal(2, rig.Presents);
    }

    [Fact]
    public void TheOpenItemDetailsAreClosedBeforeTheGameMenuAndEvenWithoutAMenuWindow()
    {
        var w = new PartsWorld();
        w.Describe(3, 120, 4, 14);
        w.World.ItemUse.OpenDetails(3, 10, 10, 0);
        Assert.True(w.World.ItemUse.DetailsOpen);
        var rig = new Rig(w.World);
        rig.Popups.CloseGameMenu();
        Assert.False(w.World.ItemUse.DetailsOpen);
    }
}
