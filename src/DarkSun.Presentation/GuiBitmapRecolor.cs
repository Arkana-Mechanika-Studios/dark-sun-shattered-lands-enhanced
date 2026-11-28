using DarkSun.Content.Graphics;

namespace DarkSun.Presentation;

/// <summary>The gate in front of the bitmap recolouring: a GUI bitmap is recoloured only while the GUI's recolour flag is set.</summary>
public static class GuiBitmapRecolor
{
    /// <summary>The bit of the GUI flag word (DS:9E18) that turns the recolouring on.</summary>
    // UNCERTAIN: what the mode is called; the flag word's other bits (0x10 and 0x20) belong to the GUI start-up and shutdown (sub_3595C), the 0x08 bit is read only here
    public const int RecolorFlag = 8;

    /// <summary>
    /// Recolours a bitmap through the GUI translation table when the recolour flag is set. A missing bitmap is an error.
    /// </summary>
    /// <param name="bitmap">the image resource, changed in place; null is refused</param>
    /// <param name="guiFlags">the GUI flag word (DS:9E18)</param>
    /// <param name="table">the 256-byte translation table (the bytes at DS:200628)</param>
    /// <returns>0, or -1 when there is no bitmap</returns>
    // orig: sub_35C3F exe 0x2B03F matched (the recolour itself is sub_20FA4, BitmapRecolor.Apply); tests: GuiBitmapRecolorTests
    // C: the flag test is a bit mask (the word and 8), not a compare; the table is passed to the recolour as it is, so a table shorter than 256 bytes is refused there
    public static int Apply(byte[]? bitmap, int guiFlags, ReadOnlySpan<byte> table)
    {
        if (bitmap is null)
        {
            return -1;
        }
        if ((guiFlags & RecolorFlag) != 0)
        {
            BitmapRecolor.Apply(bitmap, table);
        }
        return 0;
    }
}
