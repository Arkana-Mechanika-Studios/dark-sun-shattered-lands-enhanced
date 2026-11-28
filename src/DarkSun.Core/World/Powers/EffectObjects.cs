using DarkSun.Core.Scripting;
using DarkSun.Core.World.Time;

namespace DarkSun.Core.World.Powers;

/// <summary>
/// The effect objects of powers (a cloud, a wall of fire): the actor that stands for one in the world, made from a row of the effect visual table,
/// marked with the effect kind and the strength that its contact pass reads, and scheduled to fade.
/// </summary>
/// <param name="world">the world whose actors, region cells, clocks and sound the object is made in</param>
/// <param name="visuals">the contact pass an object starts with (<see cref="QueuedEffectVisuals.ContactPass"/>)</param>
// orig: overlay 179: sub_7FFB2 exe 0x77862 (mechanical asm); the effect rows are 3C81:0000 + 18 * kind (PowerGateTables), the actor records
// DS:6694 + 32 * handle (ActorTable); tests: EffectObjectsTests
public sealed class EffectObjects(GameWorld world, QueuedEffectVisuals visuals)
{
    /// <summary>The kind that stands for no effect row (the object is made from the plain template).</summary>
    public const byte NoKind = 0xFF;

    /// <summary>The coordinate pair and height that stand for an object kept off the map.</summary>
    public const short Unplaced = -1;

    /// <summary>The sound an effect object makes when it appears.</summary>
    public const int AppearSound = 0x6B;

    // the template of an object of no kind
    private const int PlainTemplate = 0x1F40;

    // where an object kept off the map is made
    private const short OffMap = 0x840;

    private const int MaxLevel = 0x1F;
    private const int StrengthLevelMask = 0x1F;
    private const int StrengthGroupBits = 0xE0;
    private const int StrengthGroupMask = 7;
    private const int GroupShift = 5;
    private const int PlacementClass = 5;
    private const int CreateFlags = 1;
    private const int FadePayloadMode = 2;

    // the actor record's fields (DS:6694 + 32 * handle + n)
    private const int EffectKindAt = 14;
    private const int StrengthAt = 20;

    // the effect row's fields
    private const int RowType = 2;
    private const int RowTemplate = 3;
    private const int MarksBlockedBit = 4;
    private const int MarksWallBit = 5;

    /// <summary>
    /// Makes an actor from a template, normally <see cref="ActorCreation.Create"/> (a host or test supplies another): template, handle (-1 for the
    /// next free), x, y, z, placement class, flags.
    /// </summary>
    // orig: sub_2E48A exe 0x2388A (ActorCreation.Create); a seam, as QueuedEffectVisuals.SelfApplication is
    public Func<int, int, int, int, int, int, int, int> CreateActor { get; set; } = (template, handle, x, y, z, placementClass, flags) =>
        (world.Creation ?? throw new ScriptUnsupportedException("The world holds no actor creation.")).Create(template, handle, x, y, z, placementClass, flags);

