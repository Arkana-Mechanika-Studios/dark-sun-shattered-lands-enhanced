namespace DarkSun.Core.World;

/// <summary>The area shapes of an effect marker: the scattered top edge of a rectangle, a ring, and the whole shape generator that orders its points from the centre out.</summary>
public sealed partial class EffectOutlines
{
    /// <summary>
    /// The points of an area marker: the points of the shape, scattered, turned about the centre by the turn and ordered by their distance from the offset point, nearest first.
    /// </summary>
    /// <param name="shape">the shape (0 rectangle, 1 circle, 2 ellipse); any other value makes no points</param>
    /// <param name="stepRate">the point density: the angle step rate of the arcs, the step of the rectangle's edge</param>
    /// <param name="spread">the upper bound of the random number that sets how far the points are pulled in</param>
    /// <param name="turn">the turn of the whole list (256 to a whole turn)</param>
    /// <param name="width">the shape's width in pixels</param>
    /// <param name="height">the shape's height</param>
    /// <param name="offsetX">the centre's displacement, x</param>
    /// <param name="offsetY">the centre's displacement, y</param>
    /// <param name="mode">for a rectangle, 0 for the edge turned a quarter (the corners are turned and the list is turned back), 1 for the edge as it is; any other value makes no points</param>
    /// <param name="points">where the points go</param>
    /// <param name="room">how many points the list may take</param>
    /// <returns>the number of points made</returns>
    // orig: sub_69CB0 exe 0x5FEC0 matched (shape, step rate, spread, turn, width, height, x offset, y offset, mode, list, room): the corners -(w/2) - ox, -(h/2) - oy, w/2 - ox, h/2 - oy;
    // shape 0 mode 0 turns the two corners by 0x40 about (0, 0), swaps their x, makes the scattered edge (sub_69E31) and takes 0x40 from the turn; mode 1 makes the edge from the corners as
    // they are; shape 1 is the arc 0..0xFF (sub_69F0D), shape 2 the arc from 0x100 - a to a with a = the direction (sub_6A688) from (height / 2, width) to (height, 0), with the
    // width and height exchanged; then the whole list is turned by the turn & 0xFF (sub_6A5FE) and ordered by the distance from the offset (sub_6A462)
    // C: the halves are the truncating division of a signed word by 2; the corners, the turn and the angles are 16-bit words
    // DIVERGENCE: for a shape or a mode outside the cases the original leaves the count unset (a stale register) and still turns and orders that many points; here no points are made
    // DIVERGENCE: the swap of the two corner x values goes through a scratch cell of the data segment (DS:4962 of the overlay's segment) that nothing else reads; here it is a local
    // verified through the power engine's effect visual (PowerEngine.EffectVisualCast): CombatAiPowersFightTests checks the random draws of the arena cast against the original's fight
    public int ShapePoints(byte shape, short stepRate, short spread, short turn, short width, short height, short offsetX, short offsetY, byte mode, Span<OutlinePoint> points, short room)
    {
        var left = (short)(-(width / 2) - offsetX);
        var top = (short)(-(height / 2) - offsetY);
        var right = (short)(width / 2 - offsetX);
        var bottom = (short)(height / 2 - offsetY);
        var count = 0;
        switch (shape)
        {
            case 0:
                if (mode == 0)
                {
                    rotate(0, 0, ref left, ref top, 0x40);
                    rotate(0, 0, ref right, ref bottom, 0x40);
                    (left, right) = (right, left);
                    count = ScatteredEdge(left, top, right, bottom, stepRate, spread, points, room);
                    turn = (short)((turn - 0x40) & 0xFF);
                }
                else if (mode == 1)
                {
                    count = ScatteredEdge(left, top, right, bottom, stepRate, spread, points, room);
                }
                break;
            case 1:
                count = ArcPoints(0, 0xFF, width, height, offsetX, offsetY, stepRate, spread, Room(points, room));
                break;
            case 2:
                var angle = (short)world.Areas.Angle((short)(height / 2), width, height, 0);
                count = ArcPoints((short)(0x100 - angle), angle, height, width, offsetX, offsetY, stepRate, spread, Room(points, room));
                break;
        }
        RotatePoints(0, 0, points, turn, (short)count);
        OrderFromCentre(offsetX, offsetY, points, (short)count);
        return count;
    }

