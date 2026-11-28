namespace DarkSun.Core.World;

/// <summary>A point of an effect's outline, relative to the effect's centre.</summary>
// orig: the 4-byte (x, y) entries of the point lists the outline routines fill (words at +0 and +2)
public struct OutlinePoint(short x, short y)
{
    /// <summary>The x of the point.</summary>
    public short X = x;

    /// <summary>The y of the point.</summary>
    public short Y = y;
}

/// <summary>Turns a point about a centre by a number of 256ths of a turn.</summary>
/// <param name="centreX">the centre's x</param>
/// <param name="centreY">the centre's y</param>
/// <param name="x">the point's x, set to the turned point's</param>
/// <param name="y">the point's y, set to the turned point's</param>
/// <param name="turn">the turn, 256 to a whole turn</param>
// orig: the signature of the point turn sub_6A55A (PowerEngine.RotatePoint: centre x, centre y, near point x, near point y, angle)
public delegate void PointRotation(short centreX, short centreY, ref short x, ref short y, int turn);

/// <summary>
/// The point lists that mark the area of an effect on screen: the outline of a rectangle, an arc of an ellipse, and the turning of a list about a centre.
/// </summary>
/// <remarks>
/// The lists are filled into caller-owned spans (the original fills a buffer it is given the room of). The turning of a single point and the random numbers are the
/// power engine's, which the caller hands in.
/// </remarks>
/// <param name="world">the world, whose area collectors give the angle of a point, the pixel distance and the angle table</param>
/// <param name="rotate">turns one point about a centre (the power engine's)</param>
/// <param name="random">a random number from the first value to the second (sub_2D049, which the power engine has as its RandomRange)</param>
// orig: the effect-marker geometry of overlay 163 (sub_6A210 and its helpers, sub_69F0D); tests: EffectOutlinesTests, EffectShapesTests; the power engine's effect visual uses it (CombatAiPowersFightTests)
public sealed partial class EffectOutlines(GameWorld world, PointRotation rotate, Func<int, int, int> random)
{
    /// <summary>Turns the first <paramref name="count"/> points of a list about a centre.</summary>
    /// <param name="centreX">the centre's x</param>
    /// <param name="centreY">the centre's y</param>
    /// <param name="points">the list</param>
    /// <param name="turn">the turn, 256 to a whole turn</param>
    /// <param name="count">how many points to turn</param>
    // orig: sub_6A5FE exe 0x6080E matched (centre x, centre y, list, turn, count): the points from the last to the first, each by the point turn sub_6A55A
    // C: the count is a signed word counted down to zero, so a negative count runs off the list (here it throws)
    // UNVERIFIED: no original case; ported from the matched C
    public void RotatePoints(short centreX, short centreY, Span<OutlinePoint> points, int turn, short count)
    {
        var remaining = count;
        while (remaining-- != 0)
        {
            ref var point = ref points[remaining];
            rotate(centreX, centreY, ref point.X, ref point.Y, turn);
        }
    }

    /// <summary>
    /// The points of one straight edge of an outline: from a pivot, points at a fixed spacing along the line down from it, each turned about the pivot and moved by an
    /// offset.
    /// </summary>
    /// <param name="turn">the angle the edge is turned by (256 to a whole turn)</param>
    /// <param name="length">the length of the edge in pixels (the points run from 0 down to, not including, minus the length)</param>
    /// <param name="pivot">the y of the point the edge is turned about (its x is 0)</param>
    /// <param name="offsetX">added to each turned point's x</param>
    /// <param name="offsetY">added to each turned point's y</param>
    /// <param name="step">the spacing of the points in pixels</param>
    /// <param name="points">where the points go; as many as fit are made</param>
    /// <returns>the number of points made</returns>
    // orig: sub_6A19F exe 0x603AF matched (angle, length, pivot, x offset, y offset, spacing, list, room): the line's y counts down from 0 by the spacing while it is above
    // minus the length and the list has room; each point (0, y) is turned by sub_6A55A about (0, pivot) and the offsets are added
    // C: the comparison of minus the length with y is on 16-bit signed words, so a length of -32768 keeps its sign
    // verified against the original's captured calls: Recorded-entry batch 15 (WorldBatch15ReplayTests)
    public int EdgePoints(int turn, short length, short pivot, short offsetX, short offsetY, short step, Span<OutlinePoint> points)
    {
        var count = 0;
        short y = 0;
        while (!((short)-length >= y) && count < points.Length)
        {
            short x = 0, turnedY = y;
            rotate(0, pivot, ref x, ref turnedY, turn);
            points[count] = new OutlinePoint((short)(x + offsetX), (short)(turnedY + offsetY));
            y = (short)(y - step);
            count++;
        }
        return count;
    }

