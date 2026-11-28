namespace DarkSun.Core.Frontend;

/// <summary>
/// The raw bitmap drawing the window-relative drawing calls: a bitmap frame blitted at a point of a surface handle. The host implements it over its
/// canvas; the offset by the window's origin is <see cref="GuiWindowDrawing"/>'s.
/// </summary>
/// <typeparam name="TBitmap">the host's bitmap type (the original passes a far pointer to a bitmap resource)</typeparam>
// the routine it stands for (host drawing): gfx_draw_bitmap_checked sub_2D220 exe 0x22620 (replaced.csv: IndexedCanvas.Draw)
public interface IGuiBitmapPainter<in TBitmap>
{
    /// <summary>Draws one frame of a bitmap with its top left at a point of a surface.</summary>
    /// <param name="surface">the surface handle (the drawing page, DS:3CD2)</param>
    /// <param name="flags">the draw flags (mirroring and the like), passed through</param>
    /// <param name="frame">the frame index</param>
    void DrawBitmap(int surface, int x, int y, int flags, TBitmap bitmap, uint frame);
}

/// <summary>The raw rectangle fill the window-relative fill calls; the host implements it over its canvas.</summary>
// the routine it stands for (host drawing): gfx_fill_rect exe 0x1208C (matching/graphics/fill_core.c)
public interface IGuiFillPainter
{
    /// <summary>Fills the rectangle from (x1, y1) to (x2, y2) of a surface with a colour.</summary>
    void FillRect(int surface, int x1, int y1, int x2, int y2, int color);
}

/// <summary>Drawing at window-relative positions: the window's origin is added to the coordinates and the host draws on the current surface.</summary>
public static class GuiWindowDrawing
{
    /// <summary>Draws a bitmap frame at a point relative to a window.</summary>
    /// <param name="window">the window, or null (nothing is drawn)</param>
    /// <param name="surface">the current drawing surface (DS:3CD2)</param>
    /// <returns>0, or -1 when there is no window</returns>
    // orig: window_draw_bitmap sub_3B8BA exe 0x30CBA matched; tests: GuiWindowDrawingTests
    // C: x + the window's origin is a 16-bit sum, passed as an int; the original returns -1 for a null window before touching the surface.
    public static int DrawBitmap<TBitmap>(GuiOpenWindow? window, int surface, int x, int y, int flags, TBitmap bitmap, uint frame, IGuiBitmapPainter<TBitmap> painter)
    {
        ArgumentNullException.ThrowIfNull(painter);
        if (window is null)
        {
            return -1;
        }
        painter.DrawBitmap(surface, (short)(x + window.X), (short)(y + window.Y), flags, bitmap, frame);
        return 0;
    }

    /// <summary>Fills a rectangle given relative to a window; both corners are offset by the window's origin.</summary>
    /// <param name="window">the window, or null (nothing is drawn)</param>
    /// <param name="surface">the current drawing surface (DS:3CD2)</param>
    /// <returns>0, or -1 when there is no window</returns>
    // orig: window_fill_rect sub_3B85C exe 0x30C5C matched; tests: GuiWindowDrawingTests
    // C: each of the four sums is 16-bit (x1 + origin x, y1 + origin y, x2 + origin x, y2 + origin y); none has a side effect, so the order of evaluation
    // has no effect.
    public static int FillRect(GuiOpenWindow? window, int surface, int x1, int y1, int x2, int y2, int color, IGuiFillPainter painter)
    {
        ArgumentNullException.ThrowIfNull(painter);
        if (window is null)
        {
            return -1;
        }
        painter.FillRect(surface, (short)(x1 + window.X), (short)(y1 + window.Y), (short)(x2 + window.X), (short)(y2 + window.Y), color);
        return 0;
    }
}
