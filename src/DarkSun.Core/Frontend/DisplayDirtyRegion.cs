namespace DarkSun.Core.Frontend;

/// <summary>
/// The display exchange's dirty rectangle: what was drawn on the work page is carried over to the shown page, with the software cursor taken off the work page
/// while it lies in the rectangle and put back after. Every clipped drawing primitive reports the rectangle it changed here.
/// </summary>
/// <typeparam name="TBitmap">the host's bitmap type (the cursor's)</typeparam>
/// <param name="cursor">the software cursor, whose position, bitmap, pages and redraw word the rectangle is tested against</param>
/// <param name="surfaces">the surface operations and the bitmap measures</param>
// orig: sub_3F440 exe 0x34840 (symbolic assembly, read against the disassembly: its three shared tails are the near code at 2E86:0CD5, 2E86:0D8E and 2E86:0D94);
// tests: DisplayDirtyRegionTests
public sealed class DisplayDirtyRegion<TBitmap>(GuiCursor<TBitmap> cursor, IGuiCursorSurfaces<TBitmap> surfaces)
    where TBitmap : class
{
    private const short NoSurface = -1;

    private readonly GuiCursor<TBitmap> _cursor = cursor ?? throw new ArgumentNullException(nameof(cursor));
    private readonly IGuiCursorSurfaces<TBitmap> _surfaces = surfaces ?? throw new ArgumentNullException(nameof(surfaces));

    /// <summary>Set around a drawing that is to be carried over to the shown page; while it is clear the rectangle is only a request for a redraw.</summary>
    // orig: word DS:3CD6, set and cleared around the drawing by the routines that call sub_3F440 (HudText.DrawDescription's bar, the power picker's span)
    // UNCERTAIN: the name; only the tests of sub_3F440 and the stores of its callers were read
    public short Bracket { get; set; }

    /// <summary>
    /// Reports a rectangle of the work page as drawn. Without the bracket, or while the shown page and the work page are the same, the redraw word is set and
    /// nothing else happens. Otherwise the rectangle grows to hold the cursor when they touch (the cursor is drawn on the work page for the copy), is cut to the
    /// screen (nothing negative, nothing past the screen's right and bottom), and the pixels of the work page inside it are copied onto the shown page.
    /// </summary>
    /// <param name="left">the rectangle's left edge (a word)</param>
    /// <param name="top">the top edge</param>
    /// <param name="right">the right edge, inclusive</param>
    /// <param name="bottom">the bottom edge, inclusive</param>
    // orig: sub_3F440 exe 0x34840 (asm): the words DS:3CD6 (bracket), DS:3CD0 / DS:3CD2 (shown and work page), DS:A177 / A179 / A17B (cursor bitmap and frame),
    // DS:A137 / A139 (cursor position), DS:A063 / A065 (the screen's right and bottom), DS:38D2 (redraw word); the calls sub_1C02D (CreateSubSurface), sub_1DBAE
    // (CopyPixels), sub_1C0C5 (DeleteSurface), sub_39AF0 (GuiCursor.DrawOnPage) and sub_39B1B (GuiCursor.EraseOnPage)
    // C: every compare is a signed word compare and every sum a 16-bit one; the cursor's box is (x, y) to (x + width - 1, y + height - 1) of the frame the cursor holds,
    // and a frame the bitmap does not have measures -1, which moves the box's far edge by one.
    // C: each axis is tested as the original branches: the cursor's left (or top) edge lies in the rectangle's span, or the rectangle's left (or top) edge lies
    // in the cursor's span; together that is "the two spans overlap", edges included.
    // C: the cursor is drawn on the work page before the rectangle is cut; when the cut leaves nothing (left above right, or top above bottom) the routine returns
    // at once, the cursor stays drawn on the work page and the redraw word is not set. That path is reachable (a rectangle wholly past the screen's right or bottom).
    // C: the first sub-surface (over the shown page) is made before the second (over the work page); when the first cannot be made the original tests the second's
    // handle word, which it never wrote, and frees what the stack held there; here a surface that was not made is -1 and nothing is freed.
    public void Present(int left, int top, int right, int bottom)
    {
        var (l, t, r, b) = ((short)left, (short)top, (short)right, (short)bottom);
        if (Bracket == 0 || _cursor.ShownPage == _cursor.WorkPage)
        {
            _cursor.RedrawPending = 1;
            return;
        }
        var cursorDrawn = false;
        if (_cursor.Bitmap is { } bitmap)
        {
            var (cursorLeft, cursorTop) = (_cursor.X, _cursor.Y);
            var frame = (ushort)_cursor.Frame;
            var cursorRight = (short)(cursorLeft + _surfaces.BitmapWidth(bitmap, frame) - 1);
            var cursorBottom = (short)(cursorTop + _surfaces.BitmapHeight(bitmap, frame) - 1);
            var across = (cursorLeft >= l && cursorLeft <= r) || (l >= cursorLeft && l <= cursorRight);
            var down = (cursorTop >= t && cursorTop <= b) || (t >= cursorTop && t <= cursorBottom);
            if (across && down)
            {
                l = Math.Min(l, cursorLeft);
                t = Math.Min(t, cursorTop);
                r = Math.Max(r, cursorRight);
                b = Math.Max(b, cursorBottom);
                _cursor.DrawOnPage(_cursor.WorkPage);
                cursorDrawn = true;
            }
        }
        l = Math.Max(l, (short)0);
        t = Math.Max(t, (short)0);
        r = Math.Min(_cursor.ScreenRight, r);
        b = Math.Min(_cursor.ScreenBottom, b);
        if (l > r || t > b)
        {
            return;
        }
        var shown = _surfaces.CreateSubSurface(_cursor.ShownPage, l, t, r, b);
        var work = NoSurface;
        if (shown != NoSurface)
        {
            work = _surfaces.CreateSubSurface(_cursor.WorkPage, l, t, r, b);
            if (work != NoSurface)
            {
                _surfaces.CopyPixels(work, shown);
            }
        }
        if (shown != NoSurface)
        {
            _surfaces.DeleteSurface(shown);
        }
        if (work != NoSurface)
        {
            _surfaces.DeleteSurface(work);
        }
        if (cursorDrawn)
        {
            _cursor.EraseOnPage(_cursor.WorkPage);
        }
    }
}
