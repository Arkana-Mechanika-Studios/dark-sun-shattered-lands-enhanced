using DarkSun.Core.Frontend;

namespace DarkSun.Presentation;

/// <summary>
/// The clipped shape primitives of the drawing context: a line, a filled rectangle, a rectangle outline and one pixel. Each is shifted by the drawing origin, drawn once
/// for every clip rectangle it touches, with the draw surface cut to that rectangle, and the area it covers is reported to the display exchange as changed.
/// </summary>
/// <param name="context">the drawing context: origin, draw surface and clip list</param>
/// <param name="surfaces">the surface table</param>
/// <param name="painter">the surface primitives (line, fill, outline, pixel)</param>
/// <param name="display">the display exchange's dirty rectangle</param>
/// <typeparam name="TBitmap">the host's bitmap type (the cursor's, which the dirty rectangle tests)</typeparam>
// orig: sub_3E9B4 exe 0x33DB4 (Line), sub_3EAFD exe 0x33EFD (FillRect), sub_3EC46 exe 0x34046 (Outline), sub_3F28C exe 0x3468C (Plot); all matched C; the loop they share is
// ClipPass; tests: ClippedShapeDrawTests, differential:vga-v1-3-1 (the display exchange in its request-only path)
public sealed class ClippedShapeDraw<TBitmap>(DrawContext context, GraphicsSurfaces surfaces, SurfacePainter painter, DisplayDirtyRegion<TBitmap> display)
    where TBitmap : class
{
    private readonly DrawContext _context = context ?? throw new ArgumentNullException(nameof(context));
    private readonly GraphicsSurfaces _surfaces = surfaces ?? throw new ArgumentNullException(nameof(surfaces));
    private readonly SurfacePainter _painter = painter ?? throw new ArgumentNullException(nameof(painter));
    private readonly DisplayDirtyRegion<TBitmap> _display = display ?? throw new ArgumentNullException(nameof(display));

    /// <summary>Draws a line between two points.</summary>
    /// <param name="x0">the first point's x, before the origin is added</param>
    /// <param name="y0">the first point's y</param>
    /// <param name="x1">the second point's x</param>
    /// <param name="y1">the second point's y</param>
    /// <param name="color">the palette index</param>
    /// <returns>0 always</returns>
    // orig: sub_3E9B4 exe 0x33DB4 matched: the box of the two points is made (sub_3F723), shifted by the origin (sub_3F64C) and put in order (gfx_normalize_rect); it is the target of
    // the clip pass; for each rectangle hit gfx_draw_line (SurfacePainter.Line) draws the points as given plus the origin and sub_3F440 gets the same two points
    // C: every coordinate is a 16-bit word, the sums with the origin wrap; only the box that selects the clip rectangles is put in order, the line is drawn between the points
    // in the order they were given
    public int Line(int x0, int y0, int x1, int y1, int color) =>
        Shape(x0, y0, x1, y1, (surface, a, b, c, d) => _painter.Line(surface, a, b, c, d, (ushort)color));

    /// <summary>Fills a rectangle (corners included).</summary>
    /// <param name="x0">the first corner's x, before the origin is added</param>
    /// <param name="y0">the first corner's y</param>
    /// <param name="x1">the opposite corner's x</param>
    /// <param name="y1">the opposite corner's y</param>
    /// <param name="color">the palette index</param>
    /// <returns>0 always</returns>
    // orig: sub_3EAFD exe 0x33EFD matched: the same as the line with gfx_fill_rect (SurfacePainter.FillRect) as the drawing
    // C: the fill is given the corners in the order they were given; a backwards rectangle selects the clip rectangles by its ordered box but fills nothing
    // (SurfacePainter.FillRect does not reorder)
    // DIVERGENCE: when the backwards rectangle's corners, cut to a clip rectangle, leave the right corner left of the left one, the original's fill writes a 64 KB
    // run of video memory (see SurfacePainter.FillRect); here nothing is drawn
    public int FillRect(int x0, int y0, int x1, int y1, int color) =>
        Shape(x0, y0, x1, y1, (surface, a, b, c, d) => _painter.FillRect(surface, a, b, c, d, (ushort)color));

    /// <summary>Draws the four edges of a rectangle (corners included).</summary>
    /// <param name="x0">the first corner's x, before the origin is added</param>
    /// <param name="y0">the first corner's y</param>
    /// <param name="x1">the opposite corner's x</param>
    /// <param name="y1">the opposite corner's y</param>
    /// <param name="color">the palette index</param>
    /// <returns>0 always</returns>
    // orig: sub_3EC46 exe 0x34046 matched: the same as the line with sub_1CB7C (SurfacePainter.Outline) as the drawing
    public int Outline(int x0, int y0, int x1, int y1, int color) =>
        Shape(x0, y0, x1, y1, (surface, a, b, c, d) => _painter.Outline(surface, a, b, c, d, (ushort)color));

    /// <summary>Sets one pixel.</summary>
    /// <param name="x">the column, before the origin is added</param>
    /// <param name="y">the row</param>
    /// <param name="color">the palette index</param>
    /// <returns>0 always</returns>
    // orig: sub_3F28C exe 0x3468C matched: the point is shifted by the origin; it is tested against the clip list's bounds and each clip rectangle with sub_3BE19
    // (GuiRectangles.Contains) and for each one that holds it gfx_put_pixel (sub_1C2F4, SurfacePainter.PutPixel) draws it and sub_3F440 gets the one-pixel rectangle
    // C: both sums are 16-bit words and the tests are signed
    public int Plot(int x, int y, int color)
    {
        var (px, py) = ((short)(x + _context.OriginX), (short)(y + _context.OriginY));
        ClipPass.Run(_context, _surfaces, rectangle => GuiRectangles.Contains(rectangle, px, py), () =>
        {
            _painter.PutPixel(_context.DrawSurface, px, py, (ushort)color);
            _display.Present(px, py, px, py);
        });
        return 0;
    }

    // the body the three rectangle-box primitives share
    private int Shape(int x0, int y0, int x1, int y1, Action<short, short, short, short, short> draw)
    {
        var box = GuiRectangles.Offset(GuiRectangles.Set(x0, y0, x1, y1), _context.OriginX, _context.OriginY);
        GuiRectangles.Normalize(ref box);
        var (left, top, right, bottom) = ((short)(x0 + _context.OriginX), (short)(y0 + _context.OriginY), (short)(x1 + _context.OriginX), (short)(y1 + _context.OriginY));
        ClipPass.Run(_context, _surfaces, box, () =>
        {
            draw(_context.DrawSurface, left, top, right, bottom);
            _display.Present(left, top, right, bottom);
        });
        return 0;
    }
}
