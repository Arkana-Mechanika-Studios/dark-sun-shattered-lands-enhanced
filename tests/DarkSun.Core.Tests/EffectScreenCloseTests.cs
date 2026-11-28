using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>The effect screen's closing (overlay 187, sub_8698A, matched C), from the original's code. The original has no captured case for it.</summary>
public sealed class EffectScreenCloseTests
{
    private const short Member = 2;

    private sealed class Rig
    {
        public GameWorld World { get; } = PartyScreenRulesTests.PartyWorld();

        public RecordingPartyPresentation Draws { get; } = new();

        public PartsCanvas Window { get; } = new() { Controls = new GuiControls([]) };

        public Rig()
        {
            World.PartyPresentation = Draws;
            World.Inventory.State.SelectedActor = Member;
            World.ScreenWindow.Frames = new NamedBitmap("frames", 20, 20, []);
        }
    }

    [Fact]
    public void ClosingRemembersTheMemberAndTheScreenClearsTheCallbackAndTheFramesAndTakesTheWindowAway()
    {
        var rig = new Rig();
        var dispatcher = new GuiDispatcher(new GuiWindowList(), new GuiKeyTarget());
        dispatcher.SetIdleCallback(_ => 0);
        var screen = rig.World.EffectScreen;
        screen.Dispatcher = dispatcher;
        screen.Window = rig.Window;
        rig.World.ScreenWindow.Controls = rig.Window.Controls;

        screen.Close();

        Assert.Equal(Member, rig.World.Screens.RememberedActor);
        Assert.Equal(RememberedScreenKind.Effects, rig.World.Screens.RememberedScreen[Member]);
        Assert.Null(dispatcher.IdleCallback);
        Assert.Null(rig.World.ScreenWindow.Frames);
        Assert.Null(screen.Window);
        Assert.Null(rig.World.ScreenWindow.Controls);
        Assert.Equal(["close effect"], rig.Draws.Calls);
    }

    [Fact]
    public void ClosingWithoutAWindowTakesNothingAwayButStillRemembersTheScreen()
    {
        var rig = new Rig();

        rig.World.EffectScreen.Close();

        Assert.Equal(RememberedScreenKind.Effects, rig.World.Screens.RememberedScreen[Member]);
        Assert.Null(rig.World.ScreenWindow.Frames);
        Assert.Empty(rig.Draws.Calls);
    }

    [Fact]
    public void ClosingLeavesAnotherWindowsControlsAlone()
    {
        var rig = new Rig();
        var other = new GuiControls([]);
        rig.World.ScreenWindow.Controls = other;
        rig.World.EffectScreen.Window = rig.Window;

        rig.World.EffectScreen.Close();

        Assert.Same(other, rig.World.ScreenWindow.Controls);
        Assert.Equal(["close effect"], rig.Draws.Calls);
    }

    [Fact]
    public void ClosingTwiceClosesTheWindowOnce()
    {
        var rig = new Rig();
        rig.World.EffectScreen.Window = rig.Window;

        rig.World.EffectScreen.Close();
        rig.World.EffectScreen.Close();

        Assert.Equal(["close effect"], rig.Draws.Calls);
    }
}
