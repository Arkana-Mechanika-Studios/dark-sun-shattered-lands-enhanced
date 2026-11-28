namespace DarkSun.Core.Frontend;

/// <summary>
/// The two raw drawing routines of the graphics driver that the rubber-band frame uses: both exclusive-or the value into the surface's pixels (the
/// original writes it through the VGA planes with the exclusive-or latch), so drawing the same frame again erases it. The host implements them over its
/// canvas; the geometry of the frame is <see cref="GuiOutline"/>'s.
/// </summary>
// the driver routines it stands for (not ported, host drawing): sub_21758 at exe 0x16B58 (one pixel) and sub_212B5 at exe 0x166B5 (gfx_draw_line_alternate), both symbolic assembly
// UNCERTAIN: the line routine's exact stepping (which pixels a slanted line touches) is the host's; the frame only draws horizontal and vertical lines
public interface IGuiXorSurface
{
    /// <summary>Exclusive-ors a value into one pixel of a surface.</summary>
    /// <param name="surface">the surface handle (the drawing page)</param>
    void XorPixel(int surface, int x, int y, int value);

    /// <summary>Exclusive-ors a value into every pixel of the line from (x1, y1) to (x2, y2), both ends included.</summary>
    /// <param name="surface">the surface handle (the drawing page)</param>
    void XorLine(int surface, int x1, int y1, int x2, int y2, int value);
}

/// <summary>The one-pixel rectangle outline of the cursor's rubber-band frame.</summary>
public static class GuiOutline
{
    /// <summary>
    /// Draws the outline of a rectangle from two corners: a point when both coordinates agree, a single line when only one does, otherwise four lines
    /// that chase each other round the frame (top left to right, right edge down, bottom right to left, left edge up) so that no corner is drawn twice.
    /// The value is the XOR of the GUI colour slots 1 and 8, so the frame shows against any background and a second call removes it.
    /// </summary>
    /// <param name="surface">the host's drawing routines</param>
    /// <param name="surfaceHandle">the drawing page (DS:A05D)</param>
    /// <param name="colors">the GUI colours (DS:A1BF..); slots 1 and 8 are read</param>
    /// <param name="left">the first corner's x</param>
    /// <param name="top">the first corner's y</param>
    /// <param name="right">the second corner's x</param>
    /// <param name="bottom">the second corner's y</param>
    // orig: sub_394E4 exe 0x2E8E4 asm; tests: GuiOutlineTests
    // C: the arithmetic is 16-bit (the +1 and -1 on the inner ends wrap); a reversed rectangle is drawn as given, with the same four lines. The value pushed is
    // the 16-bit XOR of the two slots. The original returns nothing (its last act is the draw call, or the near jump to the epilogue after the single pixel).
    public static void Draw(IGuiXorSurface surface, int surfaceHandle, GuiColors colors, int left, int top, int right, int bottom)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(colors);
        int value = (ushort)(colors[1] ^ colors[8]);
        left = (short)left;
        top = (short)top;
        right = (short)right;
        bottom = (short)bottom;
        if (left == right && top == bottom)
        {
            surface.XorPixel(surfaceHandle, left, top, value);
        }
        else if (left == right || top == bottom)
        {
            surface.XorLine(surfaceHandle, left, top, right, bottom, value);
        }
        else
        {
            surface.XorLine(surfaceHandle, left, top, right, top, value);
            surface.XorLine(surfaceHandle, right, (short)(top + 1), right, bottom, value);
            surface.XorLine(surfaceHandle, (short)(right - 1), bottom, left, bottom, value);
            surface.XorLine(surfaceHandle, left, (short)(bottom - 1), left, (short)(top + 1), value);
        }
    }
}