    /// <summary>
    /// The points of the top edge of a rectangle, scattered: they run from the left to the right along the edge at a step that follows the rectangle's height, each pushed along the edge by a
    /// random amount and given a random height scaled down by another.
    /// </summary>
    /// <param name="left">the left x</param>
    /// <param name="top">the top y</param>
    /// <param name="right">the right x (the points stop before it)</param>
    /// <param name="bottom">the bottom y (its difference from the top scales the step)</param>
    /// <param name="stepRate">the step rate, before the scaling by the height</param>
    /// <param name="spread">the upper bound of the random divisor of the height</param>
    /// <param name="points">where the points go</param>
    /// <param name="room">how many points the list may take</param>
    /// <returns>the number of points made</returns>
    // orig: sub_69E31 exe 0x60041 matched (left, top, right, bottom, step rate, spread, list, room): the factor 0x6400 / (bottom - top) and the step rate times it >> 8 (a 32-bit step in 8.8 fixed
    // point) and x counting from left << 8 while its whole part is below right and the list has room; per point the draws rand(0, step >> 8) (the push along the edge), rand(top, bottom) (the height)
    // and rand(0x100, spread) (the divisor), the height is (height << 8) / divisor; the point is (x >> 8 + push, height)
    // C: the factor, the step and x are 32-bit longs (wrapping), the difference of the bottom and the top is a 16-bit word, the divisions truncate; a bottom equal to the top, or a divisor of zero,
    // raises a divide error in the original and throws here; the draws are made in the order above (the original calls the generator for each in the statement order)
    // verified through the power engine's effect visual (PowerEngine.EffectVisualCast): CombatAiPowersFightTests checks the random draws of the arena cast against the original's fight
    public int ScatteredEdge(short left, short top, short right, short bottom, short stepRate, short spread, Span<OutlinePoint> points, short room)
    {
        long step = 0x6400L / (short)(bottom - top);
        var advance = (long)stepRate * step >> 8;
        var position = (long)left << 8;
        int count;
        for (count = 0; !(count >= room || position >> 8 >= right); count++)
        {
            var push = random(0, (short)(advance >> 8));
            var height = random(top, bottom);
            var divisor = random(0x100, spread);
            height = (short)(((long)height << 8) / (short)divisor);
            points[count] = new OutlinePoint((short)((position >> 8) + push), (short)height);
            position += advance;
        }
        return count;
    }

    /// <summary>
    /// The points of a ring: an arc of an ellipse at even steps (the angle table's points scaled to the radii), each turned about the origin and moved by an offset.
    /// </summary>
    /// <param name="first">the angle the arc starts at (256 to a whole turn)</param>
    /// <param name="last">the angle it ends at</param>
    /// <param name="turn">the turn of each point (256 to a whole turn)</param>
    /// <param name="width">the ellipse's x radius scale (the original passes the full width)</param>
    /// <param name="height">the y radius scale</param>
    /// <param name="offsetX">added to each point's x</param>
    /// <param name="offsetY">added to each point's y</param>
    /// <param name="spacing">the spacing in pixels of the points along the ring</param>
    /// <param name="points">where the points go</param>
    /// <param name="room">how many points the list may take</param>
    /// <returns>the number of points made</returns>
    // orig: sub_6A336 exe 0x60546 matched (first, last, turn, width, height, x offset, y offset, spacing, list, room): the span is ((last - first) & 0xFF) + 1; the mean size (width + height + 1) / 2
    // times 0x324 >> 8 is the ring's length, divided by the spacing (rounded: (length + spacing / 2) / spacing) gives the points per whole turn, whose reciprocal 0x10000 / n is the angle step in
    // 8.8 fixed point; the count of points is n * span >> 8; each point k is the table entry at (k * step >> 8) + first & 0xFF, put on the ellipse (sub_6A8A6), turned about (0, 0) by the turn
    // (sub_6A55A) and moved by the offsets
    // C: the mean size and the length are 16-bit words, the count of points and the step are computed in 32 bits and stored in words; a zero spacing or a zero number of points per turn raises
    // a divide error in the original and throws here
    // DIVERGENCE: a negative room runs the original on past the list (the counter wraps); here no points are made
    // verified against the original's captured calls: Recorded-entry batch 15 (WorldBatch15ReplayTests)
    public int RingPoints(short first, short last, short turn, short width, short height, short offsetX, short offsetY, short spacing, Span<OutlinePoint> points, short room)
    {
        var span = (short)(((last - first) & 0xFF) + 1);
        var mean = (short)((short)(width + height + 1) / 2);
        var length = (short)((mean * 0x324) >> 8);
        var perTurn = (short)((short)(length + (short)(spacing / 2)) / spacing);
        var step = 0x10000 / perTurn;
        var scaled = (int)span << 8;
        var remaining = (short)((perTurn * (scaled / 0x100)) >> 8);
        var geometry = new EffectGeometry(world);
        var table = world.Areas.AngleTable;
        var made = 0;
        while (!(remaining == 0 || room <= 0))
        {
            var index = (short)((short)((made * step) >> 8) + first) & 0xFF;
            var (x, y) = geometry.EllipsePoint(table[index].X, table[index].Y, width, height);
            rotate(0, 0, ref x, ref y, turn);
            points[made] = new OutlinePoint((short)(x + offsetX), (short)(y + offsetY));
            made++;
            remaining--;
            room--;
        }
        return made;
    }

