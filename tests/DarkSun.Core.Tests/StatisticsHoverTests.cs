using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>The statistics screen's hover reset (overlay 199, sub_91F93), from its matched C. The original has no captured case for it.</summary>
public sealed class StatisticsHoverTests
{
    [Fact]
    public void ResetClearsTheItemsAndTheTextsOfAllThreeLines()
    {
        var world = PartyScreenRulesTests.PartyWorld();
        var hover = world.StatisticsHover;
        for (var line = 0; line < StatisticsHover.Lines; line++)
        {
            hover.Items[line] = 100 + line;
            hover.Texts[line] = 200 + line;
        }

        hover.Reset();

        Assert.Equal([-1, -1, -1], hover.Items);
        Assert.Equal([-1, -1, -1], hover.Texts);
    }

    [Fact]
    public void TheItemsAreTheCharacterScreensOwnTableSoItsClickHandlerSeesTheReset()
    {
        var world = PartyScreenRulesTests.PartyWorld();
        world.Screens.StatisticsItems[1] = 42;

        world.StatisticsHover.Reset();

        Assert.Equal(-1, world.Screens.StatisticsItems[1]);
        Assert.Same(world.Screens.StatisticsItems, world.StatisticsHover.Items);
    }

    [Fact]
    public void TheWorldHoldsOneHoverAndItStartsClear()
    {
        var world = PartyScreenRulesTests.PartyWorld();
        Assert.Same(world.StatisticsHover, world.StatisticsHover);
        Assert.Equal([-1, -1, -1], world.StatisticsHover.Texts);
        world.StatisticsHover.Reset();
        Assert.Equal([-1, -1, -1], world.StatisticsHover.Items);
    }
}
