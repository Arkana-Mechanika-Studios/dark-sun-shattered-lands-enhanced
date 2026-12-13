using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>Whether anything blocks the line between two tiles (the line-of-sight test of the visibility callback).</summary>
// orig: exe 0xDE24 (sub_18A24, called with both layers 0); GameWorld.Obstructed is the original's walk
public delegate bool LineObstruction(int fromX, int fromY, int toX, int toY);

/// <summary>
/// What the game tells the scripts: an object talked to, used, attacked, looked at or acted on, two objects used
/// together, an actor on a tile. Each event names its actor and targets in the registers, puts the actor's tile in
/// the event tile, finds the first trigger of its list that matches and runs that script at once; firing neither
/// consumes nor rearms the trigger.
/// </summary>
// orig: the event dispatchers of the maintainers' notes (not published): single-object exe 0x9520/0x9589
// (through 0x8FEF talk, 0x9077 use, 0x909D attack, 0x90C3 look, 0x90E9 door), use-with exe 0x910F/0x918C, spatial
// exe 0x8FA1 (tile exe 0x9247/0x92B9, then box exe 0x938E/0x9400); tests: ScriptEventsTests
// orig: the order callbacks of the maintainers' notes (not published): idle exe 0x20D37,
// visibility exe 0x20DB4 (the update pass 0x206BD that calls them, with its cursor and budget, is not ported)
// UNCERTAIN: the engine's own event cells (377B:0001..0005, DS:427A/427C) are not modelled; their readers are not
// traced
// orig: sub_13E47 exe 0x9247 (mapped by the gap audit: this reproduces it)
// orig: sub_13F8E exe 0x938E (mapped by the gap audit: this reproduces it)
public sealed class ScriptEvents(ScriptMachine machine, GameWorld world, LineObstruction? obstruction = null)
{
    private readonly LineObstruction _obstruction = obstruction ?? new LineObstruction(world.Obstructed);


    /// <summary>The game state lets scripts run (the original's gate 377C:000B is 2).</summary>
    public bool Enabled { get; set; } = true;

    // orig: sub_13BEF exe 0x8FEF (mapped by the gap audit: this reproduces it)
    public bool Talk(int actor, int target) => Single(TriggerList.Talk, actor, target);

    public bool Use(int actor, int target) => Single(TriggerList.Use, actor, target);

    // orig: sub_13C9D exe 0x909D (mapped by the gap audit: this reproduces it)
    public bool Attack(int attacker, int target) => Single(TriggerList.Attack, attacker, target);

    // orig: sub_13CC3 exe 0x90C3 (mapped by the gap audit: this reproduces it)
    public bool Look(int actor, int target) => Single(TriggerList.Look, actor, target);

    public bool DoorAction(int actor, int target) => Single(TriggerList.DoorAction, actor, target);

    /// <summary>Two objects used together: the pair matches in either order.</summary>
    // orig: exe 0x910F, its matcher exe 0x918C
    public bool UseWith(int actor, int first, int second)
    {
        if (!Enabled)
        {
            return false;
        }
        var (firstId, secondId) = (ExternalId(first), ExternalId(second));
        Name(actor, first, second);
        return Run(world.Triggers.MatchPair(TriggerList.UseWith, firstId, secondId));
    }

    /// <summary>An actor moving onto a tile, with the event's priority (0 the selected party actor, 1 another party
    /// member, 2 anyone else): a tile trigger first, a box trigger only when no tile trigger matched.</summary>
    // orig: exe 0x8FA1 (tile exe 0x9247/0x92B9, box exe 0x938E/0x9400)
    public bool MoveTile(int actor, short x, short y, short priority) =>
        Spatial(TriggerList.MoveTile, TriggerList.MoveBox, actor, x, y, priority);

    /// <summary>The door-tile event (no caller is known in the original).</summary>
    // orig: exe 0x9015
    public bool DoorTile(int actor, short x, short y, short priority) =>
        Spatial(TriggerList.DoorTile, TriggerList.DoorBox, actor, x, y, priority);

