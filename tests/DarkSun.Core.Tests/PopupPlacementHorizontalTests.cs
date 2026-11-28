using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The horizontal popup placement (exe 0x62746); the original has no cases for it, so the expectations are read from the matched C.</summary>
public sealed class PopupPlacementHorizontalTests
{
    [Theory]
    [InlineData(10, 20, 100, 30)] // fits: x + offset
    [InlineData(100, 0, 220, 100)] // the sum is 320, which still fits: the test is "greater than"
    [InlineData(100, 0, 221, -121)] // 321 passes the screen: x - width
    [InlineData(200, 12, 140, 60)] // the popup beside an actor, width 0x8C, flips to the left
    [InlineData(0, 5, 400, -400)] // the flip does not check that the left side fits
    public void ThePopupGoesRightOfThePointUnlessItWouldPassTheScreen(int x, int offset, int width, int expected)
    {
        Assert.Equal(expected, PopupPlacement.Horizontal(x, offset, width));
    }

    [Fact]
    public void TheSumWrapsAsAWord()
    {
        // 32767 + 1 + 1 wraps to -32767 in a 16-bit int, which is not above 320, so the popup goes right: 32767 + 1 wraps to -32768
        Assert.Equal(-32768, PopupPlacement.Horizontal(32767, 1, 1));
        // the same arguments passed as large ints are words too
        Assert.Equal(-32768, PopupPlacement.Horizontal(0x17FFF, 0x10001, 1));
    }

    [Fact]
    public void ANegativeWidthMovesTheLeftEdgeRight()
    {
        // x + offset + width = 100 + 50 - 10 = 140 fits
        Assert.Equal(150, PopupPlacement.Horizontal(100, 50, -10));
    }
}
