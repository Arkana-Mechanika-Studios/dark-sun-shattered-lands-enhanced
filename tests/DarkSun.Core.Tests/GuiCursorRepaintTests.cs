using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The cursor repaint for page-flipped mode (src/DarkSun.Core/Frontend/GuiCursor.Repaint.cs): sub_3A070 from its assembly.</summary>
public sealed class GuiCursorRepaintTests
{
    // the cursor "arrow" is 8 x 10; it was drawn at (50, 60) on a display that flips between the pages 2 (shown) and 3 (work)
    private static (GuiCursor<string> Cursor, CursorRig Rig) Drawn(short x = 50, short y = 60)
    {
        var rig = new CursorRig();
        var (cursor, _) = rig.Cursor();
        cursor.X = x;
        cursor.Y = y;
        cursor.ShownPage = 2;
        cursor.WorkPage = 3;
        cursor.PageFlipping = 1;
        cursor.Draw();
        rig.Calls.Clear();
        return (cursor, rig);
    }

    [Fact]
    public void AnOverlapCopiesTheUnionOfBothRectanglesFromTheWorkPageToTheShownPage()
    {
        var (cursor, rig) = Drawn();
        cursor.X = 54;
        cursor.Y = 57;
        cursor.RepaintPageFlipped();
        // left 50, top 57, right max(54, 50) + 8 = 62, bottom max(57, 60) + 10 = 70; the sub-surfaces are 4 (work page) and 5 (shown page); the cursor is drawn on the
        // work page (the surfaces of the earlier cursor, 2 and 3, are freed first; it saves the pixels under itself in 6 and 7), the union copied work > shown, and the
        // cursor erased from the work page again (the saved pixels go back); then both sub-surfaces are freed
        Assert.Equal(
            [
                "sub 3 50,57,62,70", "sub 2 50,57,62,70",
                "delete 2", "delete 3", "sub 3 54,57,62,67", "make 0,0,8,10", "copy 6>7", "bitmap 3 54,57 0 arrow#0",
                "copy 4>5",
                "copy 7>6",
                "delete 4", "delete 5",
            ],
            rig.Calls);
        Assert.Equal(1, cursor.Page);                                      // the drawing page is put back
    }

    [Fact]
    public void AMoveBeyondTheBitmapSizeEraseAndDrawsAgain()
    {
        var (cursor, rig) = Drawn();
        cursor.X = 59;                                                      // 9 > the width 8
        cursor.RepaintPageFlipped();
        // the erase of a cursor drawn on the other page copies the old rectangle from the work page to the shown page; the draw is on the drawing page at the new place
        Assert.Equal(
            [
                "sub 3 50,60,58,70", "sub 2 50,60,58,70", "copy 4>5", "delete 4", "delete 5",
                "delete 2", "delete 3", "sub 1 59,60,67,70", "make 0,0,8,10", "copy 6>7", "bitmap 1 59,60 0 arrow#0",
            ],
            rig.Calls);
        Assert.Equal(59, cursor.DrawnX);
    }

    [Fact]
    public void AMoveOfExactlyTheBitmapSizeStillOverlaps()
    {
        var (cursor, rig) = Drawn();
        cursor.X = 58;                                                      // 8 is not above the width 8
        cursor.Y = 70;                                                      // 10 is not above the height 10
        cursor.RepaintPageFlipped();
        Assert.Equal("sub 3 50,60,66,80", rig.Calls[0]);
    }

    [Fact]
    public void TheUnionIsCutToTheScreen()
    {
        var (cursor, rig) = Drawn(316, 196);
        cursor.X = 318;
        cursor.Y = 198;
        cursor.RepaintPageFlipped();
        // the right 318 + 8 and the bottom 198 + 10 are cut to 319 and 199
        Assert.Equal("sub 3 316,196,319,199", rig.Calls[0]);
    }

    [Fact]
    public void AnEmptyUnionCopiesNothing()
    {
        var (cursor, rig) = Drawn(400, 60);                                 // past the right edge: left 400 > right 319
        cursor.X = 402;
        cursor.RepaintPageFlipped();
        Assert.Empty(rig.Calls);
        var (low, lowRig) = Drawn(50, 300);
        low.Y = 302;
        low.RepaintPageFlipped();
        Assert.Empty(lowRig.Calls);
    }

    [Fact]
    public void ASubSurfaceThatCannotBeMadeSkipsTheCopyButTheOtherIsStillFreed()
    {
        var (cursor, rig) = Drawn();
        cursor.X = 51;
        rig.Full = true;
        cursor.RepaintPageFlipped();
        Assert.Equal(["sub 3 50,60,59,70", "sub 2 50,60,59,70"], rig.Calls);
    }

    [Fact]
    public void AFrameTheBitmapDoesNotHaveMeasuresMinusOneAndRepaintsInFull()
    {
        var (cursor, rig) = Drawn();
        cursor.Bitmap = "unknown";
        cursor.X = 51;
        cursor.RepaintPageFlipped();
        Assert.DoesNotContain(rig.Calls, c => c.StartsWith("sub", StringComparison.Ordinal));
    }

    [Fact]
    public void WithoutABitmapNothingHappens()
    {
        var (cursor, rig) = Drawn();
        cursor.Bitmap = null;
        cursor.X = 53;
        cursor.RepaintPageFlipped();
        Assert.Empty(rig.Calls);
    }

    [Fact]
    public void ALockedCursorIsNotDrawnOnTheWorkPageButTheUnionIsStillCopied()
    {
        var (cursor, rig) = Drawn();
        cursor.X = 52;
        cursor.DrawLocked = 1;
        cursor.EraseLocked = 1;
        cursor.RepaintPageFlipped();
        Assert.Equal(["sub 3 50,60,60,70", "sub 2 50,60,60,70", "copy 4>5", "delete 4", "delete 5"], rig.Calls);
    }
}
