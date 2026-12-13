using DarkSun.Content.Graphics;
using DarkSun.Core.Cinematics;

namespace DarkSun.Presentation;

/// <summary>The pixel copy between two surfaces of the resident surface table.</summary>
public interface ISurfaceCopy
{
    /// <summary>Copies the pixels of the source surface's rectangle onto the destination surface's rectangle; nothing happens for an invalid surface.</summary>
    void Copy(short source, short destination);
}

/// <summary>
/// The pixels behind the surface handles: one <see cref="IndexedCanvas"/> per root surface (the screen pages are attached, any other root gets a canvas of
/// its size), a sub-surface being a rectangle of its root's canvas. Copying between surfaces copies those rectangles.
/// </summary>
/// <param name="surfaces">the surface table, which gives each handle its root and its corners</param>
// orig: replaces the surface copy sub_2D163 exe 0x22563 (docs/source-map/replaced.csv: "IndexedCanvas ... array copy"); its guard is the surface check
// sub_2D19A exe 0x2259A matched, the copy itself sub_1DBAE exe 0x12FAE asm; tests: SurfaceCanvasesTests
public sealed class SurfaceCanvases(GraphicsSurfaces surfaces) : ISurfaceCopy
{
    private readonly Dictionary<ushort, IndexedCanvas> _roots = [];
    private readonly HashSet<ushort> _attached = [];