    /// <summary>The ring over the whole turn: the points of <see cref="RingPoints"/> from angle 0 to 255.</summary>
    // orig: sub_6A30B exe 0x6051B matched (turn, width, height, x offset, y offset, spacing, list, room): sub_6A336 with the first and last angles in one long, 0xFF0000 (first 0, last 0xFF)
    // verified against the original's captured calls: Recorded-entry batch 15 (WorldBatch15ReplayTests)
    public int FullRingPoints(short turn, short width, short height, short offsetX, short offsetY, short spacing, Span<OutlinePoint> points, short room) =>
        RingPoints(0, 0xFF, turn, width, height, offsetX, offsetY, spacing, points, room);

    /// <summary>Orders the first <paramref name="count"/> points of a list by their pixel distance from a centre, nearest first (a binary insertion sort).</summary>
    /// <param name="centreX">the centre's x</param>
    /// <param name="centreY">the centre's y</param>
    /// <param name="points">the list</param>
    /// <param name="count">how many points are ordered</param>
    // orig: sub_6A462 exe 0x60672 matched (centre x, centre y, list, count): for each point from the second, its distance (sub_2CE86, AreaCollectors.PixelDistance) is searched among the ordered
    // ones before it by bisection (an ordered point is below it when its distance is less; the point goes in front of those at the same distance, which so end up in reverse order), and the points from the found place are
    // moved up one (sub_2576C, a move that tolerates overlap) to take it
    // C: the bisection works on 16-bit words; a list of one point or fewer is left alone
    // verified through the power engine's effect visual (PowerEngine.EffectVisualCast): CombatAiPowersFightTests checks the random draws of the arena cast against the original's fight
    public void OrderFromCentre(short centreX, short centreY, Span<OutlinePoint> points, short count)
    {
        if (count <= 1)
        {
            return;
        }
        for (var next = 1; next < count; next++)
        {
            var point = points[next];
            var distance = world.Areas.PixelDistance(centreX, centreY, point.X, point.Y);
            var low = 0;
            var high = next;
            int middle;
            do
            {
                middle = (low + high) / 2;
                if (world.Areas.PixelDistance(centreX, centreY, points[middle].X, points[middle].Y) < distance)
                {
                    if (low == middle)
                    {
                        low++;
                        middle = low;
                        continue;
                    }
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }
            while (low != high);
            if (middle != next)
            {
                points.Slice(middle, next - middle).CopyTo(points.Slice(middle + 1, next - middle));
                points[middle] = point;
            }
        }
    }

    private static Span<OutlinePoint> Room(Span<OutlinePoint> points, short room) => points[..Math.Clamp((int)room, 0, points.Length)];
}
