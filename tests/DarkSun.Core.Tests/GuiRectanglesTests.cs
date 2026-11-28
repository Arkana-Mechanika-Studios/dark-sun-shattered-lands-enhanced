using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The rectangle helpers; the original's cases replay in LegacyGeometryReplayTests.</summary>
public sealed class GuiRectanglesTests
{
    [Fact]
    public void SetStoresTheFourWordsInOrderAndNarrowsThem()
    {
        Assert.Equal(new GuiRectangle(1, 2, 3, 4), GuiRectangles.Set(1, 2, 3, 4));
        Assert.Equal(new GuiRectangle(-7, 9, -8, 0), GuiRectangles.Set(-7, 9, -8, 0));
        Assert.Equal(new GuiRectangle(-1, 0, 1, 2), GuiRectangles.Set(0xFFFF, 0x10000, 0x10001, 0x10002));
    }

    [Fact]
    public void OffsetAddsDxToTheXEdgesAndDyToTheYEdgesAndWraps()
    {
        Assert.Equal(new GuiRectangle(4, 0, 8, 4), GuiRectangles.Offset(new GuiRectangle(1, 2, 5, 6), 3, -2));
        Assert.Equal(new GuiRectangle(-32768, 32767, -32768, 32767), GuiRectangles.Offset(new GuiRectangle(32767, -32768, 32767, -32768), 1, -1));
    }

    [Fact]
    public void OverlapCountsTouchingEdgesAndASinglePoint()
    {
        var a = new GuiRectangle(0, 0, 10, 10);
        Assert.True(GuiRectangles.Overlap(a, new GuiRectangle(10, 10, 20, 20)));
        Assert.True(GuiRectangles.Overlap(a, new GuiRectangle(10, 0, 20, 10)));
        Assert.False(GuiRectangles.Overlap(a, new GuiRectangle(11, 0, 20, 10)));
        Assert.False(GuiRectangles.Overlap(a, new GuiRectangle(0, 11, 10, 20)));
        Assert.False(GuiRectangles.Overlap(a, new GuiRectangle(-4, -4, -1, -1)));
        Assert.True(GuiRectangles.Overlap(a, new GuiRectangle(1, 1, 2, 2)));
    }

    [Fact]
    public void IntersectWritesTheOverlapAndAnswersTrue()
    {
        var output = new GuiRectangle(101, 102, 103, 104);
        Assert.True(GuiRectangles.Intersect(new GuiRectangle(0, 0, 10, 10), new GuiRectangle(5, 5, 15, 15), ref output));
        Assert.Equal(new GuiRectangle(5, 5, 10, 10), output);
        output = new GuiRectangle(101, 102, 103, 104);
        Assert.True(GuiRectangles.Intersect(new GuiRectangle(0, 0, 10, 10), new GuiRectangle(-5, -5, 5, 5), ref output));
        Assert.Equal(new GuiRectangle(0, 0, 5, 5), output);
    }

    [Fact]
    public void AHorizontalFailureWritesNothing()
    {
        var output = new GuiRectangle(101, 102, 103, 104);
        Assert.False(GuiRectangles.Intersect(new GuiRectangle(0, 0, 10, 10), new GuiRectangle(20, 5, 30, 15), ref output));
        Assert.Equal(new GuiRectangle(101, 102, 103, 104), output);
        Assert.False(GuiRectangles.Intersect(new GuiRectangle(20, 5, 30, 15), new GuiRectangle(0, 0, 10, 10), ref output));
        Assert.Equal(new GuiRectangle(101, 102, 103, 104), output);
    }

    [Fact]
    public void AVerticalFailureKeepsTheLeftAndRightAlreadyWritten()
    {
        var output = new GuiRectangle(101, 102, 103, 104);
        Assert.False(GuiRectangles.Intersect(new GuiRectangle(0, 0, 10, 10), new GuiRectangle(5, 20, 15, 30), ref output));
        Assert.Equal(new GuiRectangle(5, 102, 10, 104), output);
        output = new GuiRectangle(101, 102, 103, 104);
        Assert.False(GuiRectangles.Intersect(new GuiRectangle(5, 20, 15, 30), new GuiRectangle(0, 0, 10, 10), ref output));
        Assert.Equal(new GuiRectangle(5, 102, 10, 104), output);
    }

    [Fact]
    public void TouchingRectanglesIntersectInAPoint()
    {
        var output = default(GuiRectangle);
        Assert.True(GuiRectangles.Intersect(new GuiRectangle(0, 0, 10, 10), new GuiRectangle(10, 10, 20, 20), ref output));
        Assert.Equal(new GuiRectangle(10, 10, 10, 10), output);
    }
}