    /// <summary>
    /// Makes the effect object of a kind at a place: the actor of the row's template, the sound, the kind, level and group in its record, its first
    /// contact pass and the cells it marks, and, for a duration of 0 or more, the event that fades it.
    /// </summary>
    /// <param name="kind">the effect row, 0xFF for none (the plain template and no row)</param>
    /// <param name="duration">the ticks until the object fades, below 0 for never</param>
    /// <param name="x">the pixel x, -1 with the y -1 and the height 0xFF for an object kept off the map</param>
    /// <param name="y">the pixel y</param>
    /// <param name="height">the height (z) of the object, 0xFF with the other two for an object kept off the map</param>
    /// <param name="level">the level the object's effect runs at (at most 31)</param>
    /// <param name="group">the group (the caster's allegiance, 3 bits)</param>
    /// <param name="queue">the timed event queue the fade goes to</param>
    /// <param name="baseTime">the time the duration counts from</param>
    /// <returns>the object's handle, -1 when the cell is blocked or no actor could be made</returns>
    // orig: sub_7FFB2 exe 0x77862 (kind, duration dword, x, y, height, level, group, queue, base dword): the template is the word at row byte 3 (0x1F40
    // for kind 0xFF); a pair of -1 and height 0xFF is an object kept off the map, otherwise its cell must not hold both flag 40 (sub_243CC) and
    // flag 80 (sub_24404), else -1; an object kept off the map is made at (0x840, 0x840) with height 0; sub_2E48A (template, -1, x, y, height,
    // class 5, flags 1) makes it (-1 is the answer); sub_29C5F plays sound 0x6B; the record's byte +14 becomes kind + 1, the low five bits of byte +20
    // the level (at most 31) and its high three bits the group; a placed object runs sub_7E21A (ContactPass, flag 0), sets flag 80 (sub_244A1) on its cell
    // when row byte 2 bit 4 is set and flag 40 (sub_24472) when bit 5 is set; a duration of 0 or more queues the event of kind 3 (the fade, payload the
    // handle and the word 2) at base + duration through 2267:020D (TimedEventQueue.Insert); the answer is the handle
    // C: the cell is the quotient by 16 of the signed words; the duration compares as a signed dword and the sum wraps in 32 bits; the level is
    // compared as an unsigned byte
    // UNCERTAIN: a kind of 0xFF still reads row byte 2 for 0xFF * 18, past the end of the table; the bytes there are not known, they read as 0
    public int Create(byte kind, int duration, short x, short y, byte height, byte level, byte group, sbyte queue, int baseTime)
    {
        var tables = world.Powers.GateTables ?? throw new ScriptUnsupportedException("The power gate tables are not loaded.");
        var template = kind == NoKind ? PlainTemplate : tables.VisualByte(kind, RowTemplate) | tables.VisualByte(kind, RowTemplate + 1) << 8;
        var offMap = x == Unplaced && y == Unplaced && height == NoKind;
        var tileX = x / RegionGrid.TileSize;
        var tileY = y / RegionGrid.TileSize;
        if (RegionGrid.GetFlag40(world.Map, tileX, tileY) != 0 && RegionGrid.GetFlag80(world.Map, tileX, tileY) != 0 && !offMap)
        {
            return -1;
        }
        if (offMap)
        {
            x = y = OffMap;
            height = 0;
        }
        var handle = (short)CreateActor(template, -1, x, y, height, PlacementClass, CreateFlags);
        if (handle == -1)
        {
            return -1;
        }
        world.CombatHost.Sound(AppearSound);
        var record = world.Actors.RecordBytes(handle);
        record[StrengthAt] = (byte)(record[StrengthAt] & StrengthGroupBits | Math.Min((int)level, MaxLevel) & StrengthLevelMask);
        record[EffectKindAt] = (byte)(kind + 1);
        record[StrengthAt] = (byte)(record[StrengthAt] & StrengthLevelMask | (group & StrengthGroupMask) << GroupShift);
        if (!offMap)
        {
            visuals.ContactPass(world.Actors.VisibleIndex(handle), timed: false);
            var type = tables.VisualByte(kind, RowType);
            tileX = x / RegionGrid.TileSize;
            tileY = y / RegionGrid.TileSize;
            if ((type >> MarksBlockedBit & 1) != 0)
            {
                RegionGrid.SetFlag(world.Map, tileX, tileY, RegionGrid.BlocksSight);
            }
            if ((type >> MarksWallBit & 1) != 0)
            {
                RegionGrid.SetFlag(world.Map, tileX, tileY, RegionGrid.Blocked);
            }
        }
        if (duration >= 0)
        {
            world.Time.Queue.Insert(queue, unchecked(baseTime + duration), (sbyte)TimedEventQueue.KindFade,
                [(byte)handle, (byte)(handle >> 8), FadePayloadMode, 0]);
        }
        return handle;
    }
}
