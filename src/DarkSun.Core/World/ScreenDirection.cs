namespace DarkSun.Core.World;

/// <summary>The direction from the middle of the screen to a point on it, the way the view is scrolled by the pointer.</summary>
public static class ScreenDirection
{
    private const int CentreX = 160;
    private const int CentreY = 100;

    // orig: the word table at DS:0D6A (mechanic_item_N_fa830c, file offset 300746): the diagonal of each quadrant, up-left 7, down-left 5, down-right 3, up-right 1
    private static readonly byte[] Diagonals = [7, 5, 3, 1];

    /// <summary>
    /// The direction (0 up, 2 right, 4 down, 6 left, odd values the diagonals clockwise from up-right) from the screen's middle (160, 100) to a point: a point on an axis gives that axis'
    /// direction, otherwise the offsets are scaled to the screen's 160 x 100 half sizes and compared with the 0x32/0x80 and 0x50/0x80 ratios to pick a straight direction or the diagonal.
    /// </summary>
    /// <param name="x">the point's x on the screen</param>
    /// <param name="y">the point's y</param>
    // orig: sub_291F9 exe 0x1E5F9 matched (x, y): dx = x - 160, dy = y - 100, the quadrant (dx below 0 is left, above 0 right; dy below 0 is up) picks the diagonal; the point's centre gives up;
    // v2 = |dx|, v4 = |dy|, v6 = (v2 << 7) / 0xA0, v8 = (v4 << 7) / 0x64, v10 = v8 * 0x50 >> 7, v12 = v6 * 0x32 >> 7; |dy| not above v12 is left or right, |dx| not above v10 is up or down,
    // else the diagonal
    // C: everything is a 16-bit signed int (the shifts and products wrap there); the divisions truncate towards zero
    // UNVERIFIED: no original case; ported from the matched C
    public static int Of(short x, short y)
    {
        var dx = (short)(x - CentreX);
        var dy = (short)(y - CentreY);
        if (dx == 0)
        {
            return dy == 0 || dy < 0 ? 0 : 4;
        }
        if (dy == 0)
        {
            return dx < 0 ? 6 : 2;
        }
        var quadrant = dx > 0 ? (dy > 0 ? 2 : 3) : (dy > 0 ? 1 : 0);
        var across = (short)Math.Abs((int)dx);
        var down = (short)Math.Abs((int)dy);
        var scaledAcross = (short)((short)(across << 7) / 0xA0);
        var scaledDown = (short)((short)(down << 7) / 0x64);
        var limitDown = (short)((short)(scaledDown * 0x50) >> 7);
        var limitAcross = (short)((short)(scaledAcross * 0x32) >> 7);
        if (down <= limitAcross)
        {
            return dx >= 0 ? 2 : 6;
        }
        if (across <= limitDown)
        {
            return dy < 0 ? 0 : 4;
        }
        return Diagonals[quadrant];
    }
}