    /// <summary>
    /// The idle callback of an order slot: an actor with no orders (kind 0) other than the first four runs its no-orders
    /// script, or, when it has none and no visibility script, leaves the active list. The script stays registered and runs
    /// again at the next call.
    /// </summary>
    // orig: order_dispatch_idle sub_2B937 exe 0x20D37 (named symbolic assembly)
    public void Idle(int actor)
    {
        var orders = world.Orders;
        actor = (short)actor;
        // orig: the "cmp cx, 4" of exe 0x20D37 (the first actor that is not a party member)
        if (orders.Kind(actor) != 0 || actor < PartyRoster.FirstNonPartyHandle)
        {
            return;
        }
        if (orders.Chunk(actor, visibility: false) != 0)
        {
            world.Registers.EventActor = (short)actor;
            RunScript(orders.Chunk(actor, visibility: false), orders.Entry(actor, visibility: false));
        }
        else if (orders.VisibilityMode(actor) == 0)
        {
            orders.Remove(actor);
        }
    }

    /// <summary>
    /// The visibility callback of an order slot: with mode 1 the actor's script runs when the selected actor is in range and
    /// nothing blocks the line between them, with mode 2 when it is out of range or blocked. It runs on every call that
    /// matches, not on a change, and binds only the event actor (name slot 0x26).
    /// </summary>
    // orig: order_dispatch_visibility sub_2B9B4 exe 0x20DB4 matched; the range is exe 0xDD8C (GameWorld.Distance), the
    // obstruction test exe 0xDE24 (GameWorld.Obstructed, the line walk over the live map, unless the caller supplies one)
    public void Visibility(int actor)
    {
        var orders = world.Orders;
        actor = (short)actor;
        var mode = orders.VisibilityMode(actor);
        if (mode == 0)
        {
            return;
        }
        var (x, y) = world.Actors.CachedPosition(actor);
        var (viewerX, viewerY) = world.Actors.CachedPosition(world.Registers.SelectedActor);
        var (tileX, tileY, viewerTileX, viewerTileY) = (x >> 4, y >> 4, viewerX >> 4, viewerY >> 4);
        var blocked = _obstruction(tileX, tileY, viewerTileX, viewerTileY);
        var range = GameWorld.Distance(tileX, tileY, viewerTileX, viewerTileY);
        var radius = orders.Flags(actor) & ~OrderTable.ProcessingMark;
        var fires = mode switch
        {
            1 => !blocked && range <= radius,
            2 => range > radius || blocked,
            _ => false,
        };
        if (fires)
        {
            world.Registers.EventActor = (short)actor;
            RunScript(orders.Chunk(actor, visibility: true), orders.Entry(actor, visibility: true));
        }
    }


    // orig: vm_run_gpl(chunk, entry, 1) exe 0x20D6F / 0x20E26
    // C: vm_run_gpl (the unpublished byte-exact C reconstruction) checks the script gate 377C:000B == 2 itself; Enabled stands for it as in the other events (nothing sets it false)
    private void RunScript(short chunk, ushort entry)
    {
        if (Enabled)
        {
            machine.Run(chunk, entry, ScriptMachine.Gpl);
        }
    }

    /// <summary>One object acted on: its external id selects the trigger.</summary>
    // orig: exe 0x9520/0x9589 (the target's id through exe 0x1FAF1)
    private bool Single(TriggerList list, int actor, int target)
    {
        if (!Enabled)
        {
            return false;
        }
        var id = ExternalId(target);
        Name(actor, target, target);
        return Run(world.Triggers.MatchKey(list, id));
    }

    // orig: exe 0x8FA1 calls the tile dispatcher with the tile list's head and, when it ran nothing, the box dispatcher with the box list's
    private bool Spatial(TriggerList tiles, TriggerList boxes, int actor, short x, short y, short priority) =>
        TileDispatch(world.Triggers.Head(tiles), actor, x, y, priority) || BoxDispatch(world.Triggers.Head(boxes), actor, x, y, priority);

