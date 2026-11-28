using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The region and rectangle touch test (src/DarkSun.Core/Frontend/GuiRegion.Touches.cs): sub_3E59D from its matched C.</summary>
public sealed class GuiRegionTouchesTests
{
    private static GuiRegion Of(params GuiRectangle[] rectangles)
    {
        var region = new GuiRegion();
        foreach (var rectangle in rectangles)
        {
            region.Add(rectangle);
        }
        return region;
    }

    [Fact]
    public void ARegionWithoutRectanglesTouchesNothing()
    {
        Assert.False(new GuiRegion().Touches(new GuiRectangle(0, 0, 100, 100)));
    }

    [Fact]
    public void AnyOverlappingRectangleIsAHit()
    {
        var region = Of(new GuiRectangle(0, 0, 10, 10), new GuiRectangle(50, 50, 60, 60));
        Assert.True(region.Touches(new GuiRectangle(55, 55, 70, 70)));
        Assert.True(region.Touches(new GuiRectangle(5, 5, 6, 6)));
        Assert.False(region.Touches(new GuiRectangle(20, 20, 30, 30)));
    }

    [Fact]
    public void TouchingEdgesCount()
    {
        var region = Of(new GuiRectangle(0, 0, 10, 10));
        Assert.True(region.Touches(new GuiRectangle(10, 10, 20, 20)));
        Assert.False(region.Touches(new GuiRectangle(11, 0, 20, 10)));
    }

    [Fact]
    public void OnlyTheRectanglesInUseAreTested()
    {
        var region = Of(new GuiRectangle(0, 0, 1, 1));
        Assert.False(region.Touches(new GuiRectangle(50, 50, 60, 60)));
        Assert.Equal(1, region.Count);
    }
}