    /// <summary>
    /// The outline of a rectangle as points at a fixed spacing along its four sides, turned about the centre by an angle: the rectangle's centre is displaced by an offset
    /// from the point the outline is turned about.
    /// </summary>
    /// <param name="turn">the angle the outline is turned by (256 to a whole turn)</param>
    /// <param name="width">the rectangle's width in pixels</param>
    /// <param name="height">the rectangle's height</param>
    /// <param name="offsetX">the rectangle's centre less the turning point, x (the sides are placed at minus half the size minus this)</param>
    /// <param name="offsetY">the same, y</param>
    /// <param name="step">the spacing of the points in pixels</param>
    /// <param name="points">where the points go</param>
    /// <returns>the number of points made</returns>
    // orig: sub_6A210 exe 0x60420 matched (angle, width, height, x offset, y offset, spacing, list, room): the four sides by sub_6A19F with the angles 0x40 (width), 0x80
    // (height), 0xC0 (width), 0 (height) from the corners (left, top), (right, top), (right, bottom), (left, bottom), each side given the room the others left; then
    // the whole list is turned by the angle about (0, 0) by sub_6A5FE
    // C: half the size is the truncating division of a signed word by 2; the corners are 16-bit words
    // verified against the original's captured calls: Recorded-entry batch 15 (WorldBatch15ReplayTests)
    public int RectangleOutline(int turn, short width, short height, short offsetX, short offsetY, short step, Span<OutlinePoint> points)
    {
        var left = (short)(-(width / 2) - offsetX);
        var top = (short)(-(height / 2) - offsetY);
        var right = (short)(width / 2 - offsetX);
        var bottom = (short)(height / 2 - offsetY);
        var count = EdgePoints(0x40, width, 0, left, top, step, points);
        count += EdgePoints(0x80, height, 0, right, top, step, points[count..]);
        count += EdgePoints(0xC0, width, 0, right, bottom, step, points[count..]);
        count += EdgePoints(0, height, 0, left, bottom, step, points[count..]);
        RotatePoints(0, 0, points, turn, (short)count);
        return count;
    }

    /// <summary>
    /// The points of an arc of an ellipse, scattered: for each step of the angle from the first to the last, the point of the ellipse in that direction is pulled in
    /// towards the centre by a random amount and displaced along the direction of the offset.
    /// </summary>
    /// <param name="first">the angle the arc starts at (256 to a whole turn)</param>
    /// <param name="last">the angle it ends at</param>
    /// <param name="width">the ellipse's width (its x radius is half)</param>
    /// <param name="height">the ellipse's height</param>
    /// <param name="offsetX">the displacement of the arc from the origin, x</param>
    /// <param name="offsetY">the displacement, y</param>
    /// <param name="stepRate">the angle step, in 256ths of an angle index, before it is scaled by the ellipse's size</param>
    /// <param name="spread">the upper bound of a random number that sets how far the points are pulled in (0x100 is the least)</param>
    /// <param name="points">where the points go; the arc stops when they are full</param>
    /// <returns>the number of points made</returns>
    // orig: sub_69F0D exe 0x6011D asm (first angle, last angle, width, height, x offset, y offset, step rate, spread, list, room): the step is the rate times
    // 0x445C000 / (3 * mean size)^2 >> 8 (at least 1); the radii are half the width and height; the angle counts in 8.8 fixed point from the first and the arc
    // ends when the whole angles passed reach the span (last - first, & 0xFF, plus 1); per point: the ellipse point of the angle table, its distance d, a random pull
    // d - rand(0, d) * 32 / rand(0x20, 0x30), divided by rand(0x100, spread) and by d, scales the point, and the shortfall of its distance, scaled by the offset's
    // distance over d, is added along the offset's direction
    // C: the divisions are 32-bit signed (truncating) except the two 16-bit ones, and the products are 32-bit and shifted arithmetically; a zero divisor (a mean size of zero,
    // a point at the centre) raises a divide error in the original and throws here; the random numbers are drawn in the order rand(0, d), rand(0x20, 0x30), rand(0x100, spread)
    // verified through the power engine's effect visual (PowerEngine.EffectVisualCast): CombatAiPowersFightTests checks the random draws of the arena cast against the original's fight
    public int ArcPoints(short first, short last, short width, short height, short offsetX, short offsetY, short stepRate, short spread, Span<OutlinePoint> points)
    {
        var areas = world.Areas;
        var table = areas.AngleTable;
        var half = (short)((width + height) / 2);
        var third = (short)(half * 3);
        var quotient = 0x0445C000 / ((int)third * third);
        var step = (short)((long)stepRate * quotient >> 8);
        if (step == 0)
        {
            step = 1;
        }
        var radiusX = ((int)width << 8) / 0x200;
        var radiusY = ((int)height << 8) / 0x200;
        var remaining = (short)((last - first & 0xFF) + 1);
        var offsetDistance = (short)areas.PixelDistance(0, 0, offsetX, offsetY);
        var accumulator = (long)first << 8;
        var angleIndex = first;
        var count = 0;
        while (remaining > 0 && count < points.Length)
        {
            var previous = angleIndex;
            angleIndex = (short)(accumulator >> 8 & 0xFF);
            if (previous != angleIndex)
            {
                remaining -= (short)(angleIndex - previous & 0xFF);
            }
            var x = (short)((long)table[angleIndex].X * radiusX >> 8);
            var y = (short)((long)table[angleIndex].Y * radiusY >> 8);
            var distance = (short)areas.PixelDistance(0, 0, x, y);
            var pull = (short)random(0, distance);
            var pullSpread = (short)random(0x20, 0x30);
            pull = (short)((short)(pull << 5) / pullSpread);
            pull = (short)(distance - pull);
            var depth = (short)random(0x100, spread);
            pull = (short)(((int)pull << 8) / depth);
            var ratio = ((int)pull << 8) / distance;
            x = (short)((long)x * ratio >> 8);
            y = (short)((long)y * ratio >> 8);
            var shortfall = (short)(distance - (short)areas.PixelDistance(0, 0, x, y));
            var back = ((int)offsetDistance << 8) / distance;
            shortfall = (short)((long)shortfall * back >> 8);
            var direction = areas.Angle(0, 0, offsetX, offsetY);
            x = (short)(x + (short)((long)table[direction].X * shortfall >> 8));
            y = (short)(y + (short)((long)table[direction].Y * shortfall >> 8));
            points[count] = new OutlinePoint(x, y);
            accumulator += step;
            count++;
        }
        return count;
    }
}
