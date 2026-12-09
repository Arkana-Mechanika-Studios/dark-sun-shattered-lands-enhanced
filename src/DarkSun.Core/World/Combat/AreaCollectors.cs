using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Combat;

/// <summary>
/// The area collectors the targeting and the effects engine use: the creatures of an area, nearest first, as (handle, distance) pairs.
/// </summary>
/// <remarks>
/// The creatures are the combatants of handles 0..319 whose allegiance shares a bit with the mask; positions are the actors' cached
/// pixel positions; the distance is the original's pixel distance (<see cref="PixelDistance"/>). A line-of-sight test, when asked for,
/// runs between the area's centre tile and the creature's tile.
/// </remarks>
// orig: sub_640AC exe 0x59A8C (a ring around a point), sub_63C62 exe 0x59642 (a sector), sub_63F89 exe 0x59969 (a rectangle), the pixel distance
// sub_2CE86 exe 0x22286 and the angle sub_6A688 exe 0x60898 (all mechanical asm read by hand); tests: AreaCollectorTests
// orig: sub_6A63D exe 0x6084D (mapped by the gap audit: this reproduces it)
public sealed class AreaCollectors(GameWorld world)
{
    private const int Handles = ObjectStore.SearchedHandles;
    private const int Scaled = 0x7F;

    /// <summary>The angle table: 256 entries of (x, y) pairs, read from the game's VECT chunk 1 of RESOURCE.GFF (<see cref="ReadAngleTable"/>).</summary>
    // orig: sub_6A63D exe 0x60A4D (matched) reads the chunk 'VECT'/1 once into the table the angle search (sub_6A688) and the point mover (sub_6A55A) use
    // orig: sub_6A930 exe 0x60B40 (matched, ovl_163) is the start-up wrapper that calls sub_6A63D (the once-guard DS:0890 is set before the read); its callers are the power engine's
    // start-up sub_7F824 and the area and cast code (15 call sites)
    // DIVERGENCE: nothing calls the wrapper; a host reads the chunk once when it builds the world (Persistence.GameSetup.Load), so the guard word has no cell
    // DIVERGENCE: until a host reads the chunk the table is computed as (round(256 sin a), -round(256 cos a)), a = index / 256 turns, which the
    // angle search's comparisons imply; the game's own is slightly different (floored)
    public IReadOnlyList<(short X, short Y)> AngleTable { get; set; } = Computed;

    /// <summary>Reads the table out of the chunk's 1,024 bytes: 256 pairs of little-endian words.</summary>
    public static (short X, short Y)[] ReadAngleTable(ReadOnlySpan<byte> chunk)
    {
        if (chunk.Length < 1024)
        {
            throw new ArgumentException("The VECT chunk holds 256 pairs of words.", nameof(chunk));
        }
        var table = new (short X, short Y)[256];
        for (var k = 0; k < table.Length; k++)
        {
            table[k] = (System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(chunk[(4 * k)..]),
                System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(chunk[(4 * k + 2)..]));
        }
        return table;
    }

    private static readonly (short X, short Y)[] Computed = [.. Enumerable.Range(0, 256).Select(k =>
    {
        var a = k * 2 * Math.PI / 256;
        return ((short)Math.Round(256 * Math.Sin(a)), (short)Math.Round(-256 * Math.Cos(a)));
    })];

    /// <summary>The distance between two pixel points: the integer distance, with deltas over 127 scaled down and the result scaled back up.</summary>
    // orig: sub_2CE86 exe 0x22286: |dx| and |dy| as words; when either is over 0x7F the larger becomes 0x7F and the smaller is scaled by
    // 0x7F00 / larger >> 8, the distance of (0, 0)-(larger, smaller) is multiplied by (larger << 8) / 0x7F >> 8
    // C: the scale factors are 32-bit; the products are shifted right arithmetically
    public int PixelDistance(int x1, int y1, int x2, int y2)
    {
        int dx = Math.Abs((short)(x2 - x1)), dy = Math.Abs((short)(y2 - y1));
        long back = 0;
        if (dx > Scaled || dy > Scaled)
        {
            if (dy > dx)
            {
                (dx, dy) = (dy, dx);
            }
            var scale = 0x7F00 / dx;
            back = (dx << 8) / Scaled;
            dx = Scaled;
            dy = (short)(dy * scale >> 8);
        }
        int distance = (short)GameWorld.Distance(0, 0, dx, dy, world.DistanceCells);
        return back != 0 ? (short)(distance * back >> 8) : distance;
    }

