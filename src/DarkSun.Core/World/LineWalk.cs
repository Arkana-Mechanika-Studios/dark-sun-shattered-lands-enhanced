namespace DarkSun.Core.World;

/// <summary>
/// The original's line walk between two map points: an integer line drawn from the point with the larger x to the other, one
/// step at a time, asking at each point but the last whether it blocks. It returns 0 for a clear line and 0xFFFF for a
/// blocked one.
/// </summary>
// orig: sub_18A24 exe 0xDE24 (named symbolic assembly), with its axis helper 0898:0088 (exe 0xDE08) and step helper 0898:0142
// (exe 0xDEC2); the per-point test is far 150F:0002 (exe 0x1A4F2), supplied by the caller; tests: LineOfSightTests
public static class LineWalk
{
    public const int Clear = 0;
    public const int Blocked = 0xFFFF;

    private const int MaxDelta = 0xFF;

    /// <summary>Walks the line from one point to another (x, y and layer, all 16-bit words; the callers pass layer 0).</summary>
    /// <param name="blockedAt">whether the point (x, y) blocks the line</param>
    /// <returns>0 when nothing blocks the line, 0xFFFF when a point does; when the layers are more than 255 apart the second
    /// point's x (the original returns whatever its x register held)</returns>
    // C: the points are swapped, whole, when the first x is not greater than the second, so when the x are equal the walk runs
    // from the second point; the first point (the start) is not tested, nor is the last one reached
    // C: only the layers' distance is checked against 255; the x and y distances are not
    public static int Run(int x1, int y1, int z1, int x2, int y2, int z2, Func<int, int, bool> blockedAt) =>
        Run(ref x1, ref y1, ref z1, ref x2, ref y2, ref z2, blockedAt);

    /// <summary>
    /// The same, leaving in the arguments what the original leaves in its stack copies: the endpoint words as unsigned words, the
    /// two points swapped whole when the first x is not greater than the second.
    /// </summary>
    // orig: exe 0xDE24 normalizes its stack arguments in place (the oracle projects them: the maintainers' notes (not published))
    public static int Run(ref int x1, ref int y1, ref int z1, ref int x2, ref int y2, ref int z2, Func<int, int, bool> blockedAt)
    {
        ArgumentNullException.ThrowIfNull(blockedAt);
        (x1, y1, z1, x2, y2, z2) = ((ushort)x1, (ushort)y1, (ushort)z1, (ushort)x2, (ushort)y2, (ushort)z2);
        if (x1 <= x2)
        {
            (x1, x2, y1, y2, z1, z2) = (x2, x1, y2, y1, z2, z1);
        }
        var (dz, stepZ) = Axis(z2, z1);
        if (dz > MaxDelta)
        {
            return x2;
        }
        var (dx, stepX) = Axis(x2, x1);
        var (dy, stepY) = Axis(y2, y1);
        var steps = Math.Max(dx, dy);
        if (steps == 0)
        {
            return Clear;
        }
        int x = x1, y = y1, z = z1;
        int errorX = steps >> 1, errorY = steps >> 1, errorZ = 0;
        for (var left = steps; ; )
        {
            // orig: the step helper: each axis adds its distance to its error and moves when the error reaches the step count
            errorX += dx;
            if (errorX >= steps)
            {
                x = (ushort)(x + stepX);
                errorX -= steps;
            }
            errorY += dy;
            if (errorY >= steps)
            {
                y = (ushort)(y + stepY);
                errorY -= steps;
            }
            errorZ += dz;
            while (errorZ >= steps)
            {
                errorZ -= steps;
                z = (ushort)(z + stepZ);
            }
            if (--left == 0)
            {
                return Clear;
            }
            if (blockedAt(x, y))
            {
                return Blocked;
            }
        }
    }

    /// <summary>The distance from b to a and the step (+1 or -1 as a word) from b towards a.</summary>
    // orig: exe 0xDE08: the difference is taken in a word and negated when its top bit is set
    internal static (int Distance, int Step) Axis(int a, int b)
    {
        var difference = (ushort)(a - b);
        return (difference & 0x8000) == 0 ? (difference, 1) : ((ushort)-difference, 0xFFFF);
    }
}
