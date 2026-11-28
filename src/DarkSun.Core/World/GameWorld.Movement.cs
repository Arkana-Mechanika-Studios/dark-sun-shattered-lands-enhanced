using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

// Orders that move actors (Hunt, Flee, Follow, Go, GoToTile, Wait), reading them (ReadOrderKind) and teleporting (Teleport).
public sealed partial class GameWorld
{
    // orig: the segment of the combat pool the allegiance write addresses: the pool pointer of kind 2 (DS:53DD + 8, the 58-byte records
    // DS:1665 points at) reads 77BD:0004 in the native regeneration stages
    // (oracle/contracts/sweeps/regenerations, reads pools, after cold loads of the region-2 and region-33 saves and a region change); every
    // pool segment there (0x7563..0x78E7) reads as a positive word above the 24-tile far route limit
    private const int FieldSegmentResidue = 0x77BD;
    private const int FirstOrderAllegianceSlot = 5;

    private ActorPlacer? _placer;
    private ActorTeleport? _teleport;
    private OrderPath? _pathService;

    /// <summary>The host's movement services (move events, region transitions, the screen); none until the host supplies them.</summary>
    // DIVERGENCE: the world starts with a host that does nothing (NullMovementHost)
    public IMovementHost MovementHost { get; set; } = NullMovementHost.Instance;

    /// <summary>The region the party is in.</summary>
    // orig: word DS:117C
    public short Region { get; set; }

    /// <summary>Whether a party member that is not the selected one is placed at its new spot by a teleport (else only the success path runs).</summary>
    // orig: word DS:1168
    // UNCERTAIN: what sets it is not traced
    public bool PlaceFollowers { get; set; }

    /// <summary>The path records of the 48 order slots.</summary>
    public PathTable Paths { get; init; } = new();

    /// <summary>The work cells the distance routine leaves behind.</summary>
    public DistanceWork DistanceCells { get; } = new();

    /// <summary>The order path service: plans routes for orders and takes their steps.</summary>
    public OrderPath PathService => _pathService ??= new OrderPath(Objects, Actors, Orders, Paths, Resolver, Registers, DistanceCells, () => Map,
        () => Engine.Animations.Clock, () => MovementHost, () => this);

    /// <summary>Places actors at pixel positions, with their visible records and map footprints.</summary>
    public ActorPlacer Placer => _placer ??= new ActorPlacer(Objects, Actors, Resolver.Visible, () => Map);

    /// <summary>Teleports actors and the party. Built on first use over the world's engine services at that time.</summary>
    public ActorTeleport Teleports => _teleport ??= new ActorTeleport(Objects, Actors, Orders, Paths, Placer,
        new PlacementSearch(() => Map, Engine.View), Engine.View, Registers, () => Region, () => PlaceFollowers, () => MovementHost, () => Removal, EndDialogs);

    /// <summary>
    /// Gives every selected actor an order and puts it on the active list. A selector that names no actor, or one that cannot be
    /// moved to an order slot, is skipped. For orders on a target the operand is looked up as a selector again (the first match
    /// is stored) and a missing target ends the whole issue. Hunt makes the order's actor hostile (allegiance 2) unless it is a
    /// party member. Outside combat the order's route is planned at once.
    /// </summary>
    // orig: actor_issue_order sub_2A46A exe 0x1F86A (named symbolic assembly, checked against the disassembly): selector_next for the
    // actors, actor_resolve_order_slot, the record writes (+4, +0, +2), order_list_prepend, object_write_field(slot, 74, 2) for
    // slot > 4 and kind 18, the six-byte header copy to DS:4C4E, and actor_run_order_path(slot, 1) when name 0x20 is 0
    // C: the target operand is replaced by the lookup's result, so later actors of the same selector get that handle as it is;
    // a coordinate (15) or wait (17) order keeps both operands as they are
    public void IssueOrder(int selector, int kind, int first, int second)
    {
        var cursor = 0;
        do
        {
            var actor = Objects.Next(ref cursor, selector);
            if (actor == ObjectStore.NoObject)
            {
                continue;
            }
            var slot = Resolver.Resolve(actor);
            if (slot >= OrderTable.Slots)
            {
                continue;
            }
            if ((short)kind is not (OrderKind.Coordinate or OrderKind.Wait))
            {
                var targetCursor = 0;
                first = Objects.Next(ref targetCursor, first);
                if (first == ObjectStore.NoObject)
                {
                    return;
                }
            }
            Orders.Issue(slot, (short)kind, (short)first, (short)second);
            Orders.Prepend(slot);
            var fieldWritten = false;
            if (slot >= FirstOrderAllegianceSlot && (short)kind == OrderKind.Hunt)
            {
                Objects.WriteField(slot, AllegianceField, DarkSun.Core.World.Combat.CombatRecords.HostileAllegiance);
                fieldWritten = Objects.LastError == 0;
            }
            Orders.Mirror(slot);
            if (!Registers.InCombat)
            {
                // orig: 0x1F92E..0x1F968: the field write just before leaves its far address segment in the run's stack (OrderPath.FieldResidue)
                PathService.FieldResidue = fieldWritten ? FieldSegmentResidue : null;
                try
                {
                    RunOrderPath(slot, initialize: true);
                }
                finally
                {
                    PathService.FieldResidue = null;
                }
            }
        }
        while (cursor < ObjectStore.SearchedHandles);
    }

    /// <summary>The kind of an order record, as a byte; 0 for a slot above 47.</summary>
    // orig: sub_2A44A exe 0x1F84A (the ReadOrderKind handler exe 0xAEF8)
    public int ReadOrderKind(int slot) => Orders.KindByte((short)slot);

    /// <summary>
    /// Teleport: moves the selected actors to a tile of a region. A selector of 0 or more is that actor; a negative one is an external
    /// id and every actor with it is moved in turn. The answer is the last attempt's result, or null when nothing was selected.
    /// </summary>
    // orig: Teleport exe 0xB67E: the positive branch calls actor_teleport once, the negative one enumerates with sub_2A3ED exe 0x1F7ED
    public int? Teleport(int selector, int region, int tileX, int tileY, int search)
    {
        selector = (short)selector;
        if (selector >= 0)
        {
            return Teleports.Actor(selector, region, tileX, tileY, 0, search);
        }
        int? result = null;
        for (var actor = Objects.NextWithExternalId(0, selector); actor != ObjectStore.NoObject;
            actor = Objects.NextWithExternalId(actor + 1, selector))
        {
            result = Teleports.Actor(actor, region, tileX, tileY, 0, search);
        }
        return result;
    }

    /// <summary>Teleport with the party selector (32766): the whole party to a tile.</summary>
    // orig: actor_teleport_party exe 0x6AC07, called by the Teleport handler exe 0xB67E
    public int TeleportParty(int region, int tileX, int tileY) => Teleports.Party(region, tileX, tileY);

    // orig: actor_run_order_path exe 0x1FFAF, called by actor_issue_order with initialize 1
    private void RunOrderPath(int slot, bool initialize) => PathService.Run(slot, initialize);
}
