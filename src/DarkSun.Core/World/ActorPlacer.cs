using DarkSun.Core.Objects;

namespace DarkSun.Core.World;

/// <summary>
/// Puts an actor at a pixel position: its cached position and sprite origin change, its visible record moves to its sorted
/// place, and a combatant's footprint on the live map moves with it (a party member also records its tile).
/// </summary>
// orig: actor_place_xy sub_31643 exe 0x26A43 (matched), with sub_2CAE9 exe 0x21EE9 (clear the footprint), sub_2CA68 exe 0x21E68
// (set it) and sub_31840 exe 0x26C40 (the sprite origin and the visible record's position); tests: MovementTests, ActorReplayTests
// orig: sub_24613 exe 0x19A13 (mapped by the gap audit: this reproduces it)
public sealed class ActorPlacer(ObjectStore objects, ActorTable actors, VisibleObjects visible, Func<RegionGrid?> map)
{
    /// <summary>The map bits a combatant's footprint sets while it stands somewhere (flags 20 and 40).</summary>
    // orig: the mask 0x60 of sub_2CA68 / sub_2CAE9 / sub_2C9AA
    public const byte OccupiedMask = RegionGrid.Occupied | RegionGrid.Blocked;

    private const byte NoOrdersMark = 0x20;
    private const byte Redraw = 0x40;

    /// <summary>The tile each party member stood on last time it was placed (handles 0 to 3).</summary>
    // orig: the four word pairs DS:0546 (set by sub_24613); not saved in a block of its own
    // a loaded game sets them all to PartyAway (LoadRebuild); a world made another way starts them at zero
    public (short X, short Y)[] PartyTiles { get; } = new (short, short)[PartyRoster.FirstNonPartyHandle];

    /// <summary>Moves an actor to a pixel position.</summary>
    // orig: sub_31643 exe 0x26A43
    // C: the tile of the footprint is taken from the cached position before and after, as pixel >> 4 of the unsigned words;
    // the redraw mark goes on the record the sort returned
    public void Place(int actor, ushort pixelX, ushort pixelY)
    {
        if (ActorFootprint.IsCombatant(objects, actor))
        {
            ClearFootprint(actor, TileOf(actors.CachedPosition(actor)));
        }
        actors.SetCachedPosition(actor, pixelX, pixelY);
        var index = actors.VisibleIndex(actor);
        if ((uint)index >= (uint)visible.Count)
        {
            // orig: the region opening's sub_6C65F places every combatant from handle 5, listed or not; for one with no visible record (index -1) sub_31643 sorts
            // and marks the record before the list (the original's region 02 load leaves actor 43 at index 8191 = 0xFFF8 / 8, actors 42 and 44 at -1)
            // DIVERGENCE: the reads and writes outside the list are skipped and the index is kept; the actor's own cells (position, sprite origin, flag 0x20,
            // footprint) change as the original's do. Throwing here, as before, stopped the whole scene opening (its colour cycles, bitmaps and master script)
            Resync(actor, default);
            actors.SetFlags(actor, (byte)(actors.Flags(actor) & ~NoOrdersMark));
            if (ActorFootprint.IsCombatant(objects, actor))
            {
                SetFootprint(actor, TileOf(actors.CachedPosition(actor)));
            }
            return;
        }
        var record = visible.Get(index);
        actors.SetVisibleIndex(actor, (short)visible.Place(index, Resync(actor, record), visible.Count, actors));
        actors.SetFlags(actor, (byte)(actors.Flags(actor) & ~NoOrdersMark));
        var placed = visible.Get(actors.VisibleIndex(actor));
        visible.Set(actors.VisibleIndex(actor), placed with { Flags = (byte)(placed.Flags | Redraw) });
        if (ActorFootprint.IsCombatant(objects, actor))
        {
            SetFootprint(actor, TileOf(actors.CachedPosition(actor)));
        }
    }

    /// <summary>Recomputes the sprite origin from the cached position and anchor, and returns the visible record moved to that position.</summary>
    // orig: sub_31840 exe 0x26C40 matched
    public VisibleRecord Resync(int actor, VisibleRecord record)
    {
        var (cachedX, cachedY) = actors.CachedPosition(actor);
        var (anchorX, anchorY) = actors.Anchor(actor);
        actors.SetSpriteOrigin(actor, (short)(cachedX - anchorX), (short)(cachedY - anchorY - actors.Z(actor)));
        return record with { X = cachedX, Y = cachedY };
    }

    // orig: sub_2CAE9: every tile of the footprint loses the occupied bits
    public void ClearFootprint(int actor, (int X, int Y) tile)
    {
        var (half, depth) = ActorFootprint.Of(objects, actor);
        for (var side = -half; side <= half; side++)
        {
            for (var up = 0; up <= depth; up++)
            {
                RegionGrid.ClearFlag(map(), tile.X + side, tile.Y - up, OccupiedMask);
            }
        }
    }

    // orig: sub_2CA68: a hidden actor (flag 80) occupies nothing; a party member also records its tile
    public void SetFootprint(int actor, (int X, int Y) tile)
    {
        if ((actors.Flags(actor) & ActorFlags.Hidden) != 0)
        {
            return;
        }
        var (half, depth) = ActorFootprint.Of(objects, actor);
        for (var side = -half; side <= half; side++)
        {
            for (var up = 0; up <= depth; up++)
            {
                RegionGrid.SetFlag(map(), tile.X + side, tile.Y - up, OccupiedMask);
            }
        }
        RecordPartyTile(actor, (short)tile.X, (short)tile.Y);
    }

    /// <summary>Records a party member's tile; a slot of 4 or more (as an unsigned word) does nothing. The coordinates are stored as given, not clamped to the map.</summary>
    // orig: sub_24613 exe 0x19A13 (matched C): the unsigned slot is tested against 4, then the signed words are stored in the cells DS:0546 + 4 * slot and DS:0548 + 4 * slot;
    // the 4 oracle cases of world_dependencies/boundaries.json (slots 0 and 3 stored, 4 and 65535 refused) are replayed by WorldDependenciesReplayTests
    public void RecordPartyTile(int slot, short x, short y)
    {
        if ((ushort)slot < PartyRoster.FirstNonPartyHandle)
        {
            PartyTiles[slot] = (x, y);
        }
    }

    private static (int X, int Y) TileOf((ushort X, ushort Y) pixel) => (pixel.X >> 4, pixel.Y >> 4);

    /// <summary>The tile a party member's slot holds while it stands nowhere: outside the 128 x 98 grid.</summary>
    public static readonly (short X, short Y) PartyAway = (0x81, 0x63);

    /// <summary>Puts a party member's recorded tile back to "none" (outside the grid); a slot of 4 or more does nothing.</summary>
    // orig: sub_24638 exe 0x19A38 (matched C): the unsigned slot is tested against 4; the pair is the constants 0x81 and 0x63
    // (its pair sub_24613 exe 0x19A13 is the write in Place)
    public void ResetPartyTile(int slot)
    {
        if ((ushort)slot < PartyRoster.FirstNonPartyHandle)
        {
            PartyTiles[slot] = PartyAway;
        }
    }
}
