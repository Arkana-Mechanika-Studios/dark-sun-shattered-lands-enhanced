using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

// The target list of an area power: sub_8BF00 with its geometry and collectors (part "pcast").
// orig: sub_6A7EA exe 0x609FA (mapped by the gap audit: this reproduces it)
public sealed partial class PowerEngine
{
    private const int ListLimit = 0x40;
    private const int Handles = ObjectStore.SearchedHandles;

    /// <summary>The creatures (or, for the follow-up pass, the visible effect objects) a power at a point affects, nearest first.</summary>
    /// <param name="source">the caster</param>
    /// <param name="descriptor">the descriptor index</param>
    /// <param name="x">the point's x in pixels (the coordinate pair the cast was given)</param>
    /// <param name="y">the point's y in pixels</param>
    /// <param name="mask">the allegiance mask (sub_8CA43)</param>
    /// <param name="followUp">the second pass: the visible objects of the area instead of the creatures</param>
    // orig: sub_8BF00 exe 0x846D0 (mechanical asm; caster, descriptor, x, y, mask byte, near list buffer, flag): the geometry of the area (sub_8C9B3 ->
    // sub_8C82D) gives its size and the point; sub_8C293 the offsets of the descriptor's effect visual row; the shape (row byte 5 bits 2..3) picks a
    // rotated rectangle (0), a ring (1) or a sector (2); a descriptor without an effect visual is a ring at the point cut to its nearest creature;
    // sub_8C1DA drops the entries sub_82C87 refuses
    // C: the filter's removal skips the entry that follows a removed one (the loop counter still steps)
    internal List<int> TargetList(short source, short descriptor, short x, short y, byte mask, bool followUp)
    {
        var table = World.PowerTable ?? throw new Scripting.ScriptUnsupportedException("The power descriptor table is not loaded.");
        var record = table.Record(descriptor);
        var originalX = x;
        var originalY = y;
        var level = DescriptorLevel(source, descriptor);
        var size = AreaGeometry(descriptor, level, source, x, y, x, y, out var pointX, out var pointY, out var angle);
        (x, y) = (pointX, pointY);
        var list = new List<(int Handle, int Distance)>();
        var selector = (sbyte)record[0x17];
        if (selector == -1)
        {
            var found = followUp ? VisibleRing(descriptor, x, y, size / 2, list) : Ring(x, y, size / 2, mask, list);
            if (found > 1)
            {
                list.RemoveRange(1, list.Count - 1);
            }
            return Filter(source, list, descriptor);
        }
        var row = EffectVisualRow(selector);
        var (width, length, offsetX, offsetY) = AreaOffsets(descriptor, size);
        var shape = (AreaShape)(row[5] >> 2 & 3);
        switch (shape)
        {
            case AreaShape.Rectangle:
                {
                    var half = (short)(length / 2);
                    (short X, short Y) first = (x, (short)(y - half)), second = (x, (short)(y + half - offsetY));
                    RotatePoint(x, y, ref first.X, ref first.Y, angle);
                    RotatePoint(x, y, ref second.X, ref second.Y, angle);
                    if (followUp)
                    {
                        VisibleRectangle(descriptor, first.X, first.Y, second.X, second.Y, length, list);
                    }
                    else
                    {
                        RotatedRectangle(first.X, first.Y, second.X, second.Y, width, 0, true, mask, list);
                    }
                    break;
                }
            case AreaShape.Ring:
                {
                    var (cx, cy) = ((short)(x + offsetX), (short)(y + offsetY));
                    _ = followUp ? VisibleRing(descriptor, cx, cy, size / 2, list) : Ring(cx, cy, size / 2, mask, list);
                    break;
                }
            case AreaShape.Sector:
                {
                    var spread = World.Areas.Angle(0, 0, (short)(length / 2), (short)-width);
                    var (px, py) = World.Actors.CachedPosition(source);
                    var facing = World.Areas.Angle((short)px, (short)py, originalX, originalY);
                    var (cx, cy) = ((short)(x + offsetX), (short)(y + offsetY));
                    var from = (facing - spread) & 0xFF;
                    var to = (facing + spread) & 0xFF;
                    if (followUp)
                    {
                        VisibleSector(descriptor, cx, cy, size / 2, from, to, list);
                    }
                    else
                    {
                        list.AddRange(World.Areas.Sector(cx, cy, size / 2, from, to, mask, true, source));
                    }
                    break;
                }
        }
        return Filter(source, list, descriptor);
    }

