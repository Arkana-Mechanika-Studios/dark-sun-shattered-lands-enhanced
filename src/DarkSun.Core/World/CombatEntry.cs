using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

/// <summary>
/// Entering combat: the promotion of every combatant to an order slot, the gate that decides whether a fight starts, the first
/// hostile near a point and the combat music, as the story encounter and the other fight starts reach them.
/// </summary>
// orig: world_prepare_combat sub_73A4B exe 0x6A6BB (matched), the promotion sub_74EA3 exe 0x6BB13 (matched), world_can_start_combat
// sub_63AFF exe 0x594DF (typed assembly), the nearby-actor query sub_612E0 (matched) with its sorted insert sub_6149F, the first
// hostile sub_64299 exe 0x59C79 (matched); tests: CombatEntryTests
public sealed class CombatEntry(GameWorld world)
{
    private const int FirstPromoted = 0x30;
    private const int OrderSlots = 0x30;
    private const int PartyStatusLimit = (int)Combat.CombatStatus.OutCold;
    private const int StatusLimit = (int)Combat.CombatStatus.Stunned;
    private const int NearbyMask = 2;
    private const int NearbyRadius = 24;
    private const int HostileRadius = 24;
    private const int HostileMask = 2;
    private const int PartyMask = 1;
    private const int SelectedMask = 4;
    private const int NoHostile = 320;
    private const byte HiddenActorFlag = 0x80;

    /// <summary>
    /// world_prepare_combat: promotes every combatant, and starts the fight at a tile when none is under way and the gate allows
    /// it. The promotions happen whether or not the gate lets the fight start.
    /// </summary>
    // orig: sub_73A4B exe 0x6A6BB: sub_74EA3(9999), return when 377E:0019 (name 0x20) is nonzero, sub_63AFF, 377E:0019 = 1,
    // sub_6CA7A(sub_64299(x, y))
    public void Prepare(int x, int y)
    {
        PromoteAll();
        if (world.Registers.InCombat || !CanStart())
        {
            return;
        }
        world.Registers.Mode = CombatMode.Starting;
        SelectMusic(FirstHostile(x, y));
    }

    /// <summary>Gives every combatant handle from 48 up an order slot (a handle below 48), as far as free slots remain.</summary>
    // orig: sub_74EA3 exe 0x6BB13 matched: handles 0x30..0x13F whose catalog kind is 2 go through actor_resolve_order_slot; each
    // kind is read when the loop reaches it
    public void PromoteAll()
    {
        for (var handle = FirstPromoted; handle < ObjectStore.SearchedHandles; handle++)
        {
            if (world.Objects.Entry(handle).Kind == ObjectKind.Combatant)
            {
                world.Resolver.Resolve(handle);
            }
        }
    }

    /// <summary>
    /// Whether a fight can start: a creature of party allegiance (handle 0..47, actor flag 80 clear) has a creature of
    /// allegiance 2 within 24 tiles in sight, and either some party member (handle below 4) is in condition (status below 3) or
    /// the selected name's own combat record, indexed directly, carries allegiance bit 4.
    /// </summary>
    // orig: world_can_start_combat sub_63AFF exe 0x594DF (typed assembly)
    // C: the selected name indexes the combat pool directly, not through the catalog; the nearby query is made from the tile of
    // each party-allegiance creature until one finds a hit, and the party count goes on to the end of the 48 handles
    public bool CanStart()
    {
        var partyInCondition = 0;
        var found = false;
        for (var handle = 0; handle < OrderSlots; handle++)
        {
            var (kind, index) = world.Objects.Entry(handle);
            if (kind != ObjectKind.Combatant || (world.Actors.RecordBytes(handle)[0] & HiddenActorFlag) != 0
                || (CombatByte(index, CombatRecords.Allegiance) & PartyMask) == 0)
            {
                continue;
            }
            if (handle < PartyRoster.Size && (sbyte)CombatByte(index, CombatRecords.Status) < PartyStatusLimit)
            {
                partyInCondition++;
            }
            if (!found)
            {
                var (x, y) = world.Actors.CachedPosition(handle);
                found = Nearby(x >> 4, y >> 4, NearbyMask, NearbyRadius, true).Count > 0;
            }
        }
        return found && (partyInCondition > 0 || (CombatByte((short)world.Registers.SelectedActor, CombatRecords.Allegiance) & SelectedMask) != 0);
    }

