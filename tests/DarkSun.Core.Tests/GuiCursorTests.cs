using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The software cursor (src/DarkSun.Core/Frontend/GuiCursor.cs): sub_3964D, sub_3988F and their wrappers from their assembly.</summary>
public sealed class GuiCursorTests
{
    private const string Colour = "4080";                                  // 0x0F0F xor 0x00FF = 0x0FF0

    [Fact]
    public void TheBitmapCursorSavesTheScreenUnderItAndDrawsItsFrame()
    {
        var rig = new CursorRig();
        var (cursor, _) = rig.Cursor();
        cursor.X = 10;
        cursor.Y = 20;
        cursor.Frame = 2;
        cursor.MouseX = 11;
        cursor.MouseY = 21;
        cursor.RedrawPending = 5;

        cursor.Draw();

        Assert.Equal(["sub 1 10,20,18,30", "make 0,0,8,10", "copy 2>3", "bitmap 1 10,20 0 arrow#2"], rig.Calls);
        Assert.Equal(2, cursor.ScreenArea);
        Assert.Equal(3, cursor.SavedPixels);
        Assert.Equal((0, 10, 20, 11, 21), (cursor.DrawnKind, cursor.DrawnX, cursor.DrawnY, cursor.DrawnMouseX, cursor.DrawnMouseY));
        Assert.Equal(5, cursor.RedrawPending);
    }

    [Fact]
    public void ALockedCursorIsNotDrawn()
    {
        var rig = new CursorRig();
        var (cursor, _) = rig.Cursor();
        cursor.DrawLocked = 1;
        cursor.Draw();
        Assert.Empty(rig.Calls);
        Assert.Equal(-1, cursor.DrawnKind);
    }

    [Fact]
    public void TheEarlierSavedSurfacesAreFreedBeforeTheNextDraw()
    {
        var rig = new CursorRig();
        var (cursor, _) = rig.Cursor();
        cursor.Draw();
        rig.Calls.Clear();
        cursor.Draw();
        Assert.Equal(["delete 2", "delete 3", "sub 1 0,0,8,10", "make 0,0,8,10", "copy 4>5", "bitmap 1 0,0 0 arrow#0"], rig.Calls);
    }

    [Fact]
    public void OnTheHostsOnePageADrawOverADrawnCursorTakesTheFirstOffAndASecondEraseDoesNothing()
    {
        var rig = new CursorRig();
        var (cursor, _) = rig.Cursor();
        cursor.SinglePage = true;
        cursor.Draw();
        rig.Calls.Clear();
        cursor.Draw();
        // the saved pixels of the first draw go back before the second saves the page again (the original's own order, which the test above pins, is the one without them)
        Assert.Equal(["copy 3>2", "delete 2", "delete 3", "sub 1 0,0,8,10", "make 0,0,8,10", "copy 4>5", "bitmap 1 0,0 0 arrow#0"], rig.Calls);
        rig.Calls.Clear();
        cursor.Erase();
        Assert.Equal(["copy 5>4"], rig.Calls);
        rig.Calls.Clear();
        cursor.Erase();
        Assert.Empty(rig.Calls);
    }

    [Fact]
    public void TheScreenPagesAreNeverFreed()
    {
        var rig = new CursorRig { Full = true };
        var (cursor, _) = rig.Cursor();
        cursor.Draw();                                                    // both surfaces fail: -1 is kept, nothing is copied or drawn
        Assert.Equal(["sub 1 0,0,8,10", "make 0,0,8,10"], rig.Calls);
        Assert.Equal((-1, -1), (cursor.ScreenArea, cursor.SavedPixels));
        Assert.Equal(0, cursor.DrawnKind);                                // but the cursor still counts as drawn
        rig.Calls.Clear();
        cursor.Draw();
        Assert.DoesNotContain(rig.Calls, c => c.StartsWith("delete", StringComparison.Ordinal));
    }

    [Fact]
    public void ABitmapIsCutOffAtTheScreenEdges()
    {
        var rig = new CursorRig();
        var (cursor, _) = rig.Cursor();
        cursor.X = 315;
        cursor.Y = 195;
        cursor.Draw();
        // 315 + 8 - 319 = 4 off the width, 195 + 10 - 199 = 6 off the height; the surface over the screen ends at x + width (one beyond the last pixel)
        Assert.Equal(["sub 1 315,195,319,199", "make 0,0,4,4", "copy 2>3", "bitmap 1 315,195 0 arrow#0"], rig.Calls);
    }

    [Fact]
    public void ABitmapWithoutSizeOrAHiddenCursorDrawsNothingAndRecordsNothing()
    {
        var rig = new CursorRig();
        var (cursor, pointer) = rig.Cursor();
        cursor.Bitmap = "missing";
        cursor.Draw();
        Assert.Empty(rig.Calls);
        Assert.Equal(-1, cursor.DrawnKind);

        pointer.PressState = -1;
        cursor.Draw();
        Assert.Empty(rig.Calls);

        cursor.Bitmap = null;
        pointer.PressState = 0;
        cursor.Draw();
        Assert.Empty(rig.Calls);
        Assert.Equal(-1, cursor.DrawnKind);
    }