    /// <summary>The tile dispatcher: the event's names and tile are set, then the first tile node of the list that matches runs.</summary>
    // orig: sub_13E47 exe 0x9247 trigger_dispatch_tile(head, actor, x, y, priority)
    internal bool TileDispatch(int head, int actor, short x, short y, short priority)
    {
        if (!Enabled)
        {
            return false;
        }
        Name(actor, actor, actor);
        return RunTile(head, x, y, priority);
    }

    /// <summary>The box dispatcher: the same prologue as the tile dispatcher, then the first box node that contains the tile.</summary>
    // orig: sub_13F8E exe 0x938E trigger_dispatch_box(head, actor, x, y, priority)
    internal bool BoxDispatch(int head, int actor, short x, short y, short priority)
    {
        if (!Enabled)
        {
            return false;
        }
        Name(actor, actor, actor);
        return RunBox(head, x, y, priority);
    }

    /// <summary>The tile matcher and runner: the first tile node from the head at the tile with enough priority runs its script; true when one ran.</summary>
    // the whole of sub_13EB9 exe 0x92B9 (TriggerTable.MatchTileFrom carries its orig citation): the match, then vm_run_gpl(chunk, entry, 1); its inputs are the
    // event cells 377B:0003 / DS:427A / 377B:0001 (checked against the original: differential world-hooks-v1)
    internal bool RunTile(int head, short x, short y, short priority) => Run(world.Triggers.MatchTileFrom(head, x, y, priority));

    /// <summary>The box matcher and runner: the first box node from the head that contains the tile with enough priority runs its script; true when one ran.</summary>
    // the whole of sub_14000 (TriggerTable.MatchBoxFrom carries its orig citation): the match, then vm_run_gpl(chunk, entry, 1); its inputs are the event cells 377B:0003 / DS:427A / 377B:0001
    internal bool RunBox(int head, short x, short y, short priority) => Run(world.Triggers.MatchBoxFrom(head, x, y, priority));

    /// <summary>The single-object matcher and runner: the first node from the head that waits for the id runs its script; true when one ran.</summary>
    // the whole of sub_14189 exe 0x9589 (TriggerTable.MatchKeyFrom carries its orig citation): its input is the event cell 377B:0005
    internal bool RunKey(int head, short id) => Run(world.Triggers.MatchKeyFrom(head, id));

    /// <summary>The use-with matcher and runner: the first node from the head that holds the pair, in either order, runs its script; true when one ran.</summary>
    // the whole of sub_13D8C exe 0x918C (TriggerTable.MatchPairFrom carries its orig citation): its inputs are the event cells 377B:0005 and DS:427C
    internal bool RunPair(int head, short first, short second) => Run(world.Triggers.MatchPairFrom(head, first, second));

    /// <summary>The event's names and the actor's tile.</summary>
    private void Name(int actor, int target, int second)
    {
        var registers = world.Registers;
        registers.EventActor = (short)actor;
        registers.Target = (short)target;
        registers.SecondTarget = (short)second;
        world.BindEventTile(actor);
    }

    // orig: sub_2A6F1 exe 0x1FAF1 (mapped by the gap audit: this reproduces it)
    private short ExternalId(int obj) => (short)world.Objects.ReadField((short)obj, ObjectStore.ExternalIdField);

    /// <summary>Runs a matched trigger's script; true when there was one, whatever the script does.</summary>
    // orig: vm_run_gpl(node chunk, node entry, 1) exe 0x97D1
    private bool Run(int node)
    {
        if (node == TriggerTable.End)
        {
            return false;
        }
        var (chunk, entry) = world.Triggers.Script(node);
        machine.Run(chunk, entry, ScriptMachine.Gpl);
        return true;
    }
}
