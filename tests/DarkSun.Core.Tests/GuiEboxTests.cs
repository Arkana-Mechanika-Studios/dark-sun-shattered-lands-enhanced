using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The text box's line table (src/DarkSun.Core/Frontend/GuiEbox.cs): sub_3C48D and sub_3D7B9 from their assembly and C.</summary>
public sealed class GuiEboxTests
{
    private static GuiEbox Box(params short[] heights)
    {
        WordList.Create(out var starts, 64);
        GuiLists.CreatePairList(out var pairs, 64);
        for (var i = 0; i < heights.Length; i++)
        {
            pairs!.Set((ushort)i, heights[i]);
        }
        return new GuiEbox(starts!, pairs!);
    }

    [Fact]
    public void TheHeightsOfARangeAreAddedUp()
    {
        var box = Box(9, 9, 7, 9, 9);
        Assert.Equal(0, box.SumLineHeights(1, 3, out var total));
        Assert.Equal(25, total);
        box.SumLineHeights(0, 0, out total);
        Assert.Equal(9, total);
    }

    [Fact]
    public void TheRangeIsClampedToTheRecordedLines()
    {
        var box = Box(9, 9, 7);
        box.SumLineHeights(-5, 40, out var total);       // a negative first counts as 0, a last beyond the lines as the last line
        Assert.Equal(25, total);
        box.SumLineHeights(0, -1, out total);            // last is unsigned: -1 is far beyond
        Assert.Equal(25, total);
        box.SumLineHeights(2, 1, out total);             // first above last adds nothing
        Assert.Equal(0, total);
        box.SumLineHeights(7, 9, out total);             // first beyond the lines: clamped last is below it
        Assert.Equal(0, total);
    }

    [Fact]
    public void WithNoRecordedLinesTheSumIsZero()
    {
        var box = Box();
        Assert.Equal(0, box.SumLineHeights(0, 5, out var total));
        Assert.Equal(0, total);
    }

    [Fact]
    public void TheVisibleRangeStartsAtTheSelectedLineAndGrowsWhileTheHeightsFit()
    {
        var box = Box(9, 9, 9, 9, 9, 9);
        box.TextBottom = 30;
        box.SelectedLine = 1;
        box.VisibleRange(out var first, out var last);
        Assert.Equal(1, first);
        Assert.Equal(3, last);                           // 9 + 9 + 9 = 27 fits 30, the next line (36) does not
    }

    [Fact]
    public void ThePaddingCountsAgainstTheHeight()
    {
        var box = Box(9, 9, 9, 9);
        box.TextBottom = 27;
        box.TextTop = 1;
        box.VisibleRange(out _, out var last);
        Assert.Equal(1, last);                           // 18 + 1 fits; 27 + 1 = 28 does not
        box.TextBottom = 28;
        box.VisibleRange(out _, out last);
        Assert.Equal(2, last);                           // the comparison is "height < total": 28 < 28 is false, so the line joins
    }

    [Fact]
    public void WhenNotEvenTheNextLineFitsTheRangeIsTheSelectedLine()
    {
        var box = Box(9, 20, 9);
        box.TextBottom = 12;
        box.VisibleRange(out var first, out var last);
        Assert.Equal(0, first);
        Assert.Equal(0, last);
    }

    [Fact]
    public void ASelectionBeyondTheListIsReadAsHeightZero()
    {
        var box = Box(9);
        box.TextBottom = 5;
        box.SelectedLine = 200;
        box.VisibleRange(out var first, out var last);
        Assert.Equal(200, first);
        Assert.Equal(200, last);
    }
}
