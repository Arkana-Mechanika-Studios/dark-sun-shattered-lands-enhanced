using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>The effect screen's window message callback (sub_86A0D, symbolic assembly). No original case captured it; the expectations are worked out from the code.</summary>
public sealed class EffectScreenMessageTests
{
    internal sealed class Hud : IHudCallbacks
    {
        public List<string> Calls { get; } = [];

        public Action? LastCloser { get; private set; }

        public int Main(GuiMessage message, Action? close)
        {
            Calls.Add($"main {message.Event}");
            LastCloser = close;
            return 5;
        }

        public int Portrait(GuiMessage message, Action? close)
        {
            Calls.Add($"portrait {message.ControlId:X}");
            LastCloser = close;
            return 5;
        }

        public int Strip(GuiMessage message, Action? close)
        {
            Calls.Add($"strip {message.ControlId:X}");
            LastCloser = close;
            return 5;
        }
    }

    private static (EffectScreenOpenerTests.Rig Rig, Hud Hud, List<string> Flushed) Make()
    {
        var rig = new EffectScreenOpenerTests.Rig();
        return (rig, new Hud(), []);
    }

    [Fact]
    public void ACloseRequestClosesTheScreenEndsTheDialogAndAnswersMinusOne()
    {
        var (rig, hud, flushed) = Make();
        rig.World.Screens.Dialog = true;
        rig.World.Inventory.State.SelectedActor = 2;

        var answer = rig.Screen.Message(GuiMessage.CloseRequest(), hud, () => flushed.Add("flush"));

        Assert.Equal(-1, answer);
        Assert.False(rig.World.Screens.Dialog);
        Assert.Equal(RememberedScreenKind.Effects, rig.World.Screens.RememberedScreen[2]);                   // the screen closed: the effect screen is the one remembered
        Assert.Empty(flushed);
        Assert.Empty(hud.Calls);
    }

    [Fact]
    public void AKeyGoesToTheMainCallbackWithTheScreensCloser()
    {
        var (rig, hud, flushed) = Make();

        var answer = rig.Screen.Message(GuiMessage.KeyPressed(0x1E61), hud, () => flushed.Add("flush"));

        Assert.Equal(0, answer);
        Assert.Equal(["main 6"], hud.Calls);
        Assert.Equal(["flush"], flushed);
        Assert.NotNull(hud.LastCloser);
    }

    [Theory]
    [InlineData(0x2C24)]
    [InlineData(0x2C27)]
    public void APortraitGoesToThePortraitCallback(int control)
    {
        var (rig, hud, flushed) = Make();

        rig.Screen.Message(GuiMessage.ControlPressed(control), hud, () => flushed.Add("flush"));

        Assert.Equal([$"portrait {control:X}"], hud.Calls);
        Assert.Equal(["flush"], flushed);
    }

    [Theory]
    [InlineData(0x2C28)]
    [InlineData(0x2C29)]
    [InlineData(0x2C2B)]
    [InlineData(0x2BCD)]
    [InlineData(0x283C)]
    public void AnyOtherControlGoesToThePartyStripsCallback(int control)
    {
        var (rig, hud, _) = Make();

        rig.Screen.Message(GuiMessage.ControlPressed(control), hud, () => { });

        Assert.Equal([$"strip {control:X}"], hud.Calls);
    }

    [Fact]
    public void TheEffectScreensOwnButtonDoesNothingButFlush()
    {
        var (rig, hud, flushed) = Make();

        Assert.Equal(0, rig.Screen.Message(GuiMessage.ControlPressed(0x2C2A), hud, () => flushed.Add("flush")));

        Assert.Empty(hud.Calls);
        Assert.Equal(["flush"], flushed);
    }

    [Fact]
    public void TheCloserTheCallbacksAreGivenClosesTheScreen()
    {
        var (rig, hud, _) = Make();
        rig.World.Inventory.State.SelectedActor = 3;

        rig.Screen.Message(GuiMessage.KeyPressed(0x1E61), hud, () => { });
        hud.LastCloser!();

        Assert.Equal(RememberedScreenKind.Effects, rig.World.Screens.RememberedScreen[3]);
    }

    [Fact]
    public void AMessageOfAnotherKindDoesNothingButFlush()
    {
        var (rig, hud, flushed) = Make();

        Assert.Equal(0, rig.Screen.Message(GuiMessage.Of(3), hud, () => flushed.Add("flush")));

        Assert.Empty(hud.Calls);
        Assert.Equal(["flush"], flushed);
    }
}
