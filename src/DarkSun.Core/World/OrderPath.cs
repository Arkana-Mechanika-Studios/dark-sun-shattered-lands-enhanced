using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

/// <summary>
/// The order path service: for an actor with an order it plans the route to the order's tile (or to the tile next to its target),
/// and each time it is run again takes the next step of that route as the actor's direction, telling the move event when the actor
/// stands on a new tile. The route is kept in the actor's path record as up to 16 direction steps.
/// </summary>
// orig: actor_run_order_path sub_2ABAF exe 0x1FFAF (named symbolic assembly, ported from the disassembly and checked against the
// original's code on random worlds), with the best-tile search sub_2CF39 exe 0x22339 and the flee tile search sub_2CD26 exe 0x22126
// (named symbolic assembly), the cell snapshot sub_2C9AA exe 0x21DAA and its restore sub_2CA2E exe 0x21E2E and the footprint distance
// sub_2CC45 exe 0x22045 (matched); tests: MovementTests, ActorReplayTests
public sealed class OrderPath(ObjectStore objects, ActorTable actors, OrderTable orders, PathTable paths, OrderSlotResolver resolver,
    WorldRegisters registers, DistanceWork distance, Func<RegionGrid?> map, Func<uint> clock, Func<IMovementHost> host, Func<GameWorld>? game = null)
{
    private const int FreeAttackStatus = 0x3FF;

    /// <summary>The order mark of an actor's flags that stops the service: it does nothing for such an actor.</summary>
    // orig: the 0x20 bit of the actor record's first byte (placing an actor clears it)
    private const byte BusyFlag = 0x20;

    private const int FarDistance = 0x18;
    private const int FarPlanTicks = 0x20;
    private const int PlanNodes = RouteFrame.PlanCapacity;
    private const int RouteNodes = RouteFrame.RouteCapacity;
    private const int NoDirection = PathTable.NoDirection;
    private const int Unlimited = 999;
    private const int MovedDefault = 2;

    private readonly RouteFrame _frame = new();
    private RouteBuilder? _builder;

    /// <summary>The planning memory of the last run; whatever it holds that a run did not write is read as it is.</summary>
    public RouteFrame Frame => _frame;

    /// <summary>The route builder (its tile test uses the footprint of the actor of the last run).</summary>
    public RouteBuilder Builder => _builder ??= new RouteBuilder(_frame, map);

    /// <summary>When a far route was last planned; a second one for an actor from slot 4 up, further than 24 tiles, waits 32 ticks.</summary>
    // orig: dword DS:164C, read against the clock DS:11D6
    public uint LastFarPlan { get; set; }

    /// <summary>The direction the selected actor walks in, for the host's walking animation (-1 and 0..7).</summary>
    // orig: word DS:165B
    public short SelectedDirection { get; set; }

    /// <summary>The distance of a far route that is not known (an uninitialised local of the original); only its being above 24 matters.</summary>
    // UNCERTAIN: actor_run_order_path reads this local after paths that never set it; its stack contents are not knowable
    public int UnknownDistance { get; set; }

    /// <summary>
    /// What actor_issue_order leaves in that local's stack word for the run it starts: a hostile order (Hunt, slot 5 up) has just written the
    /// allegiance field through sub_1838A, whose memcpy call pushes the field's far address last, at the stack word that is the run's
    /// bp-0x10; its high word is a segment, far above the 24 tiles of a far route. Null for every other run (the word keeps what it held).
    /// </summary>
    // orig: actor_issue_order exe 0x1F86A: the call sub_1838A(slot, 0x4A, 2) at 0x1F92E and its memcpy of the field (exe 0xD78A..0xD86A, `push large [bp+dest]`
    // at 0xD847) lie at the stack depth of the call to actor_run_order_path at 0x1F968, whose `farDistance` is [bp-0x10] (read at exe 0x203EB..0x203EE)
    // C: the segment is the combat pool's, 0x77BD in the native regeneration stages' reads (GameWorld.FieldSegmentResidue); that it reads as above 24 (a signed word)
    // is what the recorded sessions gpl213/gpl214 show: they wait at idle01 only with it
    public int? FieldResidue { get; set; }

    // the stack slot of that local between runs (null until a run measured a distance)
    private int? _staleFarDistance;

    /// <summary>The tile an order of an unknown kind steers to (two uninitialised locals of the original).</summary>
    // UNCERTAIN: a kind outside 1, 10, 11, 13, 15, 17, 18, 19 leaves the destination locals unset in the original
    public (short X, short Y) UnknownDestination { get; set; }

    /// <summary>
    /// Per combat record, whether its combatant may still react to a party member that walks away (a byte array the combat code keeps).
    /// </summary>
    // orig: the byte array at 3931:0231 indexed by combat record (read when moving in combat)
    // UNCERTAIN: nothing is known of who sets it; it is read only by the combat branch, which stops at its first use
    public byte[] Reactions { get; } = new byte[0x2A];

    /// <summary>
    /// Runs the service for an actor: resolves its order slot, plans or continues its route, and sets its path record's direction.
    /// Returns the actor's slot (the actor itself when no order slot could be given to it).
    /// </summary>
    /// <param name="initialize">plan afresh: the retained direction is forgotten</param>
    // orig: actor_run_order_path exe 0x1FFAF
    // C: the actor's tile is its cached position >> 4 (unsigned); tile and order words are 16 bits
    public int Run(int actor, bool initialize)
    {
        var slot = resolver.Resolve(actor);
        if (slot >= OrderTable.Slots || (actors.Flags(slot) & BusyFlag) != 0)
        {
            return Leave(slot, 0, pathKnown: false);
        }
        var (cachedX, cachedY) = actors.CachedPosition(slot);
        var (x, y) = ((short)(cachedX >> 4), (short)(cachedY >> 4));
        var (half, depth) = ActorFootprint.Of(objects, slot);
        Builder.SetFootprint(half, depth);
        var snapshot = 0;
        if (initialize || (sbyte)paths.Direction(slot) < 0)
        {
            paths.SetDirection(slot, PathTable.NoDirection);
            snapshot = Snapshot(slot, x, y);
        }
        else
        {
            var mode = MovedDefault;
            if (slot < PartyRoster.FirstNonPartyHandle)
            {
                mode = registers.SelectedActor == slot ? 0 : 1;
            }
            registers.Target = (short)slot;
            host().Moved(slot, x, y, mode);
            snapshot = Snapshot(slot, x, y);
            if (registers.InCombat && CombatReactions(slot, out var outcome))
            {
                // orig: exe 0x201A6..0x201E6: the move is given up and the actor's route direction cleared; a mover that is gone or no longer in
                // condition leaves the service with 9999 and name 0x20 at 4
                paths.SetDirection(slot, NoDirection);
                return outcome == ObjectStore.NoObject ? outcome : Leave(slot, snapshot, pathKnown: true);
            }
        }
        if (NextStep(slot))
        {
            return Leave(slot, snapshot, pathKnown: true);
        }
        Plan(slot, x, y);
        return Leave(slot, snapshot, pathKnown: true);
    }

    // orig: the step read at exe 0x201E9..0x2022F: the next direction of the route, when the actor has one
    private bool NextStep(int slot)
    {
        if (paths.Direction(slot) == NoDirection)
        {
            return false;
        }
        var cursor = (sbyte)paths.Cursor(slot);
        if (cursor >= PathTable.StepCapacity)
        {
            return false;
        }
        var step = (sbyte)paths.Step(slot, cursor);
        if (step is < 0 or >= 8)
        {
            return false;
        }
        paths.SetDirection(slot, (byte)step);
        paths.SetCursor(slot, (byte)(paths.Cursor(slot) + 1));
        return true;
    }

    // orig: exe 0x2022F..0x205F1: plan the route for the order's kind, and take its first step
    private void Plan(int slot, short x, short y)
    {
        var planFailed = false;
        var shortenFailed = false;
        // orig: the uninitialised local keeps what the call before it left in that stack slot: the last far distance a run measured (the recording of recorded-session stage 4 needs it above 24
        // at the frame where the tick clock first passes the plan window, so that the far plan is noted and the next frames wait)
        var farDistance = FieldResidue ?? _staleFarDistance ?? UnknownDistance;
        var kind = orders.Kind(slot);
        var (destX, destY) = UnknownDestination;
        switch (kind)
        {
            case OrderKind.Flee or OrderKind.Follow or OrderKind.Go or OrderKind.Hunt or 10 or 19:
                var target = orders.Target(slot);
                if (kind == OrderKind.Flee || !BestTileNear(target, slot, out destX, out destY))
                {
                    var (targetX, targetY) = actors.CachedPosition(target);
                    (destX, destY) = ((short)(targetX >> 4), (short)(targetY >> 4));
                }
                if (kind == OrderKind.Flee)
                {
                    Flee(x, y, ref destX, ref destY);
                    paths.SetDestination(slot, -1, paths.Destination(slot).Y);
                }
                break;
            case OrderKind.Coordinate:
                (destX, destY) = (orders.Target(slot), BinaryPrimitives.ReadInt16LittleEndian(orders.Record(slot)[2..]));
                break;
            case OrderKind.Wait:
                paths.SetDirection(slot, PathTable.NoDirection);
                return;
        }
        if (destX == x && destY == y)
        {
            paths.SetDirection(slot, PathTable.NoDirection);
            return;
        }
        bool again;
        do
        {
            var unreachable = false;
            var arrived = false;
            if (paths.Destination(slot) != (destX, destY))
            {
                if (planFailed && paths.Start(slot) == (x, y))
                {
                    Cancel(slot, kind);
                    return;
                }
                paths.SetDestination(slot, destX, destY);
                paths.SetStart(slot, x, y);
                paths.SetWalked(slot, 0);
            }
            if (!registers.InCombat && slot >= PartyRoster.FirstNonPartyHandle && clock() - LastFarPlan < FarPlanTicks
                && (_staleFarDistance = farDistance = GameWorld.Distance(x, y, destX, destY, distance)) > FarDistance)
            {
                // a far route was planned just now: this order waits (a negative kind) for the update pass
                paths.SetDirection(slot, PathTable.NoDirection);
                orders.SetKind(slot, (short)-kind);
                return;
            }
            if (Build(slot, destX, destY) != 0)
            {
                paths.SetDestination(slot, -1, paths.Destination(slot).Y);
                (unreachable, planFailed) = (true, true);
            }
            else
            {
                var reach = Builder.Shorten(x, y);
                if (reach > 0)
                {
                    Builder.Orient();
                }
                else
                {
                    if (shortenFailed)
                    {
                        Cancel(slot, kind);
                        return;
                    }
                    shortenFailed = unreachable = true;
                    paths.SetDestination(slot, -1, paths.Destination(slot).Y);
                }
                if (!unreachable && _frame.Route(reach, 0) == x && _frame.Route(reach, 1) == y)
                {
                    paths.SetWalked(slot, (short)(paths.Walked(slot) + reach));
                    if (orders.Target(slot) == x && BinaryPrimitives.ReadInt16LittleEndian(orders.Record(slot)[2..]) == y)
                    {
                        arrived = true;
                        paths.SetDirection(slot, PathTable.NoDirection);
                    }
                    else
                    {
                        unreachable = true;
                    }
                }
                if (!unreachable && !arrived)
                {
                    CopySteps(slot, destX, destY);
                }
            }
            again = unreachable && !arrived;
        }
        while (again);
        if ((sbyte)paths.Direction(slot) >= 8)
        {
            paths.SetDirection(slot, PathTable.NoDirection);
        }
        if ((sbyte)paths.Direction(slot) > -1 && slot >= PartyRoster.FirstNonPartyHandle && farDistance > FarDistance)
        {
            LastFarPlan = clock();
        }
    }

    // orig: exe 0x20363: the plan failed twice at the same place; a walk to a tile is given up
    private void Cancel(int slot, int kind)
    {
        paths.SetDirection(slot, PathTable.NoDirection);
        if (kind == OrderKind.Coordinate)
        {
            orders.SetKind(slot, OrderKind.None);
        }
    }

    // orig: the route attempts at exe 0x2041F..0x20469: the first with the wall followers' half steps, the second without
    private int Build(int slot, short destX, short destY)
    {
        Builder.Attempts = 1;
        var result = -1;
        while (Builder.Attempts >= 0 && result != 0)
        {
            var (startX, startY) = paths.Start(slot);
            result = Builder.Build(startX, startY, destX, destY, PlanNodes, 1, RouteNodes, paths.Walked(slot));
            Builder.Attempts--;
        }
        return result;
    }

    // orig: exe 0x20536..0x205A1: the shortened route's directions become the path record's direction and its 15 steps
    private void CopySteps(int slot, short destX, short destY)
    {
        paths.SetCursor(slot, 0);
        paths.SetDirection(slot, (byte)_frame.Output(0, 2));
        var node = 1;
        for (; node < PathTable.StepCapacity; node++)
        {
            paths.SetStep(slot, node - 1, (byte)_frame.Output(node, 2));
        }
        paths.SetStep(slot, node - 1, 0xFF);
        // C: the sixteenth output node may lie past the shortened route: it is read as the frame holds it
        if (node > 1 && _frame.Output(node - 1, 0) == destX && _frame.Output(node - 1, 1) == destY)
        {
            paths.SetStep(slot, node - 2, 0xFF);
        }
    }

    /// <summary>
    /// The tile next to the target actor, outside its footprint box, that fits the walker and is nearest to it; false when there is none.
    /// </summary>
    // orig: sub_2CF39 exe 0x22339 (named symbolic assembly): it first sets the walker's footprint (sub_2CB3E(walker): DS:1650 / 1652), then
    // reads the target's (sub_2CB54)
    public bool BestTileNear(int target, int slot, out short bestX, out short bestY)
    {
        (bestX, bestY) = (0, 0);
        var found = false;
        var best = Unlimited;
        var (half, depth) = ActorFootprint.Of(objects, slot);
        Builder.SetFootprint(half, depth);
        var (targetHalf, targetDepth) = ActorFootprint.Of(objects, target);
        var (tx, ty) = Tile(target);
        var (sx, sy) = Tile(slot);
        for (var x = tx - targetHalf - 1 - half; x <= tx + targetHalf + half + 1; x++)
        {
            for (var y = ty + depth + 1; y >= ty - targetDepth - 1; y--)
            {
                var inside = tx - targetHalf - half <= x && tx + targetHalf + half >= x && ty - targetDepth <= y && ty + depth >= y;
                if (inside || Builder.Fit(x, y) != 0)
                {
                    continue;
                }
                var tileDistance = GameWorld.Distance(x, y, sx, sy, distance);
                if (tileDistance < best)
                {
                    (bestX, bestY) = ((short)x, (short)y);
                    best = tileDistance;
                    found = true;
                }
            }
        }
        return found;
    }

    /// <summary>The tile within four of the walker that fits it and is furthest from a threat; the walker's own tile when none is further.</summary>
    // orig: sub_2CD26 exe 0x22126 (named symbolic assembly)
    private void Flee(short fromX, short fromY, ref short threatX, ref short threatY)
    {
        var (half, depth) = Builder.Footprint;
        var (dangerX, dangerY) = (threatX, threatY);
        (threatX, threatY) = (fromX, fromY);
        var farthest = GameWorld.Distance(fromX, fromY, dangerX, dangerY, distance);
        for (var x = fromX - 4; x <= fromX + 4; x++)
        {
            for (var y = fromY + 4; y >= fromY - 6; y--)
            {
                var inside = fromX - half <= x && fromX + half >= x && fromY - depth <= y && fromY + depth >= y;
                if (inside)
                {
                    continue;
                }
                var tileDistance = GameWorld.Distance(dangerX, dangerY, x, y, distance);
                if (tileDistance > farthest && Builder.Fit(x, y) == 0)
                {
                    (threatX, threatY) = ((short)x, (short)y);
                    farthest = tileDistance;
                }
            }
        }
    }

    /// <summary>
    /// The footprint cells of the actor that other combatants block, noted and cleared so that the actor does not block its own route:
    /// the cells with flag 40, up to the frame's room. Returns how many.
    /// </summary>
    // orig: sub_2C9AA exe 0x21DAA matched
    private int Snapshot(int slot, short x, short y)
    {
        var (half, depth) = Builder.Footprint;
        var count = 0;
        for (var side = -half; side <= half; side++)
        {
            for (var up = 0; up <= depth; up++)
            {
                if (RegionGrid.GetFlag40(map(), x + side, y - up) == 0)
                {
                    continue;
                }
                RegionGrid.ClearFlag(map(), x + side, y - up, ActorPlacer.OccupiedMask);
                (_frame.Snapshot(count, 0), _frame.Snapshot(count, 1)) = ((short)(x + side), (short)(y - up));
                count++;
            }
        }
        return count;
    }

    // orig: sub_2CA2E exe 0x21E2E matched
    private void Restore(int count)
    {
        for (var entry = 0; entry < count; entry++)
        {
            RegionGrid.SetFlag(map(), _frame.Snapshot(entry, 0), _frame.Snapshot(entry, 1), ActorPlacer.OccupiedMask);
        }
    }

    /// <summary>
    /// In combat an actor that walks away from an adjacent enemy that may still react gives it a free attack: the enemy's attack list goes
    /// into the shared buffer, its status is set to all bits and sub_62639 resolves its attack on the mover. The first mover who has lost
    /// its moves ends the scan; true when that happened (the mover is then out of the service, or it just stops).
    /// </summary>
    /// <param name="outcome">the slot the service goes on with: the actor's own, or 9999 when it is gone or no longer in condition (name 0x20 is then 4)</param>
    // orig: exe 0x200B5..0x201E6, the loop over the combatants calling sub_2BACD, sub_63876, sub_62639 and sub_636D2
    // BUG: sub_636D2 takes a handle, and the original passes the combat record's index for the enemy and the mover; they agree only where
    // the handle and the index are equal
    private bool CombatReactions(int slot, out int outcome)
    {
        outcome = slot;
        if (ActorFootprint.Character(objects, slot) is null)
        {
            return false;
        }
        var own = objects.Entry(slot).Index;
        for (var other = 0; other < OrderTable.Slots; other++)
        {
            if (ActorFootprint.Character(objects, other) is null)
            {
                continue;
            }
            var record = objects.Entry(other).Index;
            if (CombatByte(record, CombatRecords.Status) != 1 || Reactions[record] == 0
                || CombatByte(record, CombatRecords.Allegiance) == CombatByte(own, CombatRecords.Allegiance)
                || FootprintDistance(other, slot) > 1)
            {
                continue;
            }
            var world = game?.Invoke() ?? throw new ScriptUnsupportedException("The free attack needs the world's attack resolution.");
            var attacks = world.Attacks;
            attacks.SharedList.Collect(world, other);
            world.CombatState.GrantActions(other, FreeAttackStatus);
            attacks.Resolve(other, slot, attacks.SharedList, 1);
            // FIX(actor_run_order_path-reaction-index): sub_636D2 is given the enemy's and the mover's handles, not their combat record indices
            var (enemyKey, moverKey) = ReactionActors(other, record, slot, own, world.Fixed);
            if (world.CombatState.Actions(enemyKey) == 0)
            {
                Reactions[record] = 0;
            }
            if ((world.CombatState.Actions(moverKey) & 1) != 0)
            {
                continue;
            }
            if (objects.Entry(slot).Kind == ObjectKind.None || (sbyte)CombatByte(own, CombatRecords.Status) > 1)
            {
                outcome = ObjectStore.NoObject;
                registers.Mode = 4;
            }
            return true;
        }
        return false;
    }

    // C: the original step of CombatReactions (see its BUG): the combat record indices in the Classic mode, the handles in the Fixed mode
    internal static (int Enemy, int Mover) ReactionActors(int enemyHandle, int enemyRecord, int moverHandle, int moverRecord, bool fixedMode) =>
        fixedMode ? (enemyHandle, moverHandle) : (enemyRecord, moverRecord);

    // orig: sub_2CC45 exe 0x22045 matched: the least distance between a cell of one actor's footprint and a cell of the other's
    public int FootprintDistance(int first, int second)
    {
        var (halfA, depthA) = ActorFootprint.Of(objects, first);
        var (halfB, depthB) = ActorFootprint.Of(objects, second);
        var (ax, ay) = Tile(first);
        var (bx, by) = Tile(second);
        var least = Unlimited;
        for (var i = -halfA; i <= halfA; i++)
        {
            for (var j = 0; j <= depthA; j++)
            {
                for (var k = -halfB; k <= halfB; k++)
                {
                    for (var m = 0; m <= depthB; m++)
                    {
                        least = Math.Min(least, GameWorld.Distance(ax + i, ay - j, bx + k, by - m, distance));
                    }
                }
            }
        }
        return least;
    }

    /// <summary>The least distance between a cell of an actor's footprint and a tile.</summary>
    // orig: sub_2CBC4 exe 0x21FC4 (the distance of exe 0xDD8C per cell, the footprint of sub_2CB54)
    public int FootprintToTile(int actor, int tileX, int tileY)
    {
        var (half, depth) = ActorFootprint.Of(objects, actor);
        var (x, y) = Tile(actor);
        var least = GameWorld.OutOfRange;
        for (var across = -half; across <= half; across++)
        {
            for (var up = 0; up <= depth; up++)
            {
                least = Math.Min(least, GameWorld.Distance(x + across, y - up, tileX, tileY, distance));
            }
        }
        return least;
    }

    private byte CombatByte(int record, int offset) =>
        objects.Pool(ObjectKind.Combatant)![record * objects.Layout.Stride(ObjectKind.Combatant) + offset];

    private (int X, int Y) Tile(int actor)
    {
        var (x, y) = actors.CachedPosition(actor);
        return (x >> 4, y >> 4);
    }

    // orig: exe 0x205F1..0x20654: the selected actor's direction for the host, and the cells' restoration for a living combatant
    private int Leave(int slot, int snapshot, bool pathKnown)
    {
        if (pathKnown && registers.SelectedActor == slot && paths.Direction(slot) != NoDirection)
        {
            SelectedDirection = (sbyte)paths.Direction(slot);
        }
        var (kind, index) = objects.Entry(slot);
        if (kind == ObjectKind.Combatant && BinaryPrimitives.ReadInt16LittleEndian(
                objects.Pool(ObjectKind.Combatant)!.AsSpan(index * objects.Layout.Stride(ObjectKind.Combatant) + CombatRecords.HitPoints)) > 0)
        {
            Restore(snapshot);
        }
        return slot;
    }
}
