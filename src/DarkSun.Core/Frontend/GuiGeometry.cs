namespace DarkSun.Core.Frontend;

/// <summary>Point-in-rectangle tests of the interface code.</summary>
public static class GuiGeometry
{
    /// <summary>Whether a point lies inside a rectangle given by its corners, both corners included.</summary>
    /// <param name="left">the left edge (inclusive)</param>
    /// <param name="top">the top edge (inclusive)</param>
    /// <param name="right">the right edge (inclusive)</param>
    /// <param name="bottom">the bottom edge (inclusive)</param>
    /// <returns>true when left &lt;= x &lt;= right and top &lt;= y &lt;= bottom</returns>
    // orig: sub_79212 exe 0x70522 (matched); tests: GuiGeometryTests
    // C: all six arguments are signed 16-bit ints, so larger values wrap before they are compared. The original answers 1 or 0
    // DIVERGENCE: GuiControlRecord.Contains is the same test with an exclusive right and bottom edge (a width and a height); this one takes the corners
    public static bool InRectangle(int left, int top, int right, int bottom, int x, int y) =>
        (short)x >= (short)left && (short)x <= (short)right && (short)y >= (short)top && (short)y <= (short)bottom;
}
