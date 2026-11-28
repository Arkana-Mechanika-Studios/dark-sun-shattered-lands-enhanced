using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>
/// The display exchange's dirty rectangle (sub_3F440, symbolic assembly read against the disassembly): the rectangle is cut to the screen, grown to hold the
/// software cursor when they touch, and copied from the work page to the shown page. No original case captured it; the expectations are worked out from the code.
/// </summary>
public sealed class DisplayDirtyRegionTests
{
    // the cursor "arrow" is 8 x 10 and sits at (10, 20): its box is (10, 20) to (17, 29); the shown page is 0 and the work page 1
    private static (DisplayDirtyRegion<string> Region, GuiCursor<string> Cursor, CursorRig Rig) Create(bool withBitmap = true)
    {
        var rig = new CursorRig();
        var (cursor, _) = rig.Cursor();
        cursor.X = 10;
        cursor.Y = 20;
        cursor.ShownPage = 0;
        cursor.WorkPage = 1;
        if (!withBitmap)
        {
            cursor.Bitmap = null;
        }
        return (new DisplayDirtyRegion<string>(cursor, rig) { Bracket = 1 }, cursor, rig);
    }

    [Fact]
    public void WithoutTheBracketTheRectangleOnlyAsksForARedraw()
    {
        var (region, cursor, rig) = Create();
        region.Bracket = 0;

        region.Present(100, 100, 120, 110);

        Assert.Equal(1, cursor.RedrawPending);
        Assert.Empty(rig.Calls);
    }

    [Fact]
    public void WhileTheShownAndTheWorkPageAreTheSameTheRectangleOnlyAsksForARedraw()
    {
        var (region, cursor, rig) = Create();
        cursor.WorkPage = 0;

        region.Present(100, 100, 120, 110);

        Assert.Equal(1, cursor.RedrawPending);
        Assert.Empty(rig.Calls);
    }

    [Fact]
    public void ARectangleAwayFromTheCursorIsCopiedFromTheWorkPageToTheShownPage()
    {
        var (region, cursor, rig) = Create();

        region.Present(100, 100, 120, 110);

        // the shown page's surface is made first (handle 2), the work page's second (3); the pixels go work -> shown, then both are given back in that order
        Assert.Equal(["sub 0 100,100,120,110", "sub 1 100,100,120,110", "copy 3>2", "delete 2", "delete 3"], rig.Calls);
        Assert.Equal(0, cursor.RedrawPending);
    }

    [Fact]
    public void TheRectangleIsCutToTheScreen()
    {
        var (region, _, rig) = Create(withBitmap: false);

        region.Present(-5, -6, 400, 300);

        Assert.Equal(["sub 0 0,0,319,199", "sub 1 0,0,319,199", "copy 3>2", "delete 2", "delete 3"], rig.Calls);
    }

    [Fact]
    public void TheScreenEdgesAreTheCursorsCells()
    {
        var (region, cursor, rig) = Create(withBitmap: false);
        cursor.ScreenRight = 99;
        cursor.ScreenBottom = 49;

        region.Present(10, 10, 200, 200);

        Assert.Equal("sub 0 10,10,99,49", rig.Calls[0]);
    }

    [Fact]
    public void ARectangleInTheCursorsBoxGrowsToItAndTheCursorIsDrawnForTheCopyThenTakenOff()
    {
        var (region, cursor, rig) = Create();

        region.Present(12, 22, 14, 24);

        Assert.Equal(
        [
            "sub 1 10,20,18,30", "make 0,0,8,10", "copy 2>3", "bitmap 1 10,20 0 arrow#0",     // the cursor is drawn on the work page (its pixels saved first)
            "sub 0 10,20,17,29", "sub 1 10,20,17,29", "copy 5>4", "delete 4", "delete 5",       // the copy of the cursor's box
            "copy 3>2",                                                                         // the cursor is erased from the work page
        ], rig.Calls);
        Assert.Equal(1, cursor.Page);                                                           // the drawing page is put back
    }

    [Theory]
    [InlineData(17, 29, 20, 35, true)]      // the rectangle's corner is the cursor's far corner: they touch
    [InlineData(18, 20, 25, 29, false)]     // one column to the right of the cursor's box
    [InlineData(10, 30, 17, 35, false)]     // one row below it
    [InlineData(0, 0, 10, 20, true)]        // the cursor's corner is the rectangle's far corner
    [InlineData(0, 0, 9, 40, false)]        // one column to the left
    public void TheRectangleAndTheCursorTouchWhenTheirSpansOverlapOnBothAxes(int left, int top, int right, int bottom, bool touches)
    {
        var (region, _, rig) = Create();

        region.Present(left, top, right, bottom);

        Assert.Equal(touches, rig.Calls.Any(call => call.StartsWith("bitmap", StringComparison.Ordinal)));
    }

    [Fact]
    public void ACursorWithoutABitmapIsNeverDrawn()
    {
        var (region, _, rig) = Create(withBitmap: false);

        region.Present(12, 22, 14, 24);

        Assert.DoesNotContain(rig.Calls, call => call.StartsWith("bitmap", StringComparison.Ordinal));
        Assert.Equal(["sub 0 12,22,14,24", "sub 1 12,22,14,24", "copy 3>2", "delete 2", "delete 3"], rig.Calls);
    }

    [Fact]
    public void ARectangleCutToNothingReturnsWithoutCopyingEvenWhenItDrewTheCursor()
    {
        var (region, cursor, rig) = Create();
        cursor.X = 150;
        cursor.ScreenRight = 100;           // the cursor's box lies past the screen's right edge

        region.Present(150, 20, 160, 25);

        // the cursor was drawn on the work page, the cut leaves the left edge (150) past the right edge (100): nothing is copied and the cursor is not taken off
        Assert.Contains(rig.Calls, call => call.StartsWith("bitmap", StringComparison.Ordinal));
        Assert.Single(rig.Calls, call => call.StartsWith("copy", StringComparison.Ordinal));      // only the cursor's own saved pixels
        Assert.DoesNotContain(rig.Calls, call => call.StartsWith("delete", StringComparison.Ordinal));
        Assert.Equal(0, cursor.RedrawPending);
    }

    [Fact]
    public void ARectangleWholeBelowTheScreenReturnsWithoutCopying()
    {
        var (region, _, rig) = Create(withBitmap: false);

        region.Present(0, 250, 10, 260);

        Assert.Empty(rig.Calls);
    }

    [Fact]
    public void ASurfaceThatCannotBeMadeEndsTheCopyWithNothingGivenBack()
    {
        var (region, _, rig) = Create(withBitmap: false);
        rig.Full = true;

        region.Present(100, 100, 120, 110);

        Assert.Equal(["sub 0 100,100,120,110"], rig.Calls);
    }

    [Fact]
    public void TheCoordinatesAreWords()
    {
        var (region, _, rig) = Create(withBitmap: false);

        region.Present(0x10000 + 100, 0x10000 + 100, 0x20000 + 120, 0x10000 + 110);

        Assert.Equal("sub 0 100,100,120,110", rig.Calls[0]);
    }
}
