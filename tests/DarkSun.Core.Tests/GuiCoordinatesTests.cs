using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The grid snap of the mouse code (src/DarkSun.Core/Frontend/GuiCoordinates.cs): sub_395BC from its C.</summary>
public sealed class GuiCoordinatesTests
{
    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(7, 8, 0, 8)]
    [InlineData(15, 16, 8, 16)]
    [InlineData(319, 199, 312, 192)]
    [InlineData(-1, -8, -8, -8)]
    [InlineData(-9, -7, -16, -8)]
    public void BothCoordinatesAreRoundedDownToAMultipleOfEight(int x, int y, int expectedX, int expectedY)
    {
        Assert.Equal(0, GuiCoordinates.SnapToGrid(x, y, out var snappedX, out var snappedY));
        Assert.Equal(expectedX, snappedX);
        Assert.Equal(expectedY, snappedY);
    }

    [Fact]
    public void ThePositionIsASignedSixteenBitWord()
    {
        GuiCoordinates.SnapToGrid(0xFFFF, 0x8001, out var x, out var y);
        Assert.Equal(-8, x);
        Assert.Equal(-32768, y);
    }
}
