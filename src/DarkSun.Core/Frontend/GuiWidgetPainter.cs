namespace DarkSun.Core.Frontend;

/// <summary>
/// The drawing the widget routines (frames, menus, buttons) do through the graphics layer: lines, filled and outlined rectangles, single points and bitmap
/// frames, each clipped by the clip list and shifted by the draw origin, and each marking its area dirty. The host implements it over its canvas.
/// </summary>
// the routines it stands for (platform drawing, not ported here): sub_3E9B4 exe 0x33DB4 (line), sub_3EAFD exe 0x33EFD (filled rectangle), sub_3EC46 exe 0x34046
// (rectangle outline), sub_3F28C exe 0x3468C (point), sub_3ED8F exe 0x3418F (bitmap frame), sub_1FF06 exe 0x15306 (a bitmap's frame count), sub_38473 exe 0x2D873
// (the height of a font)
public interface IGuiWidgetPainter
{
    /// <summary>Draws a line from (x0, y0) to (x1, y1) in a palette colour.</summary>
    void Line(int x0, int y0, int x1, int y1, int color);

    /// <summary>Fills the rectangle from (x0, y0) to (x1, y1), edges included.</summary>
    void FillRect(int x0, int y0, int x1, int y1, int color);

    /// <summary>Draws the outline of the rectangle from (x0, y0) to (x1, y1).</summary>
    void FrameRect(int x0, int y0, int x1, int y1, int color);

    /// <summary>Draws one point.</summary>
    void Point(int x, int y, int color);

    /// <summary>Draws one frame of a bitmap with its top left at a point; the original answers -1 for a null bitmap and 0 otherwise.</summary>
    /// <param name="mode">the draw mode (mirroring and the like), passed through</param>
    int DrawBitmap(int x, int y, int mode, object? bitmap, int frame);

    /// <summary>The number of frames of a bitmap (the word at +4 of the bitmap).</summary>
    int FrameCount(object bitmap);

    /// <summary>The height of the caption font (the font record at DS:A06D), which a frame leaves room for above its inset panel.</summary>
    int CaptionFontHeight { get; }
}