    /// <summary>The direction from one pixel point to another: 0 is up, 64 right, 128 down, 192 left (clockwise, 256 to the turn).</summary>
    // orig: sub_6A688 exe 0x60898: the unit direction (65536 / distance, times the deltas, >> 8, in words) is searched in the angle table by
    // quadrant; no distance gives 0
    public int Angle(int x1, int y1, int x2, int y2)
    {
        var distance = (short)PixelDistance(x1, y1, x2, y2);
        if (distance == 0)
        {
            return 0;
        }
        var scale = 0x10000 / distance;
        var x = (short)(((short)(x2 - x1) * scale) >> 8);
        var y = (short)(((short)(y2 - y1) * scale) >> 8);
        var table = AngleTable;
        // DIVERGENCE: the search stops at the table's last entry; the original reads past it
        int Scan(int start, Func<(short X, short Y), bool> goOn)
        {
            var k = start;
            while (k < table.Count - 1 && goOn(table[k]))
            {
                k++;
            }
            return k;
        }
        if (x >= 0)
        {
            if (y < 0)
            {
                return -y > x ? Scan(0, e => e.X < x) : Scan(0x20, e => e.Y < y);
            }
            return y < x ? Scan(0x40, e => e.Y < y) : Scan(0x60, e => e.X > x);
        }
        if (y >= 0)
        {
            return -x < y ? Scan(0x80, e => e.X > x) : Scan(0xA0, e => e.Y > y);
        }
        return -y < -x ? Scan(0xC0, e => e.Y > y) : Scan(0xE0, e => e.X < x);
    }

    /// <summary>The creatures within a radius of a pixel point, optionally in sight of it, by distance.</summary>
    /// <param name="mask">the allegiance bits a creature must share (the byte at +29 of its combat record, as a signed byte)</param>
    // orig: sub_640AC exe 0x59A8C (args: x, y, radius, mask, sight, buffer): handles 0..0x13F of catalog kind 2; skip those the mask does not hit
    // ((mask & allegiance) > 0 as ints) or beyond the radius; with sight, sub_18A24 from the point's tile (the point / 16, signed) to the creature's tile
    public List<(int Handle, int Distance)> Ring(int x, int y, int radius, int mask, bool sight)
    {
        var found = new List<(int Handle, int Distance)>();
        for (var handle = 0; handle < Handles; handle++)
        {
            if (!Hits(handle, mask))
            {
                continue;
            }
            var (ax, ay) = world.Actors.CachedPosition(handle);
            var distance = PixelDistance(x, y, ax, ay);
            if (distance > radius || (sight && world.Obstructed(x / 16, y / 16, ax >> RegionGrid.TileShift, ay >> RegionGrid.TileShift)))
            {
                continue;
            }
            Insert(found, handle, distance);
        }
        return found;
    }