    /// <summary>
    /// The creatures near a tile, sorted by distance: handles 0..47 of kind 2 whose allegiance shares a bit with the mask and
    /// whose status is at most 2, within the radius, and in sight when asked.
    /// </summary>
    // orig: sub_612E0 exe 0x56CC0 (matched), inserting each hit with sub_6149F; the caller's buffer holds (distance, handle) pairs and the
    // count is the result
    public List<(int Handle, int Distance)> Nearby(int tileX, int tileY, ushort mask, int radius, bool needSight)
    {
        var found = new List<(int Handle, int Distance)>();
        for (var handle = 0; handle < OrderSlots; handle++)
        {
            var (kind, index) = world.Objects.Entry(handle);
            if (kind != ObjectKind.Combatant || (mask & (sbyte)CombatByte(index, CombatRecords.Allegiance)) <= 0
                || (sbyte)CombatByte(index, CombatRecords.Status) > StatusLimit)
            {
                continue;
            }
            var (x, y) = world.Actors.CachedPosition(handle);
            var distance = GameWorld.Distance(tileX, tileY, x >> 4, y >> 4, world.DistanceCells);
            if (distance > radius || (needSight && world.Obstructed(tileX, tileY, x >> 4, y >> 4)))
            {
                continue;
            }
            Insert(found, handle, distance);
        }
        return found;
    }

    /// <summary>
    /// The creatures near an actor, sorted by footprint distance: handles 0..47 of kind 2 whose allegiance shares a bit with the mask and
    /// whose status is at most 2, within the radius of the actor's footprint, and in sight from the actor's tile.
    /// </summary>
    // orig: sub_613C2 exe 0x56DA2 (matched): as sub_612E0 but measured from an actor with sub_2CC45, always with the sight test
    public List<(int Handle, int Distance)> NearbyFootprint(int actor, ushort mask, int radius)
    {
        var found = new List<(int Handle, int Distance)>();
        var (ax, ay) = world.Actors.CachedPosition(actor);
        for (var handle = 0; handle < OrderSlots; handle++)
        {
            var (kind, index) = world.Objects.Entry(handle);
            if (kind != ObjectKind.Combatant || (mask & (sbyte)CombatByte(index, CombatRecords.Allegiance)) <= 0
                || (sbyte)CombatByte(index, CombatRecords.Status) > StatusLimit)
            {
                continue;
            }
            var distance = world.PathService.FootprintDistance(actor, handle);
            var (x, y) = world.Actors.CachedPosition(handle);
            if (distance > radius || world.Obstructed(ax >> 4, ay >> 4, x >> 4, y >> 4))
            {
                continue;
            }
            Insert(found, handle, distance);
        }
        return found;
    }

    /// <summary>
    /// The first (lowest handle, not the nearest) creature of kind 2 with allegiance bit 2, within 24 tiles of the point and in
    /// sight; 320 when there is none. Handles 0..319 are searched.
    /// </summary>
    // orig: sub_64299 exe 0x59C79 matched
    public int FirstHostile(int x, int y)
    {
        for (var handle = 0; handle < ObjectStore.SearchedHandles; handle++)
        {
            var (kind, index) = world.Objects.Entry(handle);
            if (kind != ObjectKind.Combatant || (CombatByte(index, CombatRecords.Allegiance) & HostileMask) <= 0)
            {
                continue;
            }
            var (hx, hy) = world.Actors.CachedPosition(handle);
            if (GameWorld.Distance(x, y, hx >> 4, hy >> 4, world.DistanceCells) > HostileRadius || world.Obstructed(x, y, hx >> 4, hy >> 4))
            {
                continue;
            }
            return handle;
        }
        return NoHostile;
    }

    /// <summary>
    /// Queues the combat track of a creature: nothing when sound is off or the handle is not a combatant; else the track the music
    /// table gives the creature's template, and the driver is asked directly (the Request 16 cache is bypassed).
    /// </summary>
    // orig: sub_6CA7A exe 0x62F2A (matched), calling music_select_track sub_461A0 exe 0x3B5A0
    public void SelectMusic(int handle)
    {
        var music = world.Engine.Music;
        if (!music.Enabled || world.Objects.Entry(handle).Kind != ObjectKind.Combatant)
        {
            return;
        }
        var (_, index) = world.Objects.Entry(handle);
        var pool = world.Objects.Pool(ObjectKind.Combatant)!;
        var template = BinaryPrimitives.ReadInt16LittleEndian(pool.AsSpan(index * world.Objects.Layout.Stride(ObjectKind.Combatant) + CombatRecords.ExternalId));
        music.Driver.SelectTrack(music.CombatTable.TrackFor((short)-template, world.Fixed));
    }

    private byte CombatByte(int index, int offset) =>
        (world.Objects.Pool(ObjectKind.Combatant) ?? throw new Scripting.ScriptUnsupportedException("The Combatant pool is not loaded."))
            [index * world.Objects.Layout.Stride(ObjectKind.Combatant) + offset];

    /// <summary>The binary search and shift of the sorted (distance, handle) list.</summary>
    // orig: sub_6149F exe 0x56E7F (matched): a new pair goes before the first entry whose distance is not below it, found by halving
    internal static void Insert(List<(int Handle, int Distance)> list, int handle, int distance)
    {
        var low = 0;
        var high = list.Count + 1;
        var position = 0;
        while (high - (low + 1) > 0)
        {
            position = (high - low + 1) / 2 + low;
            if (list[position - 1].Distance >= distance)
            {
                high = position;
                position--;
            }
            else
            {
                low = position;
            }
        }
        list.Insert(position, (handle, distance));
    }
}
