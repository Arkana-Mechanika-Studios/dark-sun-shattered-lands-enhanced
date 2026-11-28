using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The bounds pass of a clip region (sub_3F746, symbolic assembly). The original's two list cases replay in RegionBoundsReplayTests.</summary>
public sealed class GuiRegionBoundsTests
{
    private static GuiRegion Region(params GuiRectangle[] rectangles)
    {
        var region = new GuiRegion();
        foreach (var rectangle in rectangles)
        {
            region.Add(rectangle);
        }
        return region;
    }

    [Fact]
    public void TheBoundsAreTheSmallestRectangleHoldingEveryUsedRectangle()
    {
        var region = Region(new GuiRectangle(3, 4, 8, 9), new GuiRectangle(-5, 7, 6, 12), new GuiRectangle(1, -3, 20, 2));

        Assert.Equal(1, GuiRegionBounds.Recompute(region));

        Assert.Equal(new GuiRectangle(-5, -3, 20, 12), region.Bounds);
        Assert.Equal(3, region.Count);
    }

    [Fact]
    public void ASingleRectangleIsItsOwnBoundsWhateverTheOldBoundsWere()
    {
        var region = Region(new GuiRectangle(3, 4, 8, 9));
        region.Bounds = new GuiRectangle(101, 102, 103, 104);

        Assert.Equal(1, GuiRegionBounds.Recompute(region));

        Assert.Equal(new GuiRectangle(3, 4, 8, 9), region.Bounds);
    }

    [Fact]
    public void TheOldBoundsAreIgnoredEvenWhenTheyAreWiderThanTheRectangles()
    {
        var region = Region(new GuiRectangle(5, 5, 6, 6), new GuiRectangle(0, 0, 100, 100));
        region.Bounds = new GuiRectangle(-1000, -1000, 1000, 1000);

        GuiRegionBounds.Recompute(region);

        Assert.Equal(new GuiRectangle(0, 0, 100, 100), region.Bounds);
    }

    [Fact]
    public void AnEmptyRegionIsClearedAndAnswersZero()
    {
        var region = new GuiRegion { Bounds = new GuiRectangle(1, 2, 3, 4) };

        Assert.Equal(0, GuiRegionBounds.Recompute(region));

        Assert.Equal(default, region.Bounds);
        Assert.Equal(0, region.Count);
    }

    [Fact]
    public void TheStartingBoundsLimitTheExtremes()
    {
        // the maxima start at 0x8001 (-32767) and the minima at 0x7FFF, so the most extreme words stop there
        var region = Region(new GuiRectangle(32767, 32767, -32768, -32768));

        GuiRegionBounds.Recompute(region);

        Assert.Equal(new GuiRectangle(32767, 32767, -32767, -32767), region.Bounds);
    }

    [Fact]
    public void AnEdgeWiderThanAWordIsTakenAsItsLowWord()
    {
        var region = Region(new GuiRectangle(0x10005, 0, 0x10009, 4));

        GuiRegionBounds.Recompute(region);

        Assert.Equal(new GuiRectangle(5, 0, 9, 4), region.Bounds);
    }
}
