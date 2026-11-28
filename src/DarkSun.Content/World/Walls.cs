using DarkSun.Content.Gff;

namespace DarkSun.Content.World;

/// <summary>Wall sprites: GMAP wall index n of region r is GPLDATA.GFF WALL/(100 r + n - 1).</summary>
// orig: sub_2F243 loads WALL/(100 r + n - 1) for n from 1 and stops at the first missing id; 14,900 installed wall cells resolve with it
// orig: 4 cells of region 30 name walls 16 to 18, which do not exist (region 30 has 15); sub_2F243 first sets all 31 handle slots to -1 (sub_2F341) and stores the -1 of the first
// missing id, so those cells have no wall in the original either (only the width and height bytes of the slots keep the previous region's values). The screen witness of
// oracle/contracts/sweeps/regions/rgn1e-walls-x2 (region 30 entered from region 7, which has 31 walls; the four cells in view) shows the idle frames equal to this,
// which draws nothing there
public static class Walls
{
    public static readonly GffTag WallType = GffTag.Parse("WALL");

    /// <summary>The WALL chunk id of a wall index (1..31) in a region; null for index 0 (no wall).</summary>
    public static int? WallId(int region, int wallIndex) => wallIndex == 0 ? null : region * 100 + wallIndex - 1;
}
