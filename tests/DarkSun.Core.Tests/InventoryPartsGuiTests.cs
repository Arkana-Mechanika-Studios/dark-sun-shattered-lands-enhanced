using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>
/// The small interface routines of the inventory work over synthetic data: the inclusive point-in-rectangle test (sub_79212), the table of pictures
/// (sub_7BC93, sub_7BD24, sub_7BDAA, sub_7BE28, sub_7BE47) and the cell rectangles of the inventory window (sub_7869C). Expectations are worked out from the
/// matched C of those routines; no original case captured them.
/// </summary>
public sealed class InventoryPartsGuiTests
{
    [Fact]
    public void ThePointInRectangleTestIncludesBothCorners()
    {
        Assert.True(GuiGeometry.InRectangle(10, 20, 30, 40, 10, 20));
        Assert.True(GuiGeometry.InRectangle(10, 20, 30, 40, 30, 40));
        Assert.True(GuiGeometry.InRectangle(10, 20, 30, 40, 20, 30));
        Assert.False(GuiGeometry.InRectangle(10, 20, 30, 40, 9, 30));
        Assert.False(GuiGeometry.InRectangle(10, 20, 30, 40, 31, 30));
        Assert.False(GuiGeometry.InRectangle(10, 20, 30, 40, 20, 19));
        Assert.False(GuiGeometry.InRectangle(10, 20, 30, 40, 20, 41));
    }

    [Fact]
    public void ThePointInRectangleTestComparesSixteenBitSignedWords()
    {
        Assert.True(GuiGeometry.InRectangle(-5, -5, 5, 5, 0, 0));
        Assert.True(GuiGeometry.InRectangle(10, 20, 30, 40, 0x10000 + 15, 0x10000 + 25));      // the words wrap
        Assert.False(GuiGeometry.InRectangle(30, 20, 10, 40, 20, 30));                          // a reversed rectangle holds nothing
    }

    private sealed class Picture(int index, List<string> log) : IPieceBitmap
    {
        public int Width(int frame) => 11 + frame;

        public int Height(int frame) => 7 + frame;

        public void Draw(int x, int y, int frame) => log.Add($"draw {index} {x} {y} {frame}");
    }

    private sealed class Source(List<string> log, params int[] missing) : IPieceBitmapSource
    {
        public IPieceBitmap? Read(int index)
        {
            log.Add($"read {index}");
            return missing.Contains(index) ? null : new Picture(index, log);
        }
    }

    [Fact]
    public void ThePictureTableHoldsFortySixPicturesAndRefusesAnyOtherIndex()
    {
        var log = new List<string>();
        var pieces = new PieceBitmaps(new Source(log));
        Assert.NotNull(pieces.Load(0));
        Assert.NotNull(pieces.Load(45));
        Assert.Null(pieces.Load(46));
        Assert.Null(pieces.Load(-1));                           // an unsigned word: far above the table
        Assert.Equal(["read 0", "read 45"], log);
    }

    [Fact]
    public void ADrawPutsTheTopLeftCornerAtThePointAndAFailedReadDrawsNothing()
    {
        var log = new List<string>();
        var pieces = new PieceBitmaps(new Source(log, 3));
        pieces.Draw(9, 100, 50, 2);
        pieces.Draw(3, 1, 1, 0);
        pieces.Draw(60, 1, 1, 0);
        Assert.Equal(["read 9", "draw 9 100 50 2", "read 3"], log);
    }

    [Fact]
    public void ACentredDrawHalvesTheFramesSizeTowardsZero()
    {
        var log = new List<string>();
        new PieceBitmaps(new Source(log)).DrawCentred(4, 100, 50, 1);       // the frame is 12 by 8
        new PieceBitmaps(new Source(log)).DrawCentred(5, 100, 50, 0);       // 11 by 7: 5 and 3 are taken off
        Assert.Equal(["read 4", "draw 4 94 46 1", "read 5", "draw 5 95 47 0"], log);
    }

    [Fact]
    public void TheWindowCallbacksDrawTheBackgroundAndTheFrameAtTheOriginAndAnswerZero()
    {
        var log = new List<string>();
        var pieces = new PieceBitmaps(new Source(log));
        Assert.Equal(0, pieces.DrawWindowBackground(20, 30));
        Assert.Equal(0, pieces.DrawWindowFrame(21, 31));
        Assert.Equal(["read 0", "draw 0 20 30 0", "read 12", "draw 12 21 31 0"], log);
    }

    [Fact]
    public void ACellRectangleIsTheRectangleOfItsControlAndNothingIsWrittenBelowCellFour()
    {
        var window = new GuiControls([new GuiControlRecord("APFM", 0x2BD1, 10, 20, 18, 18), new GuiControlRecord("BUTN", 0x2BD2, 1, 1, 5, 5)]);
        Assert.True(CellRectangles.TryGet(window, 5, out var rectangle));
        Assert.Equal(new GuiRectangle(10, 20, 27, 37), rectangle);
        Assert.False(CellRectangles.TryGet(window, 3, out var untouched));
        Assert.Equal(default, untouched);
        Assert.False(CellRectangles.TryGet(window, -1, out _));                       // a signed compare
        Assert.True(CellRectangles.TryGet(window, 6, out var none));                  // no AFPM control 0x2BD2: the zeros
        Assert.Equal(default, none);
    }
}
