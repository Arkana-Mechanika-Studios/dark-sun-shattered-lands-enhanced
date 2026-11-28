using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World.Combat;

/// <summary>
/// The combat stepping of the active actor: after the arrival test, an actor with a route, moves left and a free next tile takes the
/// first step of it (its footprint moves on the map at once, the animation shows it), its movement points are spent, and one that
/// does not walk shows the standing pose of its facing.
/// </summary>
// orig: sub_26BB6 exe 0x1BFB6 (mechanical asm, seg_1587; the twin of NoncombatWalk's sub_26FC4), with sub_2CB3E exe 0x21F3E (the footprint
// of the walker, matched C) and sub_63726 exe 0x59106 (the movement points, mechanical asm ovl_156)
public sealed class CombatWalk(GameWorld world, CombatArrival arrival)
{
    /// <summary>The direction value that says the actor did not start a step.</summary>
    public const int NoDirection = 8;

    private const int Tries = 2;
    private const int MoveFloor = 10;

    // the direction vectors and selector entries are NoncombatWalk's (DS:2F52 / DS:2F5B, DS:1184, DS:118C);
    // orig: DS:055C (the movement cost of a step in each direction: 10 straight, 14 diagonal)
    private static readonly sbyte[] StepX = NoncombatWalk.StepX;
    private static readonly sbyte[] StepY = NoncombatWalk.StepY;
    private static readonly byte[] WalkEntry = NoncombatWalk.WalkEntry;
    private static readonly byte[] IdleEntry = NoncombatWalk.IdleEntry;
    private static readonly sbyte[] Cost = [10, 14, 10, 14, 10, 14, 10, 14];

    /// <summary>The movement points a step in a direction costs.</summary>
    public static int CostOf(int direction) => Cost[direction & 7];

    /// <summary>Takes the combat step of an actor (the one whose turn it is). Returns the direction it began a step in, or <see cref="NoDirection"/>.</summary>
    // orig: sub_26BB6 exe 0x1BFB6; the original reads the actor from DS:4979 and writes the direction through its argument
    // C: the arrival test runs first, every call; an order of another kind shows the standing pose; a step that is blocked even after the
    // re-plan (or the second try's success) still plays the standing selector of the first direction and spends the points of the
    // route's direction
    // DIVERGENCE: a route direction above 7 indexes the vector tables out of range in the original; here it is 0
    public int Walk(int actor)
    {
        var direction = NoDirection;
        var before = world.Engine.Input.CursorSource;
        arrival.Check(actor);
        // orig: sub_26BB6 reads the active actor DS:4979 again after the arrival test sub_2D089: an attack that ended combat in it restored the actor of before the fight
        // (sub_28BF2 sets DS:4979), and the rest of the step (the standing pose) is that actor's (the regional replay: the revived leader stands at the end of the fight)
        if (world.Engine.Input.CursorSource != before)
        {
            actor = (ushort)world.Engine.Input.CursorSource;
            if (actor >= ActorTable.Capacity)
            {
                return direction;
            }
        }
        var orders = world.Orders;
        var actors = world.Actors;
        var objects = world.Objects;
        var paths = world.Paths;
        var animations = world.Engine.Animations;
        var state = world.CombatState;
        if (orders.Kind(actor) is not (1 or 15 or 19))
        {
            Standing(actor);
            return direction;
        }
        if ((state.Actions(actor) & CombatState.HasMoves) == 0 || actors.VisibleIndex(actor) <= -1
            || objects.Entry(actor).Kind != ObjectKind.Combatant || (actors.Flags(actor) & ActorFlags.Moving) != 0
            || paths.Direction(actor) == PathTable.NoDirection)
        {
            return direction;
        }
        animations.Materialize(actor);
        if (actors.Animation(actor) < 0)
        {
            // orig: an actor without an animation loses its action permission word
            state.ActionWords[objects.Entry(actor).Index] = 0;
            return direction;
        }
        Footprint(actor);
        var (cachedX, cachedY) = actors.CachedPosition(actor);
        int x = cachedX >> 4, y = cachedY >> 4;
        var way = (sbyte)paths.Direction(actor);
        var builder = world.PathService.Builder;
        var blocked = true;
        var tries = 0;
        while (blocked && tries < Tries)
        {
            if (actor < PartyRoster.FirstNonPartyHandle)
            {
                PartyMarks(clear: true);
            }
            else
            {
                world.Placer.ClearFootprint(actor, (x, y));
            }
            var next = (sbyte)paths.Direction(actor);
            blocked = paths.Direction(actor) != PathTable.NoDirection
                && builder.Fit(x + StepX[Valid(next)], y + StepY[Valid(next)]) == -1;
            if (blocked)
            {
                world.PathService.Run(actor, true);
            }
            if (actor < PartyRoster.FirstNonPartyHandle)
            {
                PartyMarks(clear: false);
            }
            else
            {
                world.Placer.SetFootprint(actor, (x, y));
            }
            tries++;
        }
        int entry;
        if (tries == Tries || paths.Direction(actor) == PathTable.NoDirection)
        {
            entry = IdleEntry[Valid(way)];
        }
        else
        {
            world.Placer.ClearFootprint(actor, (x, y));
            var step = Valid((sbyte)paths.Direction(actor));
            // orig: sub_243CC's result on the next tile is not used
            world.Placer.SetFootprint(actor, (x + StepX[step], y + StepY[step]));
            entry = WalkEntry[step];
            actors.SetFlags(actor, (byte)(actors.Flags(actor) | ActorFlags.Moving));
        }
        var cache = animations.Cache ?? throw new ScriptUnsupportedException("The animation cache is not attached to the actor animations.");
        animations.SetCommand(actor, (byte)cache.Selector(actors.Animation(actor), entry));
        direction = (sbyte)paths.Direction(actor);
        if (direction < 8)
        {
            SpendMoves(actor, direction);
            SetFacing(actor, (short)direction);
        }
        // orig: the original goes on to read the command's movement bytes; every outcome ends the function
        return direction;
    }

