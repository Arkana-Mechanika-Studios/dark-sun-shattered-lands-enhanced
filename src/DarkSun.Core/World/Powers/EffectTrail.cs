using DarkSun.Core.Scripting;

namespace DarkSun.Core.World.Powers;

/// <summary>
/// The trail animation of an effect visual (the style that is not the burst): an effect object is made off the map, and for each point of the list that lies on a
/// free, reachable cell a visual record of the object is put there, with the cells it marks and the contact pass of the creatures near it, the view being redrawn
/// every few points.
/// </summary>
/// <param name="world">the world whose map, effect rows, visible records and view the trail works on</param>
/// <param name="stepping">the animation stepping whose update rectangle the redraw shows</param>
/// <param name="host">the host's redraw of the view and the interface panels</param>
/// <param name="visuals">the contact pass of an effect object</param>
/// <param name="objects">where the effect object is made</param>
/// <param name="records">where the object's visual records are added</param>
// orig: overlay 179 sub_7DFBA exe 0x7586A (mechanical asm, checked against the disassembly); the callees are EffectObjects.Create (sub_7FFB2), RegionGrid flags (sub_243CC,
// sub_2443B, sub_24472, sub_244A1), GameWorld.Obstructed (sub_18A24), VisualRecords.Add (sub_2E652), QueuedEffectVisuals.ContactPass (sub_7E21A), AnimationStepping.Union
// (sub_314DB), the host's redraw (sub_2F51A, sub_29908), Viewport.Redraw (sub_292E1) and the display release sub_284FD(1); tests: EffectTrailTests
public sealed class EffectTrail(GameWorld world, AnimationStepping stepping, IHoverHost host, QueuedEffectVisuals visuals, EffectObjects objects, VisualRecords records)
{
    private const int RowType = 2;
    private const int MarksBlockedBit = 4;
    private const int MarksWallBit = 5;
    private const int FirstRectangle = 0;
    private const int Queue = 0;
    private const byte Height = 0xFF;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly AnimationStepping _stepping = stepping ?? throw new ArgumentNullException(nameof(stepping));
    private readonly IHoverHost _host = host ?? throw new ArgumentNullException(nameof(host));
    private readonly QueuedEffectVisuals _visuals = visuals ?? throw new ArgumentNullException(nameof(visuals));
    private readonly EffectObjects _objects = objects ?? throw new ArgumentNullException(nameof(objects));
    private readonly VisualRecords _records = records ?? throw new ArgumentNullException(nameof(records));