    [Fact]
    public void AnotherPressStateDrawsThatFrameOfTheDefaultBitmap()
    {
        var rig = new CursorRig();
        var (cursor, pointer) = rig.Cursor();
        pointer.PressState = 1;
        cursor.Draw();
        Assert.Equal("bitmap 1 0,0 0 default#1", rig.Calls[^1]);
        Assert.Equal(1, cursor.DrawnKind);
    }

    [Fact]
    public void TheControlKindCallsTheRememberedControlsHandlers()
    {
        var rig = new CursorRig();
        var (cursor, pointer) = rig.Cursor();
        pointer.PressState = GuiPointerState.HasHandlers;
        pointer.Remembered = new GuiControlRecord("APFM", 77, 0, 0, 1, 1);
        cursor.X = 30;
        cursor.Y = 40;
        cursor.Draw();
        Assert.Equal(["control-draw 77 1 30,40"], rig.Calls);
        Assert.Equal(2, cursor.DrawnKind);

        rig.Calls.Clear();
        cursor.Erase();
        Assert.Equal(["control-erase 77"], rig.Calls);
    }

    [Fact]
    public void AControlWithoutAnEraseHandlerLeavesTheDrawnKindAlone()
    {
        var rig = new CursorRig { HasEraseHandler = false };
        var (cursor, pointer) = rig.Cursor();
        pointer.PressState = GuiPointerState.HasHandlers;
        cursor.Draw();
        pointer.PressState = 0;
        cursor.Erase();
        Assert.Equal(2, cursor.DrawnKind);                                // the kind is only brought up to date when a handler was called
        rig.HasEraseHandler = true;
        cursor.Erase();
        Assert.Equal(0, cursor.DrawnKind);
    }

    [Fact]
    public void TheRubberBandLineIsExclusiveOredAndErasedByDrawingItAgainFromTheDrawnPositions()
    {
        var rig = new CursorRig();
        var (cursor, pointer) = rig.Cursor();
        pointer.PressState = GuiPointerState.Repeat;
        pointer.RepeatWord = 1;
        cursor.DragStartX = 5;
        cursor.DragStartY = 6;
        cursor.X = 50;
        cursor.Y = 60;
        cursor.Draw();
        Assert.Equal([$"line 1 5,6-50,60 {Colour}"], rig.Calls);

        rig.Calls.Clear();
        cursor.X = 70;                                                    // the cursor moved on; the erase uses where it was drawn
        cursor.Erase();
        Assert.Equal([$"line 1 5,6-50,60 {Colour}"], rig.Calls);
    }

    [Fact]
    public void TheRubberBandRectangleTakesTheSmallerCoordinatesFirst()
    {
        var rig = new CursorRig();
        var (cursor, pointer) = rig.Cursor();
        pointer.PressState = GuiPointerState.Repeat;
        pointer.RepeatWord = 2;
        cursor.DragStartX = 90;
        cursor.DragStartY = 10;
        cursor.X = 40;
        cursor.Y = 80;
        cursor.MouseX = 40;
        cursor.MouseY = 80;
        cursor.Draw();
        // left 40, top 10, right 90, bottom 80
        string[] frame = [$"line 1 40,10-90,10 {Colour}", $"line 1 90,11-90,80 {Colour}", $"line 1 89,80-40,80 {Colour}", $"line 1 40,79-40,11 {Colour}"];
        Assert.Equal(frame, rig.Calls);

        rig.Calls.Clear();
        cursor.Erase();                                                   // the same frame again: exclusive-or removes it
        Assert.Equal(frame, rig.Calls);
    }

    [Fact]
    public void TheRubberBandEraseComparesTheDragStartWithTheMouseButTakesTheOtherCornerFromTheCursor()
    {
        var rig = new CursorRig();
        var (cursor, pointer) = rig.Cursor();
        pointer.PressState = GuiPointerState.Repeat;
        pointer.RepeatWord = 2;
        cursor.DragStartX = 50;
        cursor.DragStartY = 50;
        cursor.X = 10;
        cursor.Y = 20;
        cursor.MouseX = 100;                                              // a mouse position that disagrees with the cursor: the compare says "start below mouse"
        cursor.MouseY = 100;
        cursor.Draw();
        rig.Calls.Clear();
        cursor.Erase();
        // start 50 < mouse 100, so the left is the start (50) and the right the drawn cursor (10): a reversed frame, drawn as given
        Assert.Equal($"line 1 50,50-10,50 {Colour}", rig.Calls[0]);
    }

    [Fact]
    public void ABandOfAnyOtherShapeDrawsNothingButIsRecorded()
    {
        var rig = new CursorRig();
        var (cursor, pointer) = rig.Cursor();
        pointer.PressState = GuiPointerState.Repeat;
        pointer.RepeatWord = 0;
        cursor.Draw();
        Assert.Empty(rig.Calls);
        Assert.Equal(3, cursor.DrawnKind);
    }

