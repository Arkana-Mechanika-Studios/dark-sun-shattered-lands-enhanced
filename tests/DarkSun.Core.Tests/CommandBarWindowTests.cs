using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>The command bar's closing (overlay 165, sub_6B8E7), from the original's matched C. The original has no captured case for it.</summary>
public sealed class CommandBarWindowTests
{
    [Fact]
    public void ClosingAnOpenBarTakesItAwayOnce()
    {
        var world = PartyScreenRulesTests.PartyWorld();
        var draws = new RecordingPartyPresentation();
        world.PartyPresentation = draws;
        world.CommandBar.IsOpen = true;

        world.CommandBar.Close();
        Assert.False(world.CommandBar.IsOpen);
        Assert.Equal(["close"], draws.Calls);

        world.CommandBar.Close();                                                 // no window now: nothing is closed again
        Assert.Equal(["close"], draws.Calls);
    }

    [Fact]
    public void ClosingABarThatIsNotUpShowsNothingAndLeavesItClosed()
    {
        var world = PartyScreenRulesTests.PartyWorld();
        var draws = new RecordingPartyPresentation();
        world.PartyPresentation = draws;
        world.CommandBar.Close();
        Assert.False(world.CommandBar.IsOpen);
        Assert.Empty(draws.Calls);
    }

    [Fact]
    public void TheWorldHoldsOneBarAndTheDefaultPresentationShowsNothing()
    {
        var world = PartyScreenRulesTests.PartyWorld();
        Assert.Same(world.CommandBar, world.CommandBar);
        Assert.IsType<NullPartyPresentation>(world.PartyPresentation);
        world.CommandBar.IsOpen = true;
        world.CommandBar.Close();
        Assert.False(world.CommandBar.IsOpen);
    }
}
