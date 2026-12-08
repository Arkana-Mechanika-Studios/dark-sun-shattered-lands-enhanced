namespace DarkSun.Presentation;

/// <summary>
/// The drawing primitives of the graphics library that take a surface handle: one pixel, a filled rectangle and (in <c>SurfacePainter.Line.cs</c>) a line and a
/// rectangle outline. Each draws on the surface the handle names, clipped to that surface's own rectangle (a sub-surface only reaches its window), and writes
/// into the canvas of the surface's root.
/// </summary>
/// <param name="surfaces">the surface table, which gives each handle its corners and its root</param>
/// <param name="canvases">the pixels of the roots</param>
// the graphics library's pixel, filled rectangle, line and outline routines, each cited above its member; tests: SurfacePainterTests
// DIVERGENCE: the original writes planar bytes through the sequencer's map mask at (x >> 2) - (left >> 2) + row * pitch of the root's storage; here the pixel (x, y)
// is the canvas pixel (x - left of the root, y - top of the root), clipped to the canvas. The two agree for a root whose left corner is a multiple of four (the
// screen pages and every surface the game makes at a column of four pixels).
public sealed partial class SurfacePainter(GraphicsSurfaces surfaces, SurfaceCanvases canvases)
{
    // what a primitive reads out of the surface it selected: the canvas it writes into, that canvas's origin on the screen (the root's corner) and the
    // clipping rectangle (the surface's own corners)
    private readonly record struct Target(IndexedCanvas Canvas, int OriginX, int OriginY, int Left, int Top, int Right, int Bottom);

    /// <summary>Sets one pixel of a surface; a point outside the surface's rectangle is ignored.</summary>
    /// <param name="surface">the surface handle</param>
    /// <param name="x">the column on the screen</param>
    /// <param name="y">the row on the screen</param>
    /// <param name="colour">the palette index (the low byte of the word)</param>
    // orig: gfx_put_pixel sub_1C2F4 exe 0x116F4 asm: the selection of the surface (the active and backing cells), then x against the left and right corners and y against
    // the top and bottom ones, all signed compares, then one plane write of the colour's low byte; tests: SurfacePainterTests, differential:vga-v1-2-1
    public void PutPixel(short surface, short x, short y, ushort colour)
    {
        var target = Begin(surface);
        if (x < target.Left || x > target.Right || y < target.Top || y > target.Bottom)
        {
            return;
        }
        Plot(target, x, y, (byte)colour);
    }

    /// <summary>The colour of one pixel of a surface.</summary>
    /// <param name="surface">the surface handle</param>
    /// <param name="x">the column on the screen</param>
    /// <param name="y">the row on the screen</param>
    /// <returns>the palette index (0 to 255), or 0xFFFF when the point lies outside the surface's rectangle</returns>
    // orig: sub_1C418 exe 0x11818 asm (matching/assembly/mechanical/seg_0980/sub_1C418.c): the same selection of the surface as gfx_put_pixel, AX is 0xFFFF, then x against the
    // left and right corners and y against the top and bottom ones, all signed compares, and one plane read of the byte at the point (the read-plane register is put
    // back to plane 0 afterwards); tests: SurfacePainterTests, differential:vga-v1-2-1. Its callers are the dissolves of the cinematics (MovieTransition, Transition) and the overlay
    // sub_8A739 (the fade of a creature leaving the screen).
    // DIVERGENCE: the original reads the byte of the plane x & 3 selects; here the canvas pixel (see the class), and a pixel never drawn on a canvas reads 0
    public int GetPixel(short surface, short x, short y)
    {
        var target = Begin(surface);
        if (x < target.Left || x > target.Right || y < target.Top || y > target.Bottom)
        {
            return 0xFFFF;
        }
        var (column, row) = (x - target.OriginX, y - target.OriginY);
        if ((uint)column >= (uint)target.Canvas.Width || (uint)row >= (uint)target.Canvas.Height)
        {
            return 0;
        }
        return target.Canvas.Pixels[row * target.Canvas.Width + column];
    }