    /// <summary>Plays the trail.</summary>
    /// <param name="x">the x the points are offsets from, in map pixels</param>
    /// <param name="y">the y the points are offsets from</param>
    /// <param name="points">the offsets of the trail's points</param>
    /// <param name="count">how many of the points are used</param>
    /// <param name="frames">the number of points between two redraws, less two (the effect row's word +14)</param>
    /// <param name="damage">the damage figure of the visual, the base of the object's duration</param>
    /// <param name="gate">the effect row's word +16, the duration's other part</param>
    /// <param name="kind">the effect visual row</param>
    /// <param name="level">the caster's level</param>
    /// <param name="allegiance">the caster's allegiance</param>
    // orig: sub_7DFBA (x, y, the points near pointer, count, frames, damage dword, gate, kind byte, level byte, allegiance byte): the object is made by sub_7FFB2 (kind, duration, -1, -1,
    // 0xFF, level, allegiance, queue 0, base) with the duration damage + |frames| + |gate| + 1 and the base the game-time clock over its divisor; a handle below 0 goes to the end. For each
    // point (an index below the signed count): the point is (x + the point's x, y + its y) as 16-bit words; with its cell (the quotient by 16) the point is skipped unless flag 40 is clear
    // (sub_243CC) or flag 20 is exactly 1 (sub_2443B), skipped when the line from the cell of (x, y) to the point's cell is obstructed (sub_18A24), and skipped when the visual record
    // cannot be added (sub_2E652: the object, the point, height 0, class 0; -1); with bit 5 of row byte 2 the record's cell gets flag 40 (sub_24472); the contact pass sub_7E21A
    // (the record, 0); then a count above the frames redraws: sub_314DB (0, the object) and sub_2F51A (the view's origin DS:1178 and 117A, 1, 0x10001L), which when it answers 0 is
    // followed by sub_29908 (0x10001L), and the count goes back to 0, else the count rises. After the points, with bit 4 of row byte 2 each visible record of the object gets flag 80
    // (sub_244A1); sub_292E1 and sub_284FD(1) end it
    // C: the offsets, the sums, the cell quotients (towards zero) and the counts are 16-bit words; the duration is a 32-bit sum of the damage and the absolute values of two words (the
    // absolute value of -32768 stays -32768); the record count of the last pass compares as unsigned
    // C: sub_2443B answers 0 or 0x20 (the flag's mask), never 1, so its test never lets a cell with flag 40 through
    // DIVERGENCE: the display release sub_284FD(1) is the host's (IRequestHost.ReleaseView); the redraw rectangle is the one the update pass keeps first; a point outside the map is a fatal
    // error in the obstruction test (GameWorld.Obstructed)
    public void Play(short x, short y, IReadOnlyList<(short X, short Y)> points, short count, short frames, int damage, short gate, byte kind, byte level, byte allegiance)
    {
        ArgumentNullException.ThrowIfNull(points);
        var tables = _world.Powers.GateTables ?? throw new ScriptUnsupportedException("The power gate tables are not loaded.");
        var duration = unchecked(damage + Absolute(frames) + Absolute(gate) + 1);
        var handle = (short)_objects.Create(kind, duration, EffectObjects.Unplaced, EffectObjects.Unplaced, Height, level, allegiance, Queue, _world.Time.DividedClock(Queue));
        if (handle >= 0)
        {
            var type = tables.VisualByte(kind, RowType);
            var steps = 0;
            for (var index = 0; index < count; index++)
            {
                var pointX = unchecked((short)(points[index].X + x));
                var pointY = unchecked((short)(points[index].Y + y));
                if (!Reachable(x, y, pointX, pointY))
                {
                    continue;
                }
                var record = _records.Add(handle, pointX, pointY, 0, 0);
                if (record == -1)
                {
                    continue;
                }
                if ((type >> MarksWallBit & 1) != 0)
                {
                    var placed = _world.Resolver.Visible.Get(record);
                    RegionGrid.SetFlag(_world.Map, placed.X >> 4, placed.Y >> 4, RegionGrid.Blocked);
                }
                _visuals.ContactPass(record, timed: false);
                if (steps > frames)
                {
                    _stepping.Union(FirstRectangle, handle);
                    var view = _world.Engine.View;
                    if (_host.RedrawView(view.X, view.Y) == 0)
                    {
                        _host.DrawPanels();
                    }
                    steps = 0;
                }
                else
                {
                    steps = unchecked((short)(steps + 1));
                }
            }
            if ((type >> MarksBlockedBit & 1) != 0)
            {
                MarkRecords(handle);
            }
        }
        _world.Engine.View.Redraw();
        _world.Engine.Host.ReleaseView();
    }

    // whether the point is on a cell the trail can reach: not blocked (flag 40 clear) and no obstruction on the line from the origin's cell
    // BUG: the original lets a blocked cell through when its occupied flag "is 1" (cmp ax, 1 after sub_2443B), but sub_2443B returns the masked bit, 0 or 0x20,
    // never 1: the exception never applies, so every blocked cell stops the trail (checked against sub_7DFBA's disassembly, 2026-11-21)
    private bool Reachable(short x, short y, short pointX, short pointY)
    {
        var tileX = pointX / RegionGrid.TileSize;
        var tileY = pointY / RegionGrid.TileSize;
        if (RegionGrid.GetFlag40(_world.Map, tileX, tileY) != 0 && !OccupiedPasses(RegionGrid.GetFlag20(_world.Map, tileX, tileY), _world.Fixed))
        {
            return false;
        }
        return !_world.Obstructed(x / RegionGrid.TileSize, y / RegionGrid.TileSize, tileX, tileY);
    }

    // C: the original step of Reachable (see its BUG): the occupied flag (0 or 0x20) compared with 1, never equal, in the Classic mode
    internal static bool OccupiedPasses(int occupiedFlag, bool fixedMode) =>
        // FIX(sub_7DFBA-occupied-exception-never): a blocked cell that is occupied (its flag 0x20 set) lets the trail through, as the test means
        fixedMode ? occupiedFlag != 0 : occupiedFlag == 1;

    // the cells of the object's visible records get flag 80
    private void MarkRecords(short handle)
    {
        var visible = _world.Resolver.Visible;
        for (var index = 0; (ushort)index < (ushort)visible.Count; index++)
        {
            var record = visible.Get(index);
            if (record.Owner == handle)
            {
                RegionGrid.SetFlag(_world.Map, record.X >> 4, record.Y >> 4, RegionGrid.BlocksSight);
            }
        }
    }

    private static int Absolute(short value) => value < 0 ? (short)-value : value;
}
