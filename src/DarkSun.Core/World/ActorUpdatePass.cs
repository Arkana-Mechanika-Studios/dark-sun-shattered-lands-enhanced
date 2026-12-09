using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

/// <summary>
/// The update pass over the order slots: with a rolling cursor and a budget of a few clock ticks (or for one named actor) it
/// advances each living combatant's or object's order (a walk to a tile is replanned when blocked, an arrival clears the order),
/// then runs its idle and visibility callbacks; afterwards the followers of the selected party member take their places in
/// the formation.
/// </summary>
// orig: update_orders sub_2B2BD exe 0x206BD (named symbolic assembly, read from the disassembly; the maintainers' notes (not published)) with the distance of an actor's footprint to a tile sub_2CBC4 exe 0x21FC4 and to another actor
// sub_2CC45 exe 0x22045 (matched, OrderPath); the callbacks are ScriptEvents.Idle (exe 0x20D37) and Visibility (exe 0x20DB4)
// C: kind 10's greeting and kind 18's fight go through IWorldUpdateHost (WorldUpdate.HostProxy: Combat.Prepare sub_73A4B, ItemTrade.Greeted sub_7C86D);
// kind 19's attack is at the arrival below; the time sync clears the upkeep powers' marks (sub_2CDEE, PreparedPowers.ClearSyncMarks)
public sealed class ActorUpdatePass(GameWorld world, ScriptEvents events, IWorldUpdateHost host)
{
    /// <summary>The actor argument that asks for the rolling scan.</summary>
    public const int Rolling = ObjectStore.NoObject;

    /// <summary>The ticks a rolling scan may take before it stops until the next call.</summary>
    // orig: the "cmp eax, 4 / jae" at exe 0x2074D: the scan goes on while fewer than 4 ticks have passed
    private const int Budget = 4;

    private const byte ProcessingMark = OrderTable.ProcessingMark;
    private const byte Hidden = 0x80;
    private const int NoPath = PathTable.NoDirection;
    private const int Blocked = -1;
    private const int TimeJump = 60;

    // orig: the byte table at DS:1658, then (for a fourth follower) the low byte of DS:165B, the selected actor's walking direction
    private static readonly sbyte[] Formation = [3, 5, 4];

    /// <summary>The followers' formation table (DS:1658, three signed bytes), as the executable holds it.</summary>
    public static IReadOnlyList<sbyte> FormationOffsets => Formation;

    private OrderTable Orders => world.Orders;
    private PathTable Paths => world.Paths;

    /// <summary>The slot the next rolling scan starts at.</summary>
    // orig: word 3972:0000
    public short Cursor { get; set; }

    /// <summary>The game time at the last sync of the formation callback; a time that went back by more than 60 resets it.</summary>
    // orig: dword 3972:0002
    public int LastSync { get; set; }

    /// <summary>
    /// Runs the pass for one actor, or for the rolling cursor (<see cref="Rolling"/>). A rolling pass skips actors the last
    /// explicit pass marked (bit 7 of their radius byte) and unmarks them; an explicit pass marks its actor.
    /// </summary>
    // orig: sub_2B2BD exe 0x206BD
    public void Run(int argument)
    {
        var animations = world.Engine.Animations;
        var rolling = (ushort)argument >= Rolling;
        var first = rolling ? (int)Cursor : argument;
        var end = rolling ? OrderTable.Slots : argument + 1;
        var started = animations.Clock;
        var syncTime = false;
        if (LastSync - world.Registers.Time > TimeJump)
        {
            syncTime = true;
            LastSync = world.Registers.Time;
        }
        var slot = first;
        while (slot < end && animations.Clock - started < Budget)
        {
            if (Eligible(slot))
            {
                if (!(rolling && (Orders.Flags(slot) & ProcessingMark) != 0))
                {
                    Work(slot);
                }
                SetMark(slot, rolling);
                Cursor = (short)(slot + 1);
            }
            else
            {
                Cursor = (short)(slot + 1);
            }
            slot++;
        }
        if (Cursor >= OrderTable.Slots && rolling)
        {
            Cursor = 0;
        }
        Formation_(argument, rolling, syncTime);
    }

    // a living combatant, or an item (catalog kind 1)
    private bool Eligible(int slot)
    {
        var (kind, index) = world.Objects.Entry(slot);
        return (kind == ObjectKind.Combatant && CombatByte(index, CombatRecords.Status) == 1) || kind == ObjectKind.Item;
    }

