using DarkSun.Content.Graphics;

namespace DarkSun.Presentation;

/// <summary>Draws a BMP resource of RESOURCE.GFF on the working page, optionally centred on a point.</summary>
public static class CentredBitmap
{
    /// <summary>Draw at the given point, top-left.</summary>
    public const int AtPoint = 0;

    /// <summary>Centre horizontally on the point's x.</summary>
    public const int CentreX = 1;

    /// <summary>Centre vertically on the point's y.</summary>
    public const int CentreY = 2;

    /// <summary>Centre on both.</summary>
    public const int CentreBoth = 3;

    /// <summary>
    /// Draws frame 0 of the BMP resource with that id: mode 1 puts the picture's left at ((x - width) >> 1) + 1, mode 2 its top at ((y - height) >> 1) + 1,
    /// mode 3 both, any other mode at the point as given. Nothing is drawn when the game has no such resource.
    /// </summary>
    /// <param name="page">the working page (surface 1)</param>
    /// <param name="art">RESOURCE.GFF's pictures</param>
    // orig: sub_70E80 exe 0x67890 asm (vm_resource_read of the BMP chunk, gfx_bitmap_width / gfx_bitmap_height of frame 0, gfx_draw_bitmap_checked on surface 1, then the
    // free of the picture, which the managed lifetime does); tests: CentredBitmapTests
    // C: the point is two 16-bit words; the centring subtracts the size, shifts right logically and adds one, in 16 bits, so a picture wider than the
    // point puts its left far to the right (off the page, where nothing shows); the width and the height of a missing frame would be FFFF, but then nothing is drawn either
    // DORMANT: after mode 1's jump the code holds a second jump to the vertical centring that nothing reaches; a mode outside 0..3 draws as mode 0 does
    public static void Draw(IndexedCanvas page, GuiArt art, int id, int mode, short x, short y)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(art);
        if (art.Image("BMP ", id) is not { } image)
        {
            return;
        }
        if (mode is CentreX or CentreBoth)
        {
            x = Centre(x, image.Width);
        }
        if (mode is CentreY or CentreBoth)
        {
            y = Centre(y, image.Height);
        }
        page.Draw(image, x, y, mirrored: false);
    }

    private static short Centre(short at, int size) => (short)(((ushort)(at - (ushort)size) >> 1) + 1);
}