    [Fact]
    public void TheEraseCopiesTheSavedPixelsBack()
    {
        var rig = new CursorRig();
        var (cursor, _) = rig.Cursor();
        cursor.Draw();
        rig.Calls.Clear();
        cursor.RedrawPending = 9;
        cursor.Erase();
        Assert.Equal(["copy 3>2"], rig.Calls);
        Assert.Equal(9, cursor.RedrawPending);
    }

    [Fact]
    public void NothingIsErasedBeforeAnythingWasDrawnOrWhileErasingIsLocked()
    {
        var rig = new CursorRig();
        var (cursor, _) = rig.Cursor();
        cursor.Erase();
        Assert.Empty(rig.Calls);
        cursor.Draw();
        rig.Calls.Clear();
        cursor.EraseLocked = 1;
        cursor.Erase();
        Assert.Empty(rig.Calls);
    }

    [Fact]
    public void WithoutSavedSurfacesTheEraseDoesNothing()
    {
        var rig = new CursorRig { Full = true };
        var (cursor, _) = rig.Cursor();
        cursor.Draw();
        rig.Calls.Clear();
        cursor.Erase();
        Assert.Empty(rig.Calls);
    }

    [Fact]
    public void WhileFlippingTheEraseOnTheOtherPageCopiesTheRectangleBetweenThePages()
    {
        var rig = new CursorRig();
        var (cursor, _) = rig.Cursor();
        cursor.X = 100;
        cursor.Y = 50;
        cursor.Draw();
        rig.Calls.Clear();
        cursor.PageFlipping = 1;
        cursor.ShownPage = 0;
        cursor.WorkPage = 1;
        cursor.Page = 0;                                                  // the work page is not the drawing page
        cursor.Erase();
        // the rectangle comes from the bitmap and the drawn position, on the work page first and the shown page second; the work page's is copied onto the shown page's
        Assert.Equal(["sub 1 100,50,108,60", "sub 0 100,50,108,60", "copy 4>5", "delete 4", "delete 5"], rig.Calls);
    }

    [Fact]
    public void WhileFlippingOnTheWorkPageTheEraseIsTheOrdinaryOne()
    {
        var rig = new CursorRig();
        var (cursor, _) = rig.Cursor();
        cursor.Draw();
        rig.Calls.Clear();
        cursor.PageFlipping = 1;
        cursor.ShownPage = 0;
        cursor.WorkPage = 1;
        cursor.Page = 1;
        cursor.Erase();
        Assert.Equal(["copy 3>2"], rig.Calls);
    }

    [Fact]
    public void ThePageGatedCallsActOnlyWhenFlippingIsOffOrThePagesAgree()
    {
        var rig = new CursorRig();
        var (cursor, _) = rig.Cursor();
        cursor.PageFlipping = 1;
        cursor.ShownPage = 0;
        cursor.WorkPage = 1;
        cursor.DrawIfPagesAgree();
        Assert.Empty(rig.Calls);
        cursor.ShownPage = 1;
        cursor.DrawIfPagesAgree();
        Assert.Equal(4, rig.Calls.Count);

        rig.Calls.Clear();
        cursor.ShownPage = 0;
        cursor.EraseIfPagesAgree();
        Assert.Empty(rig.Calls);
        cursor.PageFlipping = 0;
        cursor.EraseIfPagesAgree();
        Assert.Equal(["copy 3>2"], rig.Calls);
    }

    [Fact]
    public void DrawingAndErasingOnAPageSetTheDrawingPageForTheCallOnly()
    {
        var rig = new CursorRig();
        var (cursor, _) = rig.Cursor();
        Assert.Equal(0, cursor.DrawOnPage(0));
        Assert.Contains("bitmap 0 0,0 0 arrow#0", rig.Calls);
        Assert.Equal(1, cursor.Page);
        Assert.Equal(0, cursor.EraseOnPage(0));
        Assert.Equal(1, cursor.Page);
        Assert.Equal("copy 3>2", rig.Calls[^1]);
    }

    [Fact]
    public void ANewBitmapReplacesTheCursorAndTheDefaultComesBackWithNull()
    {
        var rig = new CursorRig();
        var (cursor, _) = rig.Cursor();
        cursor.Draw();
        rig.Calls.Clear();
        Assert.Equal(0, cursor.SetBitmap("other", 3));
        Assert.Equal("copy 3>2", rig.Calls[0]);                          // the old cursor is erased first
        Assert.Equal("bitmap 1 0,0 0 other#3", rig.Calls[^1]);
        Assert.Equal(("other", (short)3, false), (cursor.Bitmap, cursor.Frame, cursor.OwnsBitmap));

        rig.Calls.Clear();
        cursor.SetBitmap(null, 9);
        Assert.Equal(("default", (short)0), (cursor.Bitmap, cursor.Frame));
        Assert.Equal("bitmap 1 0,0 0 default#0", rig.Calls[^1]);
    }
}