    /// <summary>
    /// Exclusive-ors a value into one pixel of a surface through the video card's planes, as the original does: the byte read back is the pixel at the start of
    /// the point's group of four (the plane the read-map register selects, plane 0), and the result of the exclusive-or is written to the point. For a point whose
    /// column is a multiple of four that is the point exclusive-ored; for the other three columns of a group it is the group's first pixel exclusive-ored, so
    /// doing it twice does not restore the pixel. A point outside the surface's rectangle is ignored.
    /// </summary>
    /// <param name="surface">the surface handle</param>
    /// <param name="x">the column on the screen</param>
    /// <param name="y">the row on the screen</param>
    /// <param name="value">the word whose low byte is exclusive-ored in</param>
    // orig: sub_21758 exe 0x16B58 asm (matching/assembly/mechanical/seg_0980/sub_21758.c): the same selection and the same four signed compares as gfx_put_pixel, the
    // plane mask of x & 3 (gfx_plane_masks) written to the sequencer, then `xor byte ptr es:[di], al` with the low byte of the value; the GUI's rubber-band frame
    // (GuiOutline, IGuiXorSurface.XorPixel) is its caller, through sub_392A9 and sub_39E62; tests: SurfacePainterTests, differential:vga-v1-1-2
    // BUG: the exclusive-or is a read-modify-write through the video memory with the read map left at plane 0 and only the map mask set to the point's plane, so
    // the byte read is the group's first pixel, not the point: a point in columns 1 to 3 of its group becomes that first pixel exclusive-ored with the value, and
    // drawing the rubber band a second time does not erase it there (the differential campaign vga-v1-1-2 observed this in every such case)
    // DIVERGENCE: a group start left of the root canvas (a root whose left corner is not a multiple of four) reads as 0 here
    public void XorPixel(short surface, short x, short y, ushort value)
    {
        var target = Begin(surface);
        if (x < target.Left || x > target.Right || y < target.Top || y > target.Bottom)
        {
            return;
        }
        XorPlanar(target, x, y, (byte)value);
    }

    // one exclusive-or write of the VGA as the driver leaves it (read map 0, write mode 0, function replace): the point's pixel becomes the pixel at the start of its
    // group of four, read through plane 0, exclusive-ored with the value
    private static void XorPlanar(Target target, int x, int y, byte value)
    {
        var (column, row) = (x - target.OriginX, y - target.OriginY);
        if ((uint)column >= (uint)target.Canvas.Width || (uint)row >= (uint)target.Canvas.Height)
        {
            return;
        }
        var first = (x & ~3) - target.OriginX;
        var at = row * target.Canvas.Width + column;
        var read = (uint)first < (uint)target.Canvas.Width ? target.Canvas.Pixels[row * target.Canvas.Width + first] : (byte)0;
        target.Canvas.Pixels[at] = (byte)(read ^ value);
        target.Canvas.Covered[at] = true;
    }

    /// <summary>
    /// Fills a rectangle of a surface with a colour, clipped to the surface's rectangle. The corners are inclusive and are not reordered: a rectangle whose right
    /// corner lies left of its left corner (after the clipping) draws nothing.
    /// </summary>
    /// <param name="surface">the surface handle</param>
    /// <param name="left">the left column</param>
    /// <param name="top">the top row</param>
    /// <param name="right">the right column</param>
    /// <param name="bottom">the bottom row</param>
    /// <param name="colour">the palette index (the low byte of the word)</param>
    // orig: gfx_fill_rect sub_1CC8C exe 0x1208C asm (matching/graphics/fill_core.c): nothing when the right corner is left of the surface or the left corner right of
    // it; the right corner is held to the surface's right, the left corner and the top row to its left and top; then row after row from the top while the row is
    // within the surface's bottom and the rectangle's bottom; tests: SurfacePainterTests, differential:vga-v1-2-1
    // C: every compare is signed; the colour is the word's low byte
    // DIVERGENCE: with the clipped right corner left of the left corner the original's pixel count runs below zero and writes a 64 KB run of video memory; here nothing is
    // drawn (vga-v1-2-1 lists those cases: rejected when the run changes memory outside the observed windows, different when it only paints the windows)
    public void FillRect(short surface, short left, short top, short right, short bottom, ushort colour)
    {
        var target = Begin(surface);
        if (right < target.Left)
        {
            return;
        }
        var fillRight = right < target.Right ? right : target.Right;
        if (left > target.Right)
        {
            return;
        }
        var fillLeft = left > target.Left ? left : target.Left;
        for (var y = top > target.Top ? top : target.Top; y <= target.Bottom && y <= bottom; y++)
        {
            Row(target, fillLeft, fillRight, y, (byte)colour);
        }
    }

    // the surface load every primitive starts with, the same as GraphicsSurfaces.Select: the active cells give the clipping rectangle, the backing cells the
    // storage the pixels are written to
    private Target Begin(short surface)
    {
        var handle = (ushort)surface;
        surfaces.Select(handle);
        var (active, backing) = (surfaces.Active, surfaces.Backing);
        return new Target(canvases.Canvas(handle), backing.Left, backing.Top, active.Left, active.Top, active.Right, active.Bottom);
    }

    private static void Plot(Target target, int x, int y, byte colour)
    {
        var (column, row) = (x - target.OriginX, y - target.OriginY);
        if ((uint)column >= (uint)target.Canvas.Width || (uint)row >= (uint)target.Canvas.Height)
        {
            return;
        }
        var at = row * target.Canvas.Width + column;
        target.Canvas.Pixels[at] = colour;
        target.Canvas.Covered[at] = true;
    }

    // the plane writes along one row, first the partial group, then whole groups, then the rest: the pixels left to right
    private static void Row(Target target, int from, int to, int y, byte colour)
    {
        for (var x = from; x <= to; x++)
        {
            Plot(target, x, y, colour);
        }
    }
}
