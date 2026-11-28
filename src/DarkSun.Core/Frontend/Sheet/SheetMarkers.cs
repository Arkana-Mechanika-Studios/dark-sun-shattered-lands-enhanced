using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Frontend;

/// <summary>The two small marks the creation sheet draws at a pair of points: four squares, each with a shadow.</summary>
// orig: overlay 167: sub_6EAC1 exe 0x65071 (matched C); the sibling that draws the six ability bullets is CreationSheet.Bullets; tests: CharacterSheetTests
public static class SheetMarkers
{
    private const int Size = 3;
    private const int ShadowInk = 0x1F;

    /// <summary>
    /// Fills a square of 4 by 4 at each of two points in the shade colour, each followed by its shadow: the same square moved by an offset in both directions, in
    /// the ink 0x1F.
    /// </summary>
    /// <param name="window">the creation window</param>
    /// <param name="firstX">the first square's left edge</param>
    /// <param name="firstY">the first square's top edge</param>
    /// <param name="secondX">the second square's left edge</param>
    /// <param name="secondY">the second square's top edge</param>
    /// <param name="shadow">the shadow's offset from the square (the screens pass 1)</param>
    // orig: sub_6EAC1 exe 0x65071 (x1, y1, x2, y2, offset): window_fill_rect (DS:11A4, x1, y1, x1 + 3, y1 + 3, DS:3270), the same moved by the offset in 0x1F, then the
    // second point the same way; the square is drawn before its shadow
    // C: the coordinates are 16-bit words
    // DIVERGENCE: the window is the caller's (the original reads the creation window DS:11A4)
    public static void Draw(IWindowCanvas window, int firstX, int firstY, int secondX, int secondY, int shadow)
    {
        ArgumentNullException.ThrowIfNull(window);
        Square(window, firstX, firstY, shadow);
        Square(window, secondX, secondY, shadow);
    }

    private static void Square(IWindowCanvas window, int x, int y, int shadow)
    {
        window.FillRectangle((short)x, (short)y, (short)(x + Size), (short)(y + Size), window.ShadeColor);
        window.FillRectangle((short)(x + shadow), (short)(y + shadow), (short)(x + shadow + Size), (short)(y + shadow + Size), ShadowInk);
    }
}
