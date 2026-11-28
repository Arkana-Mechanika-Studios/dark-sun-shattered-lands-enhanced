using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

// The cells that mark the area of a power while it is aimed (part "ptarget"): sub_8CAAD; the drawing of the markers is the host's.
// orig: overlay 195: sub_8CAAD exe 0x8527D (mechanical asm); tests: AreaMarkersTests
public sealed partial class PowerEngine
{
    private const int NoMarkerKind = 0xFF;
    private const int MarkerRectangle = 0;
    private const int MarkerRing = 1;
    private const int MarkerSector = 2;

    /// <summary>
    /// Makes the points that mark the area a power would cover: the outline of the shape of its effect visual, or a ring for a power without one, moved so
    /// that they are relative to the point the caller aims at.
    /// </summary>
    /// <param name="descriptor">the descriptor index, -1 for none</param>
    /// <param name="source">the caster</param>
    /// <param name="x1">the first point's x in pixels</param>
    /// <param name="y1">the first point's y</param>
    /// <param name="x2">the second point's x (the power's end for a two-point power)</param>
    /// <param name="y2">the second point's y</param>
    /// <param name="spacing">the distance in pixels between two points</param>
    /// <param name="list">where the points go</param>
    /// <param name="room">how many points the list may take (at most its length)</param>
    /// <returns>how many points were made; 0 for none, a power that aims at a creature or the caster, or a shape the outlines do not draw</returns>
    // orig: sub_8CAAD exe 0x8527D (descriptor, source, x1, y1, x2, y2, spacing, list, room): the kinds 7, 8, 3, 4, 5 (descriptor byte +12) and -1 give 0; sub_8C9B3
    // (DescriptorLevel, then AreaGeometry) gives the size, the centre and the turn and sub_8C293 (AreaOffsets) the width, length and offsets; a descriptor without an
    // effect visual (byte +23 of 0xFF) draws the whole ring (41FF:0025, FullRingPoints) when its reach at level 1 (sub_8C76F, Targeting.ReachOf) is not 0, else
    // nothing; otherwise the shape (row byte 5 bits 2..3) draws a rectangle outline (0, 41FF:0034), the whole ring (1) or an arc (2): the angle of the line
    // (0, 0) to (length / 2, -width) by 41FF:004D (AreaCollectors.Angle) gives two angles 256 - a + turn and a + turn (& 0xFF), the ring of the first to the second
    // with the turn 0 and the width for both sizes (41FF:002A, RingPoints) and, from the room left, a straight edge of half the width at each angle (41FF:002F,
    // EdgePoints); then, when the first point is not the centre, every point is moved by the first point less the centre
    // C: the sizes are signed words, half of one truncates toward zero, the angles and the moves wrap in 16 bits; each call takes the room the earlier ones left
    // DIVERGENCE: the original returns, for the fourth shape (row byte 5 bits 2..3 equal to 3), the count register it never set (the caller's); here 0
    // DIVERGENCE: the original trusts its room to fit the buffer; here the room is cut to the list's length
    internal int AreaMarkers(short descriptor, short source, short x1, short y1, short x2, short y2, short spacing, Span<OutlinePoint> list, short room)
    {
        if (descriptor == -1)
        {
            return 0;
        }
        var record = World.PowerTable!.Record(descriptor);
        if (record[0x0C] is 7 or 8 or 3 or 4 or 5)
        {
            return 0;
        }
        var level = DescriptorLevel(source, descriptor);
        var size = AreaGeometry(descriptor, level, source, x1, y1, x2, y2, out var centreX, out var centreY, out var angle);
        var (width, length, offsetX, offsetY) = AreaOffsets(descriptor, size);
        var turn = (short)angle;
        var room1 = Math.Clamp((int)room, 0, list.Length);
        int count;
        if (record[0x17] == NoMarkerKind)
        {
            count = World.Targeting.ReachOf(descriptor, 1) != 0
                ? Outlines.FullRingPoints(turn, width, length, offsetX, offsetY, spacing, list, (short)room1)
                : 0;
        }
        else
        {
            var row = EffectVisualRow((sbyte)record[0x17]);
            switch (row[5] >> 2 & 3)
            {
                case MarkerRectangle:
                    count = Outlines.RectangleOutline(turn, width, length, offsetX, offsetY, spacing, list[..room1]);
                    break;
                case MarkerRing:
                    count = Outlines.FullRingPoints(turn, width, length, offsetX, offsetY, spacing, list, (short)room1);
                    break;
                case MarkerSector:
                    count = SectorMarkers(turn, width, length, offsetX, offsetY, spacing, list, room1);
                    break;
                default:
                    count = 0;
                    break;
            }
        }
        if (x1 != centreX || y1 != centreY)
        {
            var moveX = (short)(x1 - centreX);
            var moveY = (short)(y1 - centreY);
            for (var index = 0; index < count; index++)
            {
                list[index] = new OutlinePoint((short)(list[index].X - moveX), (short)(list[index].Y - moveY));
            }
        }
        return count;
    }

    // the arc of a sector: the ring between the two angles that bound it, then the straight edge at each of them
    private int SectorMarkers(short turn, short width, short length, short offsetX, short offsetY, short spacing, Span<OutlinePoint> list, int room)
    {
        var angle = World.Areas.Angle(0, 0, (short)(length / 2), (short)-width);
        var first = (short)(0x100 - angle + turn & 0xFF);
        var last = (short)(angle + turn & 0xFF);
        var count = Outlines.RingPoints(first, last, 0, width, width, offsetX, offsetY, spacing, list, (short)room);
        var edge = Outlines.EdgePoints(first, (short)(width / 2), 0, 0, 0, spacing, list[count..room]);
        count += edge;
        return count + Outlines.EdgePoints(last, (short)(width / 2), 0, 0, 0, spacing, list[count..room]);
    }
}
