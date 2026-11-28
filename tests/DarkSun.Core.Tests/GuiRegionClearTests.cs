using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The region clear (src/DarkSun.Core/Frontend/GuiRegion.cs): sub_3D95E from its C.</summary>
public sealed class GuiRegionClearTests
{
    [Fact]
    public void ClearZeroesTheCountTheBoundsAndEverySlot()
    {
        var region = new GuiRegion();
        for (var i = 0; i < GuiRegion.Capacity; i++)
        {
            region.Add(new GuiRectangle(i + 1, i + 2, i + 3, i + 4));
        }
        region.Bounds = new GuiRectangle(1, 2, 3, 4);

        Assert.Equal(0, region.Clear());

        Assert.Equal(0, region.Count);
        Assert.Equal(default, region.Bounds);
        for (var slot = 0; slot < GuiRegion.Capacity; slot++)
        {
            Assert.Equal(default, region[slot]);
        }
        Assert.True(region.IsEmpty());
    }

    [Fact]
    public void AClearedRegionTakesRectanglesFromSlotZeroAgain()
    {
        var region = new GuiRegion();
        region.Add(new GuiRectangle(9, 9, 9, 9));
        region.Clear();
        Assert.Equal(0, region.Add(new GuiRectangle(1, 2, 3, 4)));
        Assert.Equal(new GuiRectangle(1, 2, 3, 4), region[0]);
        Assert.Equal(1, region.Count);
    }
}
