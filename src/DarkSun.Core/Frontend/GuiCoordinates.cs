namespace DarkSun.Core.Frontend;

/// <summary>Coordinate helpers of the GUI's mouse code.</summary>
public static class GuiCoordinates
{
    /// <summary>
    /// Snaps a position down to the 8-pixel grid: both coordinates have their low three bits cleared (an arithmetic shift right by 3, then left by 3).
    /// </summary>
    /// <param name="x">the x coordinate</param>
    /// <param name="y">the y coordinate</param>
    /// <param name="snappedX">x rounded down to a multiple of 8</param>
    /// <param name="snappedY">y rounded down to a multiple of 8</param>
    /// <returns>0 always</returns>
    // orig: sub_395BC exe 0x2E9BC matched; tests: GuiCoordinatesTests
    // C: the coordinates are signed 16-bit ints, so a negative coordinate rounds toward minus infinity (-1 becomes -8). The original stores the results through
    // two far pointers; the mouse decoder sub_38D14 passes the position it hands to a callback of kind 1.
    public static int SnapToGrid(int x, int y, out int snappedX, out int snappedY)
    {
        snappedX = (short)((short)x >> 3 << 3);
        snappedY = (short)((short)y >> 3 << 3);
        return 0;
    }
}
