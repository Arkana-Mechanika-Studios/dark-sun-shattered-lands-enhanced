using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>
/// Finds a free spot for a creature near a tile: squares of growing radius around it, scanned x first, until one fits the
/// creature's footprint, is not in view when that is asked, and (for the first attempt) has a clear line to the tile.
/// </summary>
/// <param name="map">the live map (null: every tile counts as blocked, as the original's flag test does)</param>
/// <param name="viewport">the view window, for the search mode that avoids it</param>
/// <param name="obstruction">the line-of-sight test; without one only the tile itself has a clear line</param>
// orig: sub_74049 exe 0x6ACB9 (matched), its footprint test sub_2B27B exe 0x2067B (matched) over RegionGrid.GetFlag40 (sub_243CC);
// tests: PlacementSearchTests
// DIVERGENCE: a line to another tile than the origin needs the line walk (exe 0xDE24), which is not ported; without an
// obstruction test that search stops with an unsupported error
public sealed class PlacementSearch(Func<RegionGrid?> map, Viewport viewport, LineObstruction? obstruction = null)
{
    private const int MaxRadius = 0x14;
    private const int Margin = 0x40;
    private const int ViewWidth = 0x140;
    private const int ViewHeight = 0xC8;
    private const int ViewMode = 1;

    /// <summary>
    /// The pixel centre of the first spot that fits, searching radius 0 to 19 around the tile; false (and a position that
    /// means nothing) when none does.
    /// </summary>
    /// <param name="search">1 keeps the spot out of the view window (with a margin); other values do not</param>
    /// <param name="lineOfSight">require a clear line from the tile to the spot</param>
    /// <param name="footprint">the creature's size byte: width in its low three bits, depth above them</param>
    public bool Find(int tileX, int tileY, int search, bool lineOfSight, int footprint, out int pixelX, out int pixelY)
    {
        var (half, depth) = (footprint & 7, footprint / 8);
        (pixelX, pixelY) = (0, 0);
        var found = false;
        for (var radius = 0; radius < MaxRadius && !found; radius++)
        {
            for (var x = tileX - radius; x <= tileX + radius && !found; x++)
            {
                for (var y = tileY - radius; y <= tileY + radius && !found; y++)
                {
                    if (x < 0 || x >= RegionGrid.Width || y < 0 || y >= 0x62 || !Fits(x, y, half, depth))
                    {
                        continue;
                    }
                    (pixelX, pixelY) = ((x << 4) + 8, (y << 4) + 8);
                    found = (search != ViewMode || OutsideView(pixelX, pixelY)) && (!lineOfSight || Clear(tileX, tileY, x, y));
                }
            }
        }
        return found;
    }

    private bool Fits(int x, int y, int half, int depth) => Fits(map(), x, y, half, depth);

    /// <summary>Whether a footprint (half width each side, depth upward) fits at a tile: no cell of it has flag 40.</summary>
    // orig: sub_2B27B exe 0x2067B
    public static bool Fits(RegionGrid? map, int x, int y, int half, int depth)
    {
        for (var side = -half; side <= half; side++)
        {
            for (var up = 0; up <= depth; up++)
            {
                if (RegionGrid.GetFlag40(map, x + side, y - up) != 0)
                {
                    return false;
                }
            }
        }
        return true;
    }

    private bool OutsideView(int x, int y) =>
        x + Margin < viewport.X || x - Margin > viewport.X + ViewWidth || y + Margin < viewport.Y || y - Margin > viewport.Y + ViewHeight;

    private bool Clear(int fromX, int fromY, int toX, int toY) => (fromX, fromY) == (toX, toY)
        || !(obstruction ?? throw new ScriptUnsupportedException("The line-of-sight walk is not ported yet."))(fromX, fromY, toX, toY);
}