    // orig: sub_8C9B3 exe 0x85183: the caster's level for the descriptor (the spell level below 138, discipline 12 below 172, else 6)
    private byte DescriptorLevel(short source, short descriptor) =>
        descriptor is >= 0 and < FirstPsionicDescriptor ? (byte)World.PowerTable!.Level(source, descriptor)
        : descriptor is >= FirstPsionicDescriptor and < FirstDirectDescriptor ? (byte)CombatStats.ClassLevel(World.Objects, source, PsionicDiscipline)
        : (byte)6;

    /// <summary>The size of an area and the point it is centred on.</summary>
    // orig: sub_8C82D exe 0x84FFD (descriptor, level, the caster's pixel, two points, three outputs): the outputs start as the first point and 0; a
    // descriptor of -1 gives 0; with the first point on the caster's the caster's y is one less; kind 2 (two points) measures them, centres between
    // them and turns by the row's byte 6 high nibble * 16; the other kinds take the reach (sub_8C76F) with the direction to the first point, kind 6
    // moving the point 4 along it from the caster, kind 7 centring on the caster; a size below 1 is 1
    // UNCERTAIN: a descriptor without an effect visual reads the 18 bytes before the table; a zero row stands for them
    private int AreaGeometry(short descriptor, byte level, short source, short x1, short y1, short x2, short y2, out short outX, out short outY,
        out int angle)
    {
        outX = x1;
        outY = y1;
        angle = 0;
        if (descriptor == -1)
        {
            return 0;
        }
        var record = World.PowerTable!.Record(descriptor);
        var selector = (sbyte)record[0x17];
        var row = selector == -1 ? new byte[18] : EffectVisualRow(selector);
        var (px, py) = World.Actors.CachedPosition(source);
        short sourceX = (short)px, sourceY = (short)py;
        if (sourceX == x1 && sourceY == y1)
        {
            sourceY--;
        }
        var turn = (row[6] >> 4 & 0xF) << 4;
        int size;
        if ((PowerTargetKind)record[PowerDescriptor.TargetKindOffset] == PowerTargetKind.TwoPoints)
        {
            size = World.Areas.PixelDistance(x1, y1, x2, y2);
            angle = (short)(World.Areas.Angle(x1, y1, x2, y2) + turn) & 0xFF;
            outX = (short)((short)(x1 + x2) / 2);
            outY = (short)((short)(y1 + y2) / 2);
        }
        else
        {
            size = World.Targeting.ReachOf(descriptor, level);
            angle = (short)(World.Areas.Angle(sourceX, sourceY, x1, y1) + turn) & 0xFF;
            if ((PowerTargetKind)record[PowerDescriptor.TargetKindOffset] == PowerTargetKind.PointBesideCaster)
            {
                // orig: the scaler sub_6A7EA exe 0x609FA called with the direction and the radius 4
                AngleVector((short)World.Areas.Angle(sourceX, sourceY, x1, y1), 4, out var stepX, out var stepY);
                outX = (short)(sourceX + stepX);
                outY = (short)(sourceY + stepY);
            }
            else if ((PowerTargetKind)record[PowerDescriptor.TargetKindOffset] == PowerTargetKind.Caster)
            {
                outX = x1;
                outY = sourceY;
            }
        }
        return (short)size < 1 ? 1 : (short)size;
    }

