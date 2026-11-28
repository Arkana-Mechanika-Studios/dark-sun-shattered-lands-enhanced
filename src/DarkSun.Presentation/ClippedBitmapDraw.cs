using DarkSun.Core.Frontend;

namespace DarkSun.Presentation;

/// <summary>
/// Draws a bitmap frame through the clip list: the frame is placed at a point shifted by the drawing origin, drawn once for each clip rectangle it touches, and
/// the area it covers is reported to the display exchange as changed.
/// </summary>
/// <typeparam name="TBitmap">the host's bitmap type</typeparam>
/// <param name="context">the drawing context: origin, draw surface and clip list</param>
/// <param name="surfaces">the surface table</param>
/// <param name="bitmaps">the host's bitmap measures and checked blit</param>
/// <param name="display">the display exchange's dirty rectangle</param>
// orig: sub_3ED8F exe 0x3418F (matched C, read against the disassembly); tests: ClippedBitmapDrawTests
// the callees: the measures gfx_bitmap_width / gfx_bitmap_height sub_20EC2 / sub_20F1C (IGuiCursorSurfaces), the blit gfx_draw_bitmap_checked sub_2D220
// (replaced.csv: IndexedCanvas.Draw), the dirty rectangle sub_3F440 (DisplayDirtyRegion)
public sealed class ClippedBitmapDraw<TBitmap>(DrawContext context, GraphicsSurfaces surfaces, IGuiCursorSurfaces<TBitmap> bitmaps, DisplayDirtyRegion<TBitmap> display)
    where TBitmap : class
{
    private readonly DrawContext _context = context ?? throw new ArgumentNullException(nameof(context));
    private readonly GraphicsSurfaces _surfaces = surfaces ?? throw new ArgumentNullException(nameof(surfaces));
    private readonly IGuiCursorSurfaces<TBitmap> _bitmaps = bitmaps ?? throw new ArgumentNullException(nameof(bitmaps));
    private readonly DisplayDirtyRegion<TBitmap> _display = display ?? throw new ArgumentNullException(nameof(display));

    /// <summary>Draws a frame of a bitmap with its top left corner at a point.</summary>
    /// <param name="x">the point's x, before the origin is added</param>
    /// <param name="y">the point's y, before the origin is added</param>
    /// <param name="flags">the draw flags (mirroring and the like), passed to the blit</param>
    /// <param name="bitmap">the bitmap, or null</param>
    /// <param name="frame">the frame (a word)</param>
    /// <returns>-1 for no bitmap, otherwise 0</returns>
    // orig: sub_3ED8F exe 0x3418F: a null bitmap answers -1; the rectangle (x, y) to (x + width, y + height) of the frame (one beyond its last pixel) is shifted by the origin
    // (sub_3F723, sub_3F64C), tested against the clip list's bounds and each clip rectangle (the pass of ClipPass), and for each one hit the draw surface is
    // clipped to the rectangle, gfx_draw_bitmap_checked(surface, x + origin x, y + origin y, flags, bitmap, frame) draws, and sub_3F440 gets the rectangle from
    // the shifted point to the point plus the frame's width and height
    // C: the test `(unsigned)width < 0` of the source never holds (the code is OR AX,AX; JAE), so a frame the bitmap does not have (width -1) is not refused:
    // the rectangle is made with the measures as they are and the blit gets the frame.
    // C: every coordinate is a 16-bit word: the shifted point, the rectangle's far corner (width and height added in 16 bits) and the corner handed to the
    // dirty rectangle.
    // DIVERGENCE: the measures are taken once; the original asks for them again for each clip rectangle (they cannot change between the calls).
    public int Draw(int x, int y, int flags, TBitmap? bitmap, int frame)
    {
        if (bitmap is null)
        {
            return -1;
        }
        var word = (ushort)frame;
        var width = (short)_bitmaps.BitmapWidth(bitmap, word);
        var height = (short)_bitmaps.BitmapHeight(bitmap, word);
        var target = GuiRectangles.Offset(GuiRectangles.Set(x, y, x + width, y + height), _context.OriginX, _context.OriginY);
        ClipPass.Run(_context, _surfaces, target, () =>
        {
            var left = (short)(x + _context.OriginX);
            var top = (short)(y + _context.OriginY);
            _bitmaps.DrawBitmap(_context.DrawSurface, left, top, flags, bitmap, word);
            _display.Present(left, top, (short)(width + x + _context.OriginX), (short)(top + height));
        });
        return 0;
    }
}