    private static int Valid(sbyte direction) => direction is >= 0 and <= 7 ? direction : 0;

    // orig: exe 0x1C36E..0x1C40A: a combatant without a walk shows the standing pose of its stored facing
    private void Standing(int actor)
    {
        var actors = world.Actors;
        var animations = world.Engine.Animations;
        if (world.Objects.Entry(actor).Kind != ObjectKind.Combatant || actors.VisibleIndex(actor) <= -1 || (actors.Flags(actor) & ActorFlags.Moving) != 0)
        {
            return;
        }
        animations.Materialize(actor);
        var facing = Facing(actor);
        if (facing is < 0 or > 7)
        {
            facing = 0;
        }
        var cache = animations.Cache ?? throw new ScriptUnsupportedException("The animation cache is not attached to the actor animations.");
        var animation = actors.Animation(actor);
        if (animation < 0)
        {
            return;
        }
        var selector = cache.Selector(animation, IdleEntry[facing]);
        if (actors.Command(actor) != selector)
        {
            animations.SetCommand(actor, (byte)selector);
        }
    }

    /// <summary>Sets the walker's footprint size for the fit test.</summary>
    // orig: sub_2CB3E exe 0x21F3E (a 22-byte wrapper of sub_2CB54, which fills DS:1650 / 1652)
    public void Footprint(int actor)
    {
        var (half, depth) = ActorFootprint.Of(world.Objects, actor);
        world.PathService.Builder.SetFootprint(half, depth);
    }

    /// <summary>
    /// Spends the movement points of one step: the consecutive steps of an actor are counted, the cost of the direction comes off its
    /// moves left, and below 10 the moves are zeroed and the moves bit leaves the action permission word. Returns the action permission word.
    /// </summary>
    // orig: sub_63726 exe 0x59106 (the cost table is copied from DS:055C to the stack first); returns 8 for a handle that is not a combatant
    // BUG: the caller passes direction -1 when the route has no direction; the cost is then read from the byte below the local table,
    // the high byte of the saved handle (0 for handles below 256)
    // UNCERTAIN: directions above 7 would read the saved registers; they cost 0 here
    public int SpendMoves(int handle, int direction)
    {
        var state = world.CombatState;
        if ((ushort)handle >= CombatState.NoActor || world.Objects.Entry(handle).Kind != ObjectKind.Combatant)
        {
            return 8;
        }
        var pool = world.Objects.Entry(handle).Index;
        state.CycleCursor = CombatState.NoActor;
        if (state.LastStepper != handle)
        {
            state.LastStepper = (short)handle;
            state.StepCount = 0;
        }
        state.StepCount++;
        int cost = direction is >= 0 and <= 7 ? Cost[direction] : direction == -1 ? (sbyte)(handle >> 8) : 0;
        var moves = (short)(state.Moves(pool) - cost);
        state.SetMoves(pool, moves);
        if (moves < MoveFloor)
        {
            state.SetMoves(pool, 0);
            state.ActionWords[pool] &= unchecked((ushort)~CombatState.HasMoves);
        }
        return state.ActionWords[pool];
    }

    // orig: sub_2455D / sub_245A9 (NoncombatWalk.PartyMarks)
    private void PartyMarks(bool clear) => NoncombatWalk.PartyMarks(world, clear);

    private Span<byte> CombatBytes(int record)
    {
        var pool = world.Objects.Pool(ObjectKind.Combatant) ?? throw new ScriptUnsupportedException("The Combatant pool is not loaded.");
        return pool.AsSpan(record * world.Objects.Layout.Stride(ObjectKind.Combatant));
    }

    private short CombatWord(int record, int offset) => BinaryPrimitives.ReadInt16LittleEndian(CombatBytes(record)[offset..]);

    private short Facing(int actor) => CombatWord(world.Objects.Entry(actor).Index, CombatRecords.Facing);

    private void SetFacing(int actor, short facing) =>
        BinaryPrimitives.WriteInt16LittleEndian(CombatBytes(world.Objects.Entry(actor).Index)[CombatRecords.Facing..], facing);
}