    // C: the original step of Work (see its BUG): the tile (Y, Y) of the target's cached position in the Classic mode
    internal static (short X, short Y) TargetTile((ushort X, ushort Y) cached, bool fixedMode)
    {
        var row = (short)(cached.Y >> 4);
        // FIX(actor-update-target-y-twice): the column is the target's X, so the distance is measured to the target's own tile
        return (fixedMode ? (short)(cached.X >> 4) : row, row);
    }

    private void SetMark(int slot, bool rolling) => Orders.SetFlags(slot, (byte)(rolling ? Orders.Flags(slot) & ~ProcessingMark : Orders.Flags(slot) | ProcessingMark));

    // orig: exe 0x206D6..0x20D37 for one slot: the order, then idle, then visibility
    private void Work(int slot)
    {
        var (tileX, tileY) = Tile(slot);
        var kind = Orders.Kind(slot);
        var deferred = false;
        if (kind < 0)
        {
            kind = (short)-kind;
            Orders.SetKind(slot, kind);
            deferred = true;
        }
        short destX, destY;
        var target = Orders.Target(slot);
        if (kind == OrderKind.Coordinate)
        {
            destX = Orders.Target(slot);
            destY = BinaryPrimitives.ReadInt16LittleEndian(Orders.Record(slot)[2..]);
        }
        else
        {
            // BUG: both coordinates are read from the target's Y (cached word +11 at DS:669F), never its X; the distance below
            // is therefore measured to the tile (Y, Y) for orders on a target. Kept as the original has it
            (destX, destY) = TargetTile(world.Actors.CachedPosition(target), world.Fixed);
        }
        var distance = FootprintToTile(slot, destX, destY);
        if (distance > 0x18 && Paths.Direction(slot) != NoPath && slot >= PartyRoster.FirstNonPartyHandle)
        {
            Callbacks(slot);
            return;
        }
        switch (kind)
        {
            case OrderKind.Coordinate:
                if (distance == 0)
                {
                    Arrive(slot, clearOrder: true);
                }
                else if (Orders.Target(slot) != tileX && (deferred || Paths.Destination(slot).X == -1))
                {
                    Plan(slot, slot);
                }
                break;
            case OrderKind.Flee:
                Plan(slot, slot);
                break;
            case 10:
                if (FootprintDistance(slot, target) > 1)
                {
                    Plan(slot, tileY);
                }
                else
                {
                    host.Greeted(slot, target);
                }
                break;
            case OrderKind.Follow:
                if (FootprintDistance(slot, target) > 2)
                {
                    Plan(slot, tileY);
                }
                else
                {
                    Paths.SetDirection(slot, PathTable.NoDirection);
                }
                break;
            case OrderKind.Go:
                if (FootprintDistance(slot, target) > 1)
                {
                    Plan(slot, tileY);
                }
                else
                {
                    Arrive(slot, clearOrder: true);
                }
                break;
            case OrderKind.Hunt:
                if (FootprintDistance(slot, target) > 3)
                {
                    Plan(slot, tileY);
                }
                else
                {
                    Arrive(slot, clearOrder: true);
                    host.HuntArrived(tileX, tileY);
                }
                break;
            case 19:
                if (FootprintDistance(slot, target) > 1)
                {
                    Plan(slot, tileY);
                }
                else
                {
                    Arrive(slot, clearOrder: true);
                    if (world.Registers.InCombat)
                    {
                        // orig: sub_2B2BD exe 0x2B2BD (kind 19): the actor's list goes into the shared buffer 3972:0010 and sub_62639 attacks at distance 1
                        var list = world.Attacks.SharedList;
                        list.Collect(world, slot);
                        world.Attacks.Resolve(slot, target, list, 1);
                    }
                }
                break;
        }
        Callbacks(slot);
    }