    /// <summary>The width, length and offsets of an area from its size and the effect visual row.</summary>
    // orig: sub_8C293 exe 0x84A63 (descriptor, size, four outputs): a descriptor without an effect visual gives (size, size, 0, 0); else from the row's
    // signed bytes 7 and 8 and their direction bits (byte 9 bits 4..5 and 6..7, each less one): the first scale comes from byte 7 when it is not
    // negative, else from byte 8
    // C: 16 / 32-bit arithmetic as the original's; a zero divisor faults
    private (short Width, short Length, short OffsetX, short OffsetY) AreaOffsets(short descriptor, int size)
    {
        var record = World.PowerTable!.Record(descriptor);
        if (descriptor == -1 || record[0x17] == 0xFF)
        {
            return ((short)size, (short)size, 0, 0);
        }
        var row = EffectVisualRow((sbyte)record[0x17]);
        int r7 = (sbyte)row[7], r8 = (sbyte)row[8];
        var offsetX = (short)(Math.Abs(r7) * ((row[9] >> 4 & 3) - 1));
        var offsetY = (short)(Math.Abs(r8) * ((row[9] >> 6 & 3) - 1));
        short width, length;
        int scale = 0;
        if (r7 >= 0)
        {
            scale = ((short)size << 8) / Math.Abs(r7);
            width = (short)size;
            offsetX = (short)((offsetX * scale >> 8) / 2);
        }
        else
        {
            scale = ((short)size << 8) / Math.Abs(r8);
            width = (short)-r7;
            offsetX = (short)(Math.Abs((int)offsetX) / 2);
        }
        if (r8 >= 0)
        {
            length = (short)(r8 * scale >> 8);
            offsetY = (short)((offsetY * scale >> 8) / 2);
        }
        else
        {
            length = (short)-r8;
            offsetY = (short)(Math.Abs((int)offsetY) / 2);
        }
        return (width, length, offsetX, offsetY);
    }

    // orig: the ring collector sub_640AC (AreaCollectors.Ring) with sight
    private int Ring(short x, short y, int radius, byte mask, List<(int Handle, int Distance)> list)
    {
        list.AddRange(World.Areas.Ring(x, y, radius, mask, true));
        return list.Count;
    }

    /// <summary>The vector of a direction and a radius: the angle table's entry scaled by the radius.</summary>
    /// <param name="angle">the direction (an index of the angle table)</param>
    /// <param name="radius">the radius, in the scale where 0x100 is one</param>
    /// <returns>the y component, which the original also leaves in AX</returns>
    // orig: sub_6A7EA exe 0x609FA (angle, radius, far x, far y; the angle-vector scaler, not the area-geometry dispatcher): v = (radius << 8) / 0x100 as a long; x = table x * v >> 8
    // and y = table y * v >> 8, each stored as a word through its far pointer; AX is the y word (recorded entry states 00..03)
    // C: the angle indexes the 256-entry table through its low byte
    internal short AngleVector(short angle, short radius, out short x, out short y)
    {
        var scale = ((long)radius << 8) / 0x100;
        var entry = World.Areas.AngleTable[angle & 0xFF];
        x = (short)((long)entry.X * scale >> 8);
        y = (short)((long)entry.Y * scale >> 8);
        return y;
    }

    /// <summary>Turns a point about a centre.</summary>
    // orig: sub_6A55A exe 0x6076A (41FF:0048; centre x, centre y, near point x, near point y, angle): the point's offset from the centre has the angle
    // and the distance of sub_6A688 and sub_2CE86, and is set again at the angle plus the turn (modulo 256) from the angle table; 16-bit arithmetic
    internal void RotatePoint(short cx, short cy, ref short px, ref short py, int turn)
    {
        px = (short)(px - cx);
        py = (short)(py - cy);
        var angle = World.Areas.Angle(0, 0, px, py);
        var distance = (short)World.Areas.PixelDistance(0, 0, px, py);
        var index = (angle + turn) & 0xFF;
        var entry = World.Areas.AngleTable[index];
        px = (short)((long)entry.X * distance >> 8);
        py = (short)((long)entry.Y * distance >> 8);
        px = (short)(px + cx);
        py = (short)(py + cy);
    }

