namespace DarkSun.Presentation.Tests;

/// <summary>Where the current portrait goes (sub_85F7F), from the matched C of overlay 185.</summary>
public sealed class PortraitPlacementTests
{
    [Fact]
    public void TheTextWindowDrawsItAtSixteenThirteen()
    {
        Assert.Equal((16, 13), PortraitPlacement.Where(textWindowOpen: true, inventoryWindowOpen: false));
    }

    [Fact]
    public void TheInventoryWindowDrawsItAtTwoSixtyEighteen()
    {
        Assert.Equal((260, 18), PortraitPlacement.Where(textWindowOpen: false, inventoryWindowOpen: true));
        // when both are open the inventory's place wins
        Assert.Equal((260, 18), PortraitPlacement.Where(textWindowOpen: true, inventoryWindowOpen: true));
    }

    [Fact]
    public void WithNoWindowOpenNothingIsDrawn()
    {
        Assert.Null(PortraitPlacement.Where(textWindowOpen: false, inventoryWindowOpen: false));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(37, 0)]
    public void PortraitZeroIsTheEmptyFrame(int portrait, int frame)
    {
        Assert.Equal(frame, PortraitPlacement.Frame(portrait));
    }
}
