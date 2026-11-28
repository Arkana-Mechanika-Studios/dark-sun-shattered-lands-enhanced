using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

// The line-of-sight opcode and the status table: the world's answers to LineOfSight and StoryStatus.
public sealed partial class GameWorld
{
    /// <summary>The status the game recorded for story characters; empty (all 0) until a game supplies its own.</summary>
    public NpcStatuses Statuses { get; set; } = new();

    /// <summary>
    /// LineOfSight: whether any selected object other than the source is within a radius of it (tiles, by the integer distance) with
    /// nothing in the way. The last such object becomes name slot 0x28. 1 when there is one, else 0.
    /// </summary>
    // orig: sub_2A153 far 1A0A:00B3 (exe 0x1F553, matched C) through the LineOfSight handler exe 0xA5F4; the walk exe 0xDE24, the
    // distance exe 0xDD8C
    // C: a source of 9999 or more (as an unsigned word) selects nothing; every matching object is taken, not the nearest
    public int LineOfSight(int source, int selector, int radius)
    {
        source = (short)source;
        var found = 0;
        var cursor = 0;
        do
        {
            var target = Objects.Next(ref cursor, selector);
            if (target == ObjectStore.NoObject || (ushort)source >= ObjectStore.NoObject || source == target)
            {
                continue;
            }
            var (sx, sy) = Actors.CachedPosition(source);
            var (tx, ty) = Actors.CachedPosition(target);
            if (Obstructed(sx >> 4, sy >> 4, tx >> 4, ty >> 4) || Distance(sx >> 4, sy >> 4, tx >> 4, ty >> 4) > radius)
            {
                continue;
            }
            found = 1;
            // orig: VM 3781:0363, name slot 0x28
            Registers.SecondTarget = (short)target;
        }
        while (cursor < ObjectStore.SearchedHandles);
        return found;
    }

    /// <summary>Whether a wall or other blocker lies between two tiles (both on layer 0): the walk over the live map.</summary>
    // orig: sub_18A24 exe 0xDE24 with the per-point test far 150F:0002 exe 0x1A4F2 (flag 80 of the map byte)
    // C: the per-point test adds y * 128 + x to the offset of the far map pointer DS:0556 with a 16-bit wrap and reads that byte
    // without a bound; a point outside the 128 x 98 grid reads the memory around
    // the map's allocation, see MapNeighbourhood. A world with no live map stops with ScriptUnsupportedException.
    public bool Obstructed(int fromX, int fromY, int toX, int toY) =>
        LineWalk.Run(fromX, fromY, 0, toX, toY, 0, BlocksLine) != LineWalk.Clear;

    /// <summary>
    /// The bytes around the live map's allocation that the unbounded line-of-sight read reaches from a point outside the grid,
    /// or null when none are known. The original reads whatever the far heap holds there: it depends on the load history, not on
    /// the game's data, so a lockstep case supplies the bytes the native run read (the sweep follow-up's outside_map_reads).
    /// </summary>
    public MapNeighbourhood? MapNeighbourhood { get; set; }

    private bool BlocksLine(int x, int y)
    {
        var map = Map ?? throw new ScriptUnsupportedException("The line of sight needs the region's live map.");
        var at = (ushort)(y * RegionGrid.Width + x);
        if (at < RegionGrid.Cells)
        {
            // C: a point with x past 127 but the sum inside the grid reads a cell of a later row, as the original does
            return (map.Bytes[at] & RegionGrid.BlocksSight) != 0;
        }
        // DIVERGENCE: with no neighbourhood known the read past the grid stops the script (ScriptUnsupportedException naming the
        // point) instead of reading heap memory the C# does not hold; native 3-save follow-up: GPL12:1 and 41:1227 read
        // (131,101) = 20, (130,100) = 125, (129,99) = 233 on the arena save, other bytes on the other saves
        var neighbourhood = MapNeighbourhood
            ?? throw new ScriptUnsupportedException($"The line of sight reads the map point {x},{y} outside the grid, memory past the map's allocation that this world does not hold.");
        return (neighbourhood.Read(x, y) & RegionGrid.BlocksSight) != 0;
    }

    /// <summary>StoryStatus: the status recorded for a character id.</summary>
    // orig: sub_2A356 exe 0x1F756 matched
    public int RecordedStatus(int id) => Statuses.Get(id);
}