    /// <summary>The creatures inside a rectangle turned to a line.</summary>
    // orig: sub_63D79 exe 0x59759 (41BE:00CF; first end, second end, width, a flag, sight, mask, list; mechanical asm): the angle of the line turns the
    // ends and each creature's position about the middle by its negation; a creature is inside when the turned point lies between the ends' y values and
    // within half the width of the first end's x; its distance is the larger offset from the middle. A creature outside counts too when the flag is set
    // and a turned end is within half the width of its (unturned) position; sight is the tile line from the middle
    // C: the ends are turned in place and the unturned positions mix with the turned ends in the flag's test, as in the original
    private void RotatedRectangle(short x1, short y1, short x2, short y2, int width, int flag, bool sight, byte mask, List<(int Handle, int Distance)> list) =>
        RotatedRectangle(ref x1, ref y1, ref x2, ref y2, width, flag, sight, mask, list);

    /// <summary>The same with the ends as the caller's own cells: the original turns its argument words in place (the cells at BP+6..BP+0C), which the entry-state replay compares.</summary>
    // orig: sub_63D79 exe 0x59759 (see above); the two calls of sub_6A55A (41FF:0048) take the addresses of the argument words [bp+6], [bp+8] and [bp+0A], [bp+0C]
    internal void RotatedRectangle(ref short x1, ref short y1, ref short x2, ref short y2, int width, int flag, bool sight, byte mask, List<(int Handle, int Distance)> list)
    {
        var centreX = (short)((short)(x1 + x2) / 2);
        var centreY = (short)((short)(y1 + y2) / 2);
        var angle = World.Areas.Angle(x2, y2, x1, y1);
        var half = (short)(width / 2);
        RotatePoint(centreX, centreY, ref x1, ref y1, -angle);
        RotatePoint(centreX, centreY, ref x2, ref y2, -angle);
        for (var handle = 0; handle < Handles; handle++)
        {
            var (kind, index) = World.Objects.Entry(handle);
            if (kind != ObjectKind.Combatant)
            {
                continue;
            }
            if ((mask & (sbyte)World.CombatRecords.Combatant(index)[CombatRecords.Allegiance]) <= 0)
            {
                continue;
            }
            var (cachedX, cachedY) = World.Actors.CachedPosition(handle);
            short rx = (short)cachedX, ry = (short)cachedY;
            RotatePoint(centreX, centreY, ref rx, ref ry, -angle);
            int distance;
            if (ry >= y1 && ry <= y2 && x1 - half <= rx && x1 + half >= rx)
            {
                distance = Math.Max(Math.Abs((short)(centreY - ry)), Math.Abs((short)(centreX - rx)));
            }
            else
            {
                if (flag == 0)
                {
                    continue;
                }
                distance = World.Areas.PixelDistance(x1, y1, (short)cachedX, (short)cachedY);
                if (distance > half)
                {
                    distance = World.Areas.PixelDistance(x2, y2, (short)cachedX, (short)cachedY);
                    if (distance > half)
                    {
                        continue;
                    }
                }
            }
            if (sight && World.Obstructed(centreX / 16, centreY / 16, (short)cachedX >> 4, (short)cachedY >> 4))
            {
                continue;
            }
            CombatEntry.Insert(list, handle, distance);
        }
    }

    // the visible effect objects of an area (the follow-up pass): the original's records of DS:6690, nine at most 64 of them
    private bool VisibleObjectFits(IReadOnlyList<(int Handle, int Distance)> list, int owner, bool damageBit, out short objectX, out short objectY,
        ReadOnlySpan<byte> record)
    {
        objectX = BinaryPrimitives.ReadInt16LittleEndian(record);
        objectY = BinaryPrimitives.ReadInt16LittleEndian(record[2..]);
        if (owner < 0)
        {
            return false;
        }
        var kind = World.Actors.RecordBytes(owner)[14];
        if (kind == 0)
        {
            return false;
        }
        if (damageBit && ((EffectVisualRow(kind)[2] >> 6) & 1) == 0)
        {
            return false;
        }
        return !list.Any(e => e.Handle == owner);
    }

