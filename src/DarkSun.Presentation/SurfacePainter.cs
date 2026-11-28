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
    // the top and bottom ones, all signed compares, then one plane write of the colour's low byte
    // UNVERIFIED: no original case; ported from the symbolic assembly.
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
    // back to plane 0 afterwards)
    // UNVERIFIED: no original case; ported from the symbolic assembly. Its callers are the dissolves of the cinematics (MovieTransition, Transition) and the overlay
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

    /// <summary>Exclusive-ors a value into one pixel of a surface, so that doing it twice restores the pixel; a point outside the surface's rectangle is ignored.</summary>
    /// <param name="surface">the surface handle</param>
    /// <param name="x">the column on the screen</param>
    /// <param name="y">the row on the screen</param>
    /// <param name="value">the word whose low byte is exclusive-ored in</param>
    // orig: sub_21758 exe 0x16B58 asm (matching/assembly/mechanical/seg_0980/sub_21758.c): the same selection and the same four signed compares as gfx_put_pixel, the
    // plane mask of x & 3 (gfx_plane_masks) written to the sequencer, then `xor byte ptr es:[di], al` with the low byte of the value; the GUI's rubber-band frame
    // (GuiOutline, IGuiXorSurface.XorPixel) is its caller, through sub_392A9 and sub_39E62
    // UNVERIFIED: no original case; ported from the symbolic assembly.
    // C: RepeatWord is set only by Host.Headless/DifferentialGui. The exclusive-or is a read-modify-write through the video memory: the byte read comes from the plane the read-map register holds (plane 0 after
    // GetPixel and the other primitives put it back) and the result is written to the plane x & 3 selects. For a pixel in plane 0 that is the pixel exclusive-ored; for
    // the other planes the original's result depends on the register, which no case here observes. The rewrite exclusive-ors the pixel itself, the effect the frame's
    // callers rely on (drawing the frame twice erases it).
    public void XorPixel(short surface, short x, short y, ushort value)
    {
        var target = Begin(surface);
        if (x < target.Left || x > target.Right || y < target.Top || y > target.Bottom)
        {
            return;
        }
        var (column, row) = (x - target.OriginX, y - target.OriginY);
        if ((uint)column >= (uint)target.Canvas.Width || (uint)row >= (uint)target.Canvas.Height)
        {
            return;
        }
        var at = row * target.Canvas.Width + column;
        target.Canvas.Pixels[at] ^= (byte)value;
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
    // within the surface's bottom and the rectangle's bottom
    // UNVERIFIED: no original case; ported from the symbolic assembly.
    // C: every compare is signed; the colour is the word's low byte
    // DIVERGENCE: with the clipped right corner left of the left corner the original's pixel count runs below zero and writes a 64 KB run of video memory; here nothing is
    // drawn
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
