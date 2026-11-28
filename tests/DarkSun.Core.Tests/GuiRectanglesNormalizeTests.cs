using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The rectangle normaliser (sub_3BD36): swaps reversed columns and reversed rows and says whether it did.</summary>
public sealed class GuiRectanglesNormalizeTests
{
    [Fact]
    public void AnOrderedRectangleIsLeftAloneAndAnswersZero()
    {
        var rectangle = new GuiRectangle(1, 2, 30, 40);
        Assert.Equal(0, GuiRectangles.Normalize(ref rectangle));
        Assert.Equal(new GuiRectangle(1, 2, 30, 40), rectangle);
    }

    [Fact]
    public void ReversedColumnsAreSwappedAndTheRowsKept()
    {
        var rectangle = new GuiRectangle(30, 2, 1, 40);
        Assert.Equal(1, GuiRectangles.Normalize(ref rectangle));
        Assert.Equal(new GuiRectangle(1, 2, 30, 40), rectangle);
    }

    [Fact]
    public void ReversedRowsAreSwappedAndTheColumnsKept()
    {
        var rectangle = new GuiRectangle(1, 40, 30, 2);
        Assert.Equal(1, GuiRectangles.Normalize(ref rectangle));
        Assert.Equal(new GuiRectangle(1, 2, 30, 40), rectangle);
    }

    [Fact]
    public void ARectangleReversedBothWaysIsSwappedBothWaysAndAnswersOne()
    {
        var rectangle = new GuiRectangle(30, 40, 1, 2);
        Assert.Equal(1, GuiRectangles.Normalize(ref rectangle));
        Assert.Equal(new GuiRectangle(1, 2, 30, 40), rectangle);
    }

    [Fact]
    public void EqualCornersAreNotReversed()
    {
        var rectangle = new GuiRectangle(5, 6, 5, 6);
        Assert.Equal(0, GuiRectangles.Normalize(ref rectangle));
    }

    [Fact]
    public void TheComparesAreSignedWords()
    {
        // 0xFFFF is -1 as a word: the right column -1 is left of the left column 0
        var rectangle = new GuiRectangle(0, 0, 0xFFFF, 10);
        Assert.Equal(1, GuiRectangles.Normalize(ref rectangle));
        Assert.Equal(new GuiRectangle(0xFFFF, 0, 0, 10), rectangle);
    }
}