    // orig: sub_7FECC exe 0x7777C (428F:00E3): the visible objects within a radius of a point
    private int VisibleRing(short descriptor, short x, short y, int radius, List<(int Handle, int Distance)> list)
    {
        var damageBit = (BinaryPrimitives.ReadInt16LittleEndian(World.PowerTable!.Record(descriptor)[0x1A..]) & 2) != 0;
        return CollectVisible(damageBit, list, (objectX, objectY) => World.Areas.PixelDistance(x, y, objectX, objectY) <= radius);
    }

    // orig: sub_7FB98 exe 0x77448 (428F:00D4): the visible objects of a sector
    internal int VisibleSector(short descriptor, short x, short y, int radius, int from, int to, List<(int Handle, int Distance)> list)
    {
        var damageBit = (BinaryPrimitives.ReadInt16LittleEndian(World.PowerTable!.Record(descriptor)[0x1A..]) & 2) != 0;
        var width = (to - from) & 0xFF;
        return CollectVisible(damageBit, list, (objectX, objectY) =>
            World.Areas.PixelDistance(x, y, objectX, objectY) <= radius && ((World.Areas.Angle(x, y, objectX, objectY) - from) & 0xFF) <= width);
    }

    // orig: sub_7FCB5 exe 0x77565 (428F:00D9): the visible objects of a column
    internal int VisibleRectangle(short descriptor, short x1, short y1, short x2, short y2, int length, List<(int Handle, int Distance)> list)
    {
        var damageBit = (BinaryPrimitives.ReadInt16LittleEndian(World.PowerTable!.Record(descriptor)[0x1A..]) & 2) != 0;
        short centre = x1, low = y1, high = y2;
        if (y1 > y2)
        {
            (low, high, centre) = (y2, y1, x2);
        }
        var half = (short)(length / 2);
        return CollectVisible(damageBit, list, (objectX, objectY) => objectY >= low && objectY <= high && objectX >= centre - half && objectX <= centre + half);
    }

    private int CollectVisible(bool damageBit, List<(int Handle, int Distance)> list, Func<short, short, bool> inside)
    {
        var visible = World.Resolver.Visible;
        for (var i = 0; i < visible.Count && list.Count < ListLimit; i++)
        {
            var record = visible.Records.Slice(i * VisibleObjects.RecordSize, VisibleObjects.RecordSize);
            var owner = BinaryPrimitives.ReadInt16LittleEndian(record[6..]);
            if (VisibleObjectFits(list, owner, damageBit, out var objectX, out var objectY, record) && inside(objectX, objectY))
            {
                list.Add((owner, 0));
            }
        }
        return list.Count;
    }

    /// <summary>Drops the creatures the relation test refuses; returns the handles.</summary>
    // orig: sub_8C1DA exe 0x849AA (caster, list, count, descriptor): sub_82C87(entry, caster, descriptor) zero removes the entry (the later ones move
    // down) and the counter steps on regardless
    private List<int> Filter(short source, List<(int Handle, int Distance)> list, short descriptor)
    {
        var count = (byte)list.Count;
        var step = 0;
        while (count > step)
        {
            if (!Related(list[step].Handle, source, descriptor))
            {
                list.RemoveAt(step);
                count--;
            }
            step++;
        }
        return [.. list.Select(e => e.Handle)];
    }

    // orig: sub_82C87 exe 0x7A897, the gates' relation rule (PowerEngine.Eligibility.cs)
    private bool Related(int target, int source, int descriptor) => TargetKindAllows((short)target, (short)source, (short)descriptor);
}
