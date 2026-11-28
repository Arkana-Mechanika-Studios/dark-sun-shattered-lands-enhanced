using DarkSun.Core.World;

namespace DarkSun.Presentation;

/// <summary>
/// The debug overlay of the region's cell grid: over the cells of the visible window, a box on every cell whose flag 40 test is set (a blocked cell, or any cell
/// outside the region), and a box inside it in one colour when the cell's flag 20 is set and in another when it is not.
/// </summary>
/// <param name="painter">the surface painter the boxes are drawn with</param>
// orig: sub_24716 exe 0x19B16 asm (segment 142F); tests: RegionFlagOverlayTests
// UNCERTAIN: nothing in the game turns the overlay on that has been found; it is the original's own debugging aid, drawn on screen page 0.
public sealed class RegionFlagOverlay(SurfacePainter painter)
{
    /// <summary>The cells of the window across: from the window's first cell column to twenty more.</summary>
    public const int Columns = 21;

    /// <summary>The cells of the window down: from the window's first cell row to thirteen more.</summary>
    public const int Rows = 14;

    /// <summary>The colour of the outer box.</summary>
    public const ushort OuterColour = 0xFE;

    /// <summary>The colour of the inner box of a cell whose flag 20 is set.</summary>
    public const ushort Flag20Colour = 0x20;

    /// <summary>The colour of the inner box of a cell whose flag 20 is clear.</summary>
    public const ushort ClearColour = 0x34;

    private const int CellSize = RegionScene.CellSize;
    private const short ScreenPage = 0;

    /// <summary>Draws the boxes of the cells of the window onto the visible page.</summary>
    /// <param name="map">the region's cell grid, or null when none is loaded (every cell then tests as blocked)</param>
    /// <param name="viewX">the window's origin column in pixels (DS:1178)</param>
    /// <param name="viewY">the window's origin row in pixels (DS:117A)</param>
    // orig: sub_24716 exe 0x19B16 asm: the first cell is the window's origin divided by 16 (a signed division, truncating toward zero); for each row of the cells from there
    // and each column, left to right: the flag 40 test (sub_243CC, RegionGrid.GetFlag40) set draws the box of the cell's 16 x 16 pixels in 0xFE (sub_1CB7C,
    // SurfacePainter.Outline on page 0), then the box one pixel in on every side in 0x20 when the flag 20 test (sub_2443B, RegionGrid.GetFlag20) is set, else 0x34
    // UNVERIFIED: no original case; ported from the symbolic assembly.
    // C: the pixel corners are 16-bit words (the cell times 16 less the origin)
    public void Draw(RegionGrid? map, short viewX, short viewY)
    {
        var (firstColumn, firstRow) = (viewX / CellSize, viewY / CellSize);
        for (var row = firstRow; row <= firstRow + Rows - 1; row++)
        {
            for (var column = firstColumn; column <= firstColumn + Columns - 1; column++)
            {
                if (RegionGrid.GetFlag40(map, column, row) == 0)
                {
                    continue;
                }
                var (left, top) = ((short)(column * CellSize - viewX), (short)(row * CellSize - viewY));
                var (right, bottom) = ((short)(left + CellSize), (short)(top + CellSize));
                painter.Outline(ScreenPage, left, top, right, bottom, OuterColour);
                var inner = RegionGrid.GetFlag20(map, column, row) != 0 ? Flag20Colour : ClearColour;
                painter.Outline(ScreenPage, (short)(left + 1), (short)(top + 1), (short)(right - 1), (short)(bottom - 1), inner);
            }
        }
    }
}