    /// <summary>
    /// Plans the slot's route afresh. The path service reads its far distance from a stack word it has not written (OrderPath.FieldResidue);
    /// called from this pass, that word holds what the call made just before at the same depth left there: the slot's own tile row from the
    /// footprint distance (cases 10, 11, 13, 18, 19), or the slot itself, saved by the footprint-to-tile distance (Coordinate and Flee).
    /// </summary>
    // orig: the call at exe 0x20A35 (push 1; push si; push cs; call near sub_2ABAF), whose [bp-0x10] is sub_2CC45's var_10 (the tile row of its
    // first actor, exe 0x22093) from the call at 0x209E4 and the others like it, or else, one word higher in sub_2CBC4's frame (3 arguments), the
    // si that sub_2CBC4 saves at exe 0x21FCA (the call at 0x20857). Recorded-session stage 5 shows it: after the alarm fight the five hunters plan their routes
    // one frame apart, each far route making the next hunters wait 32 ticks (exe 0x203C8..0x2041C)
    private void Plan(int slot, int residue)
    {
        var path = world.PathService;
        var kept = path.FieldResidue;
        path.FieldResidue = (short)residue;
        try
        {
            path.Run(slot, true);
        }
        finally
        {
            path.FieldResidue = kept;
        }
    }

    private void Arrive(int slot, bool clearOrder)
    {
        if (clearOrder)
        {
            Orders.SetKind(slot, OrderKind.None);
        }
        Paths.SetDirection(slot, PathTable.NoDirection);
    }

    // orig: exe 0x2057E / 0x20D37 and 0x20DB4: idle first, visibility second
    private void Callbacks(int slot)
    {
        events.Idle(slot);
        events.Visibility(slot);
    }

    // orig: exe 0x20A..: the followers of the selected party member walk to their formation places
    private void Formation_(int argument, bool rolling, bool syncTime)
    {
        var registers = world.Registers;
        var objects = world.Objects;
        var path = world.PathService;
        var selected = registers.SelectedActor;
        var (leaderX, leaderY) = Tile(selected);
        var index = 0;
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            if (selected == member || objects.Entry(member).Kind == ObjectKind.None)
            {
                continue;
            }
            if (CombatByte(objects.Entry(member).Index, CombatRecords.Status) != 1 || (world.Actors.Flags(member) & Hidden) != 0)
            {
                continue;
            }
            var place = (short)((index < Formation.Length ? Formation[index] : (sbyte)path.SelectedDirection) + path.SelectedDirection);
            index++;
            if (member == (short)argument || rolling)
            {
                if (place >= 8)
                {
                    place -= 8;
                }
                short x = (short)leaderX, y = (short)leaderY;
                var leaderDirection = Paths.Direction(selected);
                if (leaderDirection != NoPath)
                {
                    path.Builder.Advance((sbyte)leaderDirection, ref x, ref y);
                }
                var (ownX, ownY) = Tile(member);
                path.Builder.Diagonal = 1;
                path.Builder.Advance(place, ref x, ref y);
                if (index == 3)
                {
                    path.Builder.Advance(place, ref x, ref y);
                }
                if ((x == ownX && y == ownY) || x < 0 || y < 0)
                {
                    Paths.SetDirection(member, PathTable.NoDirection);
                }
                else if (!(Orders.Target(member) == x && BinaryPrimitives.ReadInt16LittleEndian(Orders.Record(member)[2..]) == y))
                {
                    if (RegionGrid.GetFlag40(world.Map, x, y) != 0)
                    {
                        var leader = Tile(selected);
                        (x, y) = ((short)leader.X, (short)leader.Y);
                    }
                    path.Builder.Diagonal = 1;
                    Orders.Issue(member, OrderKind.Coordinate, x, y);
                    path.Run(member, true);
                }
            }
            if (syncTime)
            {
                // orig: 1A0A:2D4E = sub_2CDEE (PreparedPowers.ClearSyncMarks) for every member that reached the formation step (L_0614)
                PreparedPowers.ClearSyncMarks(world, member);
            }
        }
    }

    private (int X, int Y) Tile(int actor)
    {
        var (x, y) = world.Actors.CachedPosition(actor);
        return (x >> 4, y >> 4);
    }

    private byte CombatByte(int record, int offset)
    {
        var pool = world.Objects.Pool(ObjectKind.Combatant) ?? throw new ScriptUnsupportedException("The Combatant pool is not loaded.");
        return pool[record * world.Objects.Layout.Stride(ObjectKind.Combatant) + offset];
    }

    // the least distance between a cell of an actor's footprint and a tile is OrderPath's
    private int FootprintToTile(int actor, int tileX, int tileY) => world.PathService.FootprintToTile(actor, tileX, tileY);

    // orig: sub_2CC45 exe 0x22045 matched (OrderPath)
    private int FootprintDistance(int first, int second) => world.PathService.FootprintDistance(first, second);
}
