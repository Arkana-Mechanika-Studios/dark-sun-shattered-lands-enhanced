namespace DarkSun.Core.Frontend;

public sealed partial class GuiCursor<TBitmap>
{
    /// <summary>
    /// Brings the shown page in line with the work page after the cursor moved while the display flips between two pages: when the old and the new cursor rectangles
    /// overlap (the cursor moved by no more than its own size), the cursor is drawn on the work page and the union of the two rectangles (cut to the screen) is copied
    /// from the work page to the shown page, the cursor being erased from the work page again; when they do not overlap, the cursor is simply erased and drawn again.
    /// </summary>
    // orig: sub_3A070 exe 0x2F470 asm; tests: GuiCursorRepaintTests
    // C: the distances between the new and the drawn position are 16-bit absolute values compared signed with the bitmap's width and height (a frame the bitmap does not have
    // measures -1, so the cursor is then always erased and drawn again); the corners are signed 16-bit minima and maxima, the far corners cut to the screen's right and bottom.
    // A union that is empty (the left past the right, or the top past the bottom) copies nothing. The two sub-surfaces are made on the work page first, then the shown page; the
    // copy runs only when both exist, and a handle above 1 is freed whether or not the copy ran.
    // C: the frame is the word at DS:A17B and the bitmap is the one in use (DS:6DFE64); without a bitmap nothing happens. The cursor is drawn and erased on the work page through
    // the page-setting wrappers (DrawOnPage, EraseOnPage), so a locked draw or erase does nothing there.
    // UNVERIFIED: no original case.
    public void RepaintPageFlipped()
    {
        if (Bitmap is not { } bitmap)
        {
            return;
        }
        var frame = (ushort)Frame;
        var width = (short)surfaces.BitmapWidth(bitmap, frame);
        var height = (short)surfaces.BitmapHeight(bitmap, frame);
        if (Absolute((short)(X - DrawnX)) > width || Absolute((short)(Y - DrawnY)) > height)
        {
            Erase();
            Draw();
            return;
        }
        var left = Math.Min(X, DrawnX);
        var top = Math.Min(Y, DrawnY);
        var right = (short)(Math.Max(X, DrawnX) + width);
        if (right > ScreenRight)
        {
            right = ScreenRight;
        }
        var bottom = (short)(Math.Max(Y, DrawnY) + height);
        if (bottom > ScreenBottom)
        {
            bottom = ScreenBottom;
        }
        if (left > right || top > bottom)
        {
            return;
        }
        var work = surfaces.CreateSubSurface(WorkPage, left, top, right, bottom);
        var shown = surfaces.CreateSubSurface(ShownPage, left, top, right, bottom);
        if (work != -1 && shown != -1)
        {
            DrawOnPage(WorkPage);
            surfaces.CopyPixels(work, shown);
            EraseOnPage(WorkPage);
        }
        if (work >= FirstReleasableHandle)
        {
            surfaces.DeleteSurface(work);
        }
        if (shown >= FirstReleasableHandle)
        {
            surfaces.DeleteSurface(shown);
        }
    }

    // the 16-bit absolute value (cwd; xor; sub), which leaves -32768 as it is
    private static short Absolute(short value) => (short)(value < 0 ? -value : value);
}
