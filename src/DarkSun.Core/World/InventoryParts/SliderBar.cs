using DarkSun.Core.Text;

namespace DarkSun.Core.World.Inventory;

/// <summary>The graphics surfaces the slider bar clips its fill with; the host implements them over its canvas.</summary>
// the routines it stands for (host drawing): sub_1C02D exe 0x1142D (GraphicsSurfaces.CreateSub), gfx_draw_bitmap_checked sub_2D220 exe 0x22620 (replaced.csv:
// IndexedCanvas.Draw) and gfx_release_surface sub_2D205 exe 0x22605 (GraphicsSurfaces.Release)
public interface IBarSurfaces
{
    /// <summary>Makes a surface of a rectangle (corners included) of another surface.</summary>
    /// <returns>the handle, or -1 when it cannot be made</returns>
    int CreateSubSurface(int parent, int left, int top, int right, int bottom);

    /// <summary>Draws one frame of a bitmap with its top left corner at a point of a surface; what lies outside the surface is not drawn.</summary>
    void DrawBitmap(int surface, int x, int y, IPieceBitmap bitmap, int frame);

    /// <summary>Gives a surface back.</summary>
    void ReleaseSurface(int surface);
}

/// <summary>
/// The horizontal bar that shows how much of a whole a value is: the bar's frame drawn at a point of a window, and over it the fill, cut to the share of
/// the value by a surface of just that width.
/// </summary>
// orig: overlay 176 sub_7B256 exe 0x72566 (named symbolic assembly, read against it); tests: SliderBarTests
public sealed class SliderBar(IPieceBitmapResources resources, IBarSurfaces surfaces)
{
    /// <summary>The BMP resource of the bar's frame.</summary>
    public const int FrameResource = 20106;

    /// <summary>The BMP resource of the bar's fill.</summary>
    public const int FillResource = 20107;

    /// <summary>The factor the value is scaled by: twice the fill's width in pixels (the width is halved at the end) when the value equals the maximum.</summary>
    public const int FullWidth = 0xA4;

    /// <summary>The surface the window's bitmap and the fill's clipping surface are made on (the screen).</summary>
    // UNCERTAIN: the frame is drawn by window_draw_bitmap on the current drawing surface (DS:3CD2); like every other window drawing of the interface
    // routines it is taken to be the screen surface 1, which is also the parent the original gives the fill's surface
    public const int Screen = 1;

    // the texts at DS:1CF3 and DS:1D18
    private static string FrameMessage => OriginalText.Get(OriginalMessage.SliderFrameFailed);
    private static string FillMessage => OriginalText.Get(OriginalMessage.SliderFillFailed);
    private const int FillHeight = 10;
    private const int NoSurface = -1;

    private readonly IPieceBitmapResources _resources = resources ?? throw new ArgumentNullException(nameof(resources));
    private readonly IBarSurfaces _surfaces = surfaces ?? throw new ArgumentNullException(nameof(surfaces));

    /// <summary>Draws the bar at a point of a window.</summary>
    /// <param name="window">the window drawn into</param>
    /// <param name="x">the bar's left edge, in window coordinates</param>
    /// <param name="y">the bar's top edge, in window coordinates</param>
    /// <param name="maximum">the whole the value is a share of (a word; 0 leaves the value unscaled)</param>
    /// <param name="value">the value (a word)</param>
    // orig: sub_7B256 exe 0x72566 (window, x, y, maximum, value): the BMP resources 20106 and 20107 read (a resource that cannot be read ends the game with
    // [SliderFrameFailed] / "BMP_pCmbtInfoBa2", sub_520A4 = sub_6B0B8 through its overlay stub), the frame drawn at (x, y) by
    // window_draw_bitmap, the width value * 0xA4, divided by the maximum when that is not 0, then by 2; a surface made on the screen from (x + 1, y + 1)
    // for that width (right = x + 1 + width) and 10 rows down (y + 10), all plus the window's origin (the words +0x96 and +0x98 of the window object), the
    // fill drawn at (x + 1, y + 1) on it and the surface given back; the two bitmaps freed
    // C: the product is the low 16 bits of the signed multiplication; both divisions are unsigned word divisions (div); every coordinate is a 16-bit sum
    // DIVERGENCE: the bitmaps are not freed (sub_3FB3C: the garbage collector's); the fatal exit is an exception
    public void Draw(IWindowCanvas window, int x, int y, int maximum, int value)
    {
        ArgumentNullException.ThrowIfNull(window);
        var frame = _resources.Read(FrameResource, false) ?? throw new InvalidOperationException(FrameMessage);
        var fill = _resources.Read(FillResource, false) ?? throw new InvalidOperationException(FillMessage);
        frame.Draw((short)(window.Left + x), (short)(window.Top + y), 0);
        var width = (ushort)(value * FullWidth);
        if ((ushort)maximum != 0)
        {
            width = (ushort)(width / (ushort)maximum);
        }
        width = (ushort)(width / 2);
        var left = (short)(window.Left + x + 1);
        var top = (short)(window.Top + y + 1);
        var surface = (short)_surfaces.CreateSubSurface(Screen, left, top, (short)(window.Left + x + width + 1), (short)(window.Top + y + FillHeight));
        if (surface == NoSurface)
        {
            return;
        }
        _surfaces.DrawBitmap(surface, left, top, fill, 0);
        _surfaces.ReleaseSurface(surface);
    }
}
