using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Gui;

/// <summary>
/// The raw drawing the GUI does on a surface handle, without the clip list: the bitmap blit, the rectangle fill and the exclusive-or pixel and line of the rubber-band frame, with
/// the surface table operations of the software cursor. It is the surface side of the cursor (<see cref="IGuiCursorSurfaces{TBitmap}"/>) and of the window-relative drawing
/// (<see cref="IGuiBitmapPainter{TBitmap}"/>, <see cref="IGuiFillPainter"/>).
/// </summary>
/// <param name="surfaces">the surface table</param>
/// <param name="canvases">the pixels behind the surfaces</param>
/// <param name="painter">the pixel, fill and exclusive-or primitives</param>
// orig: gfx_draw_bitmap_checked sub_2D220 exe 0x22620 over gfx_draw_bitmap sub_1FF2A exe 0x1532A (DrawBitmap), gfx_bitmap_width sub_20EC2 exe 0x162C2 and gfx_bitmap_height sub_20F1C
// exe 0x1631C, gfx_fill_rect sub_1CC8C exe 0x1208C (FillRect), sub_21758 exe 0x16B58 (XorPixel) and sub_212B5 exe 0x166B5 (XorLine), the surface operations of GuiSurfaceOps;
// tests: GuiSurfaceDrawingTests
// C: every GUI caller passes the flags 0. The bitmap blit draws the frame's covered pixels through the canvas of the surface's root, clipped to the surface's own rectangle (the clip rectangle the clipped
// draws set on the draw surface), mirrored in place by flag bit 0 (horizontal) and bit 1 (vertical); the original decodes the span stream straight into the planes. The vertical
// reflection of the original is read from the flag test at exe 0x15919, not compared with a capture.
// UNVERIFIED: no original case for any of these; the exclusive-or line steps like a Bresenham line from the first end to the second, both ends included; sub_212B5 is the
// sloped-line code of gfx_draw_line with an exclusive-or store, but only the frame's horizontal and vertical lines (GuiOutline) are drawn through it
public sealed class GuiSurfaceDrawing(GraphicsSurfaces surfaces, SurfaceCanvases canvases, SurfacePainter painter) : IGuiCursorSurfaces<GuiBitmap>, IGuiFillPainter
{
    private const int MirrorHorizontal = 1;
    private const int MirrorVertical = 2;

    private readonly GraphicsSurfaces _surfaces = surfaces ?? throw new ArgumentNullException(nameof(surfaces));
    private readonly SurfaceCanvases _canvases = canvases ?? throw new ArgumentNullException(nameof(canvases));
    private readonly SurfacePainter _painter = painter ?? throw new ArgumentNullException(nameof(painter));
    private readonly GuiSurfaceOps _ops = new(surfaces, canvases);

    /// <inheritdoc />
    public short CreateSubSurface(int parent, int left, int top, int right, int bottom) => _ops.CreateSubSurface(parent, left, top, right, bottom);

    /// <inheritdoc />
    public short CreateSurface(int left, int top, int right, int bottom) => _ops.CreateSurface(left, top, right, bottom);

    /// <inheritdoc />
    public void DeleteSurface(int handle) => _ops.DeleteSurface(handle);

    /// <inheritdoc />
    public void CopyPixels(int source, int destination) => _ops.CopyPixels(source, destination);

    /// <inheritdoc />
    public int BitmapWidth(GuiBitmap bitmap, uint frame) => bitmap.Width(frame);

    /// <inheritdoc />
    public int BitmapHeight(GuiBitmap bitmap, uint frame) => bitmap.Height(frame);

    /// <inheritdoc />
    // orig: gfx_draw_bitmap_checked sub_2D220 exe 0x22620: a negative handle, no bitmap or a frame of no rows draws nothing (the validator only sets a flag nothing reads)
    public void DrawBitmap(int surface, int x, int y, int flags, GuiBitmap bitmap, uint frame)
    {
        if (surface < 0 || bitmap is null || bitmap.Image(frame) is not { Height: > 0 } image)
        {
            return;
        }
        var handle = (ushort)surface;
        _surfaces.Select(handle);
        var (active, backing) = (_surfaces.Active, _surfaces.Backing);
        var canvas = _canvases.Canvas(handle);
        var (left, top) = ((short)x, (short)y);
        for (var row = 0; row < image.Height; row++)
        {
            var screenY = top + row;
            var canvasY = screenY - backing.Top;
            if (screenY < active.Top || screenY > active.Bottom || (uint)canvasY >= (uint)canvas.Height)
            {
                continue;
            }
            var sourceRow = (flags & MirrorVertical) != 0 ? image.Height - 1 - row : row;
            for (var column = 0; column < image.Width; column++)
            {
                var screenX = left + column;
                var canvasX = screenX - backing.Left;
                var source = sourceRow * image.Width + ((flags & MirrorHorizontal) != 0 ? image.Width - 1 - column : column);
                if (screenX < active.Left || screenX > active.Right || (uint)canvasX >= (uint)canvas.Width || !image.Covered[source])
                {
                    continue;
                }
                canvas.Pixels[canvasY * canvas.Width + canvasX] = image.Pixels[source];
                canvas.Covered[canvasY * canvas.Width + canvasX] = true;
            }
        }
    }

    /// <inheritdoc />
    public void FillRect(int surface, int x1, int y1, int x2, int y2, int color) =>
        _painter.FillRect((short)surface, (short)x1, (short)y1, (short)x2, (short)y2, (ushort)color);

    /// <inheritdoc />
    public void XorPixel(int surface, int x, int y, int value) => _painter.XorPixel((short)surface, (short)x, (short)y, (ushort)value);

    /// <inheritdoc />
    public void XorLine(int surface, int x1, int y1, int x2, int y2, int value)
    {
        int dx = Math.Abs(x2 - x1), dy = -Math.Abs(y2 - y1);
        int stepX = x1 < x2 ? 1 : -1, stepY = y1 < y2 ? 1 : -1;
        var error = dx + dy;
        var (x, y) = (x1, y1);
        while (true)
        {
            XorPixel(surface, x, y, value);
            if (x == x2 && y == y2)
            {
                return;
            }
            var doubled = 2 * error;
            if (doubled >= dy)
            {
                error += dy;
                x += stepX;
            }
            if (doubled <= dx)
            {
                error += dx;
                y += stepY;
            }
        }
    }
}
