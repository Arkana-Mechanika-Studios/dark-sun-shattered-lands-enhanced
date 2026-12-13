using DarkSun.Content.Graphics;
using DarkSun.Core.Cinematics;
using DarkSun.Core.World;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The surfaces the transition effects and the scene scrolls of the cinematic player copy between, on the GUI stack's surface table: handles 0 and 1 are the visible and the working page,
/// the rest are made in the table (the arena of the stack's graphics) and have canvases of their size.
/// </summary>
// orig: the surface routines the transition overlay calls: sub_1BFA8 exe 0x113A8 (GraphicsSurfaces.Create), sub_1C02D exe 0x1142D (CreateSub), the edge setters sub_1DA3F / 58 / 71 / 8A,
// sub_2D163 exe 0x22563 (SurfaceCanvases.Copy), gfx_release_surface sub_2D205 exe 0x22605, sub_1C418 exe 0x11818 (GetPixel) and sub_1C2F4 exe 0x116F4 (PutPixel)
internal sealed class SdlMovieVideo(GuiStack stack) : ITransitionVideo
{
    private const ushort NoSurface = 0xFFFF;

    /// <inheritdoc />
    public int CreateSurface(ScreenRect area)
    {
        var handle = stack.Surfaces.Create(area.Left, area.Top, area.Right, area.Bottom);
        return handle == NoSurface ? -1 : handle;
    }

    /// <inheritdoc />
    public int CreateSubSurface(int parent, ScreenRect area)
    {
        var handle = stack.Surfaces.CreateSub((ushort)parent, area.Left, area.Top, area.Right, area.Bottom);
        return handle == NoSurface ? -1 : handle;
    }

    /// <inheritdoc />
    public void SetSurfaceLeft(int surface, short value) => stack.Surfaces.SetLeft((ushort)surface, value);

    /// <inheritdoc />
    public void SetSurfaceRight(int surface, short value) => stack.Surfaces.SetRight((ushort)surface, value);

    /// <inheritdoc />
    public void SetSurfaceTop(int surface, short value) => stack.Surfaces.SetTop((ushort)surface, value);

    /// <inheritdoc />
    public void SetSurfaceBottom(int surface, short value) => stack.Surfaces.SetBottom((ushort)surface, value);

    /// <inheritdoc />
    public void CopySurface(int source, int destination) => stack.Canvases.Copy((short)source, (short)destination);

    /// <inheritdoc />
    public void ReleaseSurface(int surface) => stack.Surfaces.Release((short)surface);

    /// <inheritdoc />
    public int GetPixel(int surface, int x, int y) => stack.Painter.GetPixel((short)surface, (short)x, (short)y);

    /// <inheritdoc />
    public void PutPixel(int surface, int x, int y, int colour) => stack.Painter.PutPixel((short)surface, (short)x, (short)y, (ushort)colour);
}

/// <summary>The integer line generator of the world port as the transition effects use it: the points of a line in a buffer of a given size.</summary>
// orig: sub_18B92 exe 0xDF92 (the buffer's address and size) and sub_18AFE exe 0xDEFE (the points), LinePoints
internal sealed class SdlLineTracer : ILineTracer
{
    private readonly LinePoints _line = new();

    /// <inheritdoc />
    // C: the generator writes one point (two words) for every step, the first point not included and the second included, and leaves the word 0x3E7 at the start of the buffer
    // when the line has no step or the bytes written reached the buffer's size; the steps are the larger of the two unsigned 16-bit distances
    public IReadOnlyList<(short X, short Y)>? Trace(int x1, int y1, int x2, int y2, int capacityBytes)
    {
        var length = (short)capacityBytes;
        var buffer = new ushort[Math.Max(2, (ushort)length / 2 + 2)];
        _line.SetBuffer(buffer, length);
        _line.Generate(x1, y1, x2, y2);
        if (buffer[0] == LinePoints.Sentinel)
        {
            return null;
        }
        var steps = Math.Min(Math.Max(Distance(x2, x1), Distance(y2, y1)), buffer.Length / 2);
        var points = new (short X, short Y)[steps];
        for (var step = 0; step < steps; step++)
        {
            points[step] = ((short)buffer[2 * step], (short)buffer[2 * step + 1]);
        }
        return points;
    }

    // the distance of the generator's axis helper (exe 0xDE08): the word difference, negated when its top bit is set
    private static int Distance(int a, int b)
    {
        var difference = (ushort)(a - b);
        return (difference & 0x8000) == 0 ? difference : (ushort)-difference;
    }
}