    /// <summary>The creatures within a radius of a point whose direction from it lies in a sector, by distance.</summary>
    /// <param name="from">the first direction of the sector (0..255)</param>
    /// <param name="to">the last direction</param>
    /// <param name="skip">a handle left out (the caster), 0x270F for none</param>
    // orig: sub_63C62 exe 0x59642 (args: x, y, radius, from, to, mask, sight, buffer, skip): the sector's width is (to - from) & 0xFF; a creature
    // is in it when (direction - from) & 0xFF is not above that width
    public List<(int Handle, int Distance)> Sector(int x, int y, int radius, int from, int to, int mask, bool sight, int skip)
    {
        var found = new List<(int Handle, int Distance)>();
        var width = (to - from) & 0xFF;
        for (var handle = 0; handle < Handles; handle++)
        {
            if (handle == skip || !Hits(handle, mask))
            {
                continue;
            }
            var (ax, ay) = world.Actors.CachedPosition(handle);
            var distance = PixelDistance(x, y, ax, ay);
            if (distance > radius || ((Angle(x, y, ax, ay) - from) & 0xFF) > width
                || (sight && world.Obstructed(x / 16, y / 16, ax >> RegionGrid.TileShift, ay >> RegionGrid.TileShift)))
            {
                continue;
            }
            Insert(found, handle, distance);
        }
        return found;
    }

    /// <summary>The creatures inside a rectangle of pixels, in sight of its centre, by distance from the centre.</summary>
    // orig: sub_63F89 exe 0x59969 (args: x1, y1, x2, y2, sight, mask, buffer)
    public List<(int Handle, int Distance)> Rectangle(int x1, int y1, int x2, int y2, bool sight, int mask)
    {
        var found = new List<(int Handle, int Distance)>();
        var (left, top, right, bottom) = OrderCorners((short)x1, (short)y1, (short)x2, (short)y2, world.Fixed);
        var centreX = (short)(left + right) / 2;
        var centreY = (short)(top + bottom) / 2;
        for (var handle = 0; handle < Handles; handle++)
        {
            if (!Hits(handle, mask))
            {
                continue;
            }
            var (ax, ay) = world.Actors.CachedPosition(handle);
            int px = (short)ax, py = (short)ay;
            if (px < left || px > right || py < top || py > bottom)
            {
                continue;
            }
            if (sight && world.Obstructed(centreX / 16, centreY / 16, px / 16, py / 16))
            {
                continue;
            }
            Insert(found, handle, PixelDistance(centreX, centreY, px, py));
        }
        return found;
    }

    /// <summary>The rectangle's edges (left, top, right, bottom) from two corners, as the collector orders them.</summary>
    // BUG: the swap that orders the corners is wrong: when x1 is above x2 the first test leaves x1 in both x slots and puts x2 in the
    // register that holds the top edge (y1), so the rectangle becomes the column x1 and a top edge of x2; the second test swaps the top and
    // bottom edges through that register. Reproduced as the original runs it (it is DS-free, so no flag is needed)
    internal static (int Left, int Top, int Right, int Bottom) OrderCorners(int x1, int y1, int x2, int y2, bool fixedMode)
    {
        int left = x1, top = y1, right = x2, bottom = y2;
        if (left > right)
        {
            if (fixedMode)
            {
                // FIX(sub_63F89-rectangle-corner-swap): the two x edges are exchanged, and the top edge keeps y1
                (left, right) = (right, left);
            }
            else
            {
                (top, right) = (right, left);
            }
        }
        if (top > bottom)
        {
            (top, bottom) = (bottom, top);
        }
        return (left, top, right, bottom);
    }

    // a combatant (catalog kind 2) whose allegiance byte, as a signed byte, shares a bit with the mask
    private bool Hits(int handle, int mask)
    {
        var (kind, index) = world.Objects.Entry(handle);
        if (kind != ObjectKind.Combatant)
        {
            return false;
        }
        var pool = world.Objects.Pool(ObjectKind.Combatant)!;
        return (mask & (sbyte)pool[index * world.Objects.Layout.Stride(ObjectKind.Combatant) + CombatRecords.Allegiance]) > 0;
    }

    /// <summary>The sorted insert of a creature: before the first entry whose distance is not below its own, found by halving.</summary>
    // orig: sub_6149F exe 0x56E7F (CombatEntry.Insert)
    private static void Insert(List<(int Handle, int Distance)> list, int handle, int distance) =>
        CombatEntry.Insert(list, handle, distance);
}
