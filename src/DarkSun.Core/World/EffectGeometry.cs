namespace DarkSun.Core.World;

/// <summary>The point arithmetic the power visuals use to place their sprites on circles and ellipses.</summary>
/// <param name="world">the world, whose area collectors give the angle of a point and the angle table</param>
public sealed class EffectGeometry(GameWorld world)
{
    private const int HalfScale = 0x200;

    /// <summary>
    /// Sets a point, given relative to the centre, to the point of an ellipse in the same direction: the direction of the point from (0, 0) picks an entry of
    /// the angle table, whose x is scaled by half the first radius and whose y by half the second.
    /// </summary>
    /// <param name="x">the point's x</param>
    /// <param name="y">the point's y</param>
    /// <param name="radiusX">the ellipse's x radius, in the scale where 0x100 is a whole turn of the table</param>
    /// <param name="radiusY">the ellipse's y radius</param>
    /// <returns>the point on the ellipse</returns>
    // orig: sub_6A8A6 exe 0x60AB6 matched (two near pointers to the point, then the two radii): v = (radius << 8) / 0x200 as an int; the direction is sub_6A688 from (0, 0)
    // (AreaCollectors.Angle); x = table x * v >> 8 and y = table y * v >> 8
    // C: the radius shifts and divides as a 32-bit long, truncating towards zero; the products are 32-bit and shift right arithmetically; both results are stored as words
    // UNVERIFIED: no original case; ported from the matched C
    public (short X, short Y) EllipsePoint(short x, short y, short radiusX, short radiusY)
    {
        var scaledX = (short)(((long)radiusX << 8) / HalfScale);
        var scaledY = (short)(((long)radiusY << 8) / HalfScale);
        var entry = world.Areas.AngleTable[world.Areas.Angle(0, 0, x, y)];
        return ((short)((long)entry.X * scaledX >> 8), (short)((long)entry.Y * scaledY >> 8));
    }
}