    /// <summary>Gives a root surface its canvas (the visible and the working page are 320 x 200).</summary>
    public void Attach(ushort root, IndexedCanvas canvas)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        _roots[root] = canvas;
        _attached.Add(root);
    }

    /// <summary>The canvas of a surface's root: the attached one, or one made at the root's size (made again when the slot was freed and taken by a root of another size).</summary>
    public IndexedCanvas Canvas(ushort handle)
    {
        var root = surfaces.Root(handle);
        if (_attached.Contains(root))
        {
            return _roots[root];
        }
        var (width, height) = Size(root);
        if (!_roots.TryGetValue(root, out var canvas) || canvas.Width != width || canvas.Height != height)
        {
            _roots[root] = canvas = new IndexedCanvas(width, height);
        }
        return canvas;
    }

    /// <summary>
    /// Copies the overlap of the two rectangles' sizes (the smaller width and the smaller height) from the source's top-left corner onto the
    /// destination's, bottom row first when the source lies above the destination so that rectangles of one canvas do not overwrite themselves.
    /// </summary>
    // orig: sub_2D163 exe 0x22563 matched (a negative handle or a surface outside the 320 x 200 page does nothing), then sub_1DBAE exe 0x12FAE asm
    // DIVERGENCE: the original copies planar bytes of four pixels, so a rectangle whose left corner is not a multiple of four also moves the pixels to its
    // left in the same group, and the width in groups is rounded up; here exactly the rectangle's pixels move. Only the cursor's save and restore and the present use it.
    public void Copy(short source, short destination)
    {
        if (source < 0 || destination < 0 || !BoundsValid(source) || !BoundsValid(destination))
        {
            return;
        }
        CopyPixels(source, destination);
    }

    /// <summary>
    /// The copy itself, without the guard of <see cref="Copy"/>: the smaller width and height of the two rectangles from their top-left corners, whatever lies on the page.
    /// </summary>
    // orig: sub_1DBAE exe 0x12FAE asm (surface, surface): the routine the text scroll calls directly, where sub_2D163 does not guard it
    // DIVERGENCE: the pixel rules of Copy apply; a negative handle does nothing here (the original has no such check and reads whatever the table holds)
    public void CopyPixels(short source, short destination)
    {
        if (source < 0 || destination < 0)
        {
            return;
        }
        var (from, to) = ((ushort)source, (ushort)destination);
        var (fromWidth, fromHeight) = Size(from);
        var (toWidth, toHeight) = Size(to);
        var (width, height) = (Math.Min(fromWidth, toWidth), Math.Min(fromHeight, toHeight));
        var (fromCanvas, toCanvas) = (Canvas(from), Canvas(to));
        var (fromRoot, toRoot) = (surfaces.Root(from), surfaces.Root(to));
        var (fromX, fromY) = (surfaces.Left(from) - surfaces.Left(fromRoot), surfaces.Top(from) - surfaces.Top(fromRoot));
        var (toX, toY) = (surfaces.Left(to) - surfaces.Left(toRoot), surfaces.Top(to) - surfaces.Top(toRoot));
        var upward = surfaces.Top(from) < surfaces.Top(to);
        for (var k = 0; k < height; k++)
        {
            var row = upward ? height - 1 - k : k;
            var (sy, dy) = (fromY + row, toY + row);
            if ((uint)sy >= (uint)fromCanvas.Height || (uint)dy >= (uint)toCanvas.Height)
            {
                continue;
            }
            var first = Math.Max(0, Math.Max(-fromX, -toX));
            var last = Math.Min(width, Math.Min(fromCanvas.Width - fromX, toCanvas.Width - toX));
            if (last <= first)
            {
                continue;
            }
            var (s, d) = (sy * fromCanvas.Width + fromX + first, dy * toCanvas.Width + toX + first);
            fromCanvas.Pixels.AsSpan(s, last - first).CopyTo(toCanvas.Pixels.AsSpan(d));
            fromCanvas.Covered.AsSpan(s, last - first).CopyTo(toCanvas.Covered.AsSpan(d));
        }
    }

    /// <summary>Fills the whole rectangle of a surface with one colour; a negative handle does nothing.</summary>
    // orig: replaces the surface fill sub_1DF23 exe 0x13323 asm (surface, colour: the rows from the top to the bottom corner, the columns from the left to the right one), which the text routines call (the line clear and the scroll)
    // DIVERGENCE: the original writes whole four-pixel groups through the sequencer's map mask; here exactly the rectangle's pixels are set, clipped to the root canvas
    public void Fill(short surface, byte colour)
    {
        if (surface < 0)
        {
            return;
        }
        var handle = (ushort)surface;
        var root = surfaces.Root(handle);
        var canvas = Canvas(handle);
        var (width, height) = Size(handle);
        canvas.Fill(surfaces.Left(handle) - surfaces.Left(root), surfaces.Top(handle) - surfaces.Top(root), width, height, colour);
    }

    /// <summary>
    /// Draws a picture's covered pixels with its top-left corner at screen point (x, y) onto a surface's root canvas; nothing happens without a picture (or one with no rows)
    /// and for a negative handle.
    /// </summary>
    /// <param name="surface">the surface drawn on</param>
    /// <param name="x">the left of the picture on the screen</param>
    /// <param name="y">the top</param>
    /// <param name="image">the frame to draw, or null</param>
    /// <param name="mirrored">whether the picture is drawn mirrored (the actor sprites of a record with the mirror flag; sub_30A0C passes it to the blit)</param>
    // orig: gfx_draw_bitmap_checked sub_2D220 exe 0x22620 matched (surface, x, y, flags 0, bitmap, frame): the surface check (sub_2D19A) only sets a flag that nothing reads, so the picture is
    // drawn whether or not the surface passes it; with no bitmap or a frame of no rows nothing is drawn; the blit itself is sub_1FF2A exe 0x1532A (Bitmap.Frame / IndexedCanvas.Draw)
    // C: the blit clips the rows and columns to the surface's own rectangle (its edges in the root's coordinates, signed compares), so a picture drawn on a sub-surface stays inside it
    // (differential cine-v1-3: the scene scrolls draw a whole picture at the corner of a window)
    // DIVERGENCE: a negative handle reads whatever lies before the surface tables in the original
    public void DrawChecked(short surface, int x, int y, IndexedImage? image, bool mirrored = false)
    {
        if (surface < 0 || image is null || image.Height <= 0)
        {
            return;
        }
        var handle = (ushort)surface;
        var root = surfaces.Root(handle);
        var (left, top) = (surfaces.Left(root), surfaces.Top(root));
        Canvas(handle).Draw(image, x - left, y - top, mirrored, surfaces.Left(handle) - left, surfaces.Top(handle) - top, surfaces.Right(handle) - left, surfaces.Bottom(handle) - top);
    }

    // orig: sub_2D19A exe 0x2259A matched (gfx_surface_bounds_valid): left and right within 0..319 and in order, top and bottom within 0..199 and in order
    private bool BoundsValid(short handle)
    {
        var (left, right, top, bottom) = (surfaces.Left((ushort)handle), surfaces.Right((ushort)handle), surfaces.Top((ushort)handle), surfaces.Bottom((ushort)handle));
        return left is >= 0 and < Screen320.Width && right is >= 0 and < Screen320.Width && left <= right
            && top is >= 0 and < Screen320.Height && bottom is >= 0 and < Screen320.Height && top <= bottom;
    }

    private (int Width, int Height) Size(ushort handle) =>
        (Math.Max(0, surfaces.Right(handle) - surfaces.Left(handle) + 1), Math.Max(0, surfaces.Bottom(handle) - surfaces.Top(handle) + 1));
}
