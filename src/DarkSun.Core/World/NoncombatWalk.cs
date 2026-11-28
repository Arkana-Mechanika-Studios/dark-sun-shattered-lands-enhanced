using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

/// <summary>
/// The noncombat processing of the active actors: the rolling update pass, then each actor of the active list that has a route
/// takes the first step of its next tile (its footprint moves on the map at once; the animation walks the pixels), and one without
/// an order shows its idle animation for its facing.
/// </summary>
// orig: world_update_noncombat sub_26FC4 exe 0x1C3C4 (named symbolic assembly, read from the disassembly; the maintainers' notes (not published)
// "The main loop"), with the footprint marking sub_2CAE9 exe 0x21EE9 / sub_2CA68 exe 0x21E68 (ActorPlacer), the party-only
// marking sub_2455D exe 0x1995D and sub_245A9 exe 0x199A9, and the footprint fit sub_2B27B exe 0x2067B (RouteBuilder.Fit)
public sealed class NoncombatWalk(GameWorld world, ActorUpdatePass pass, Func<bool> running, Func<short> activeActor)
{
    /// <summary>The direction value that says the selected actor did not start a step.</summary>
    public const int NoDirection = 8;

    private const int Tries = 2;
    private const int PixelsPerStep = 4;

    // orig: the byte tables at DS:2F52 (x) and DS:2F5B (y), the direction vectors; DS:1184, the command selector index of a walk;
    // DS:118C, the selector index of the idle animation of a facing
    internal static readonly sbyte[] StepX = [0, 1, 1, 1, 0, -1, -1, -1];
    internal static readonly sbyte[] StepY = [-1, -1, 0, 1, 1, 1, 0, -1];
    internal static readonly byte[] WalkEntry = [1, 7, 9, 15, 17, 23, 25, 31];
    internal static readonly byte[] IdleEntry = [0, 8, 8, 8, 16, 24, 24, 24];

    /// <summary>
    /// Runs the rolling pass and the walk over the active list. Returns the direction in which the active actor (the one the view
    /// follows) began a step, or <see cref="NoDirection"/>.
    /// </summary>
    // orig: sub_26FC4 exe 0x1C3C4 (the pointer argument receives the direction)
    public int Run()
    {
        pass.Run(ActorUpdatePass.Rolling);
        var direction = NoDirection;
        var orders = world.Orders;
        for (int slot = orders.Head; slot != -1; slot = (sbyte)orders.Next(slot))
        {
            if (!running())
            {
                break;
            }
            if (orders.Kind(slot) is OrderKind.Flee or 10 or OrderKind.Follow or OrderKind.Go or OrderKind.Coordinate or OrderKind.Hunt or 19)
            {
                Walk(slot, ref direction);
            }
            else
            {
                Idle(slot);
            }
        }
        return direction;
    }

    // orig: exe 0x1C3F2..0x1C660
    private void Walk(int slot, ref int direction)
    {
        var actors = world.Actors;
        var objects = world.Objects;
        var paths = world.Paths;
        var animations = world.Engine.Animations;
        if (actors.VisibleIndex(slot) <= -1 || objects.Entry(slot).Kind != ObjectKind.Combatant
            || (actors.Flags(slot) & (ActorFlags.Moving | ActorFlags.Hidden)) != 0 || paths.Direction(slot) == PathTable.NoDirection)
        {
            return;
        }
        animations.Materialize(slot);
        var builder = world.PathService.Builder;
        var (half, depth) = ActorFootprint.Of(objects, slot);
        builder.SetFootprint(half, depth);
        var (cachedX, cachedY) = actors.CachedPosition(slot);
        int x = cachedX >> 4, y = cachedY >> 4;
        var blocked = true;
        var tries = 0;
        while (blocked && tries < Tries)
        {
            if (slot < PartyRoster.FirstNonPartyHandle)
            {
                PartyMarks(world, clear: true);
            }
            else
            {
                world.Placer.ClearFootprint(slot, (x, y));
            }
            var way = paths.Direction(slot);
            blocked = way != PathTable.NoDirection && builder.Fit(x + StepX[(sbyte)way], y + StepY[(sbyte)way]) == -1;
            if (blocked)
            {
                world.PathService.Run(slot, true);
            }
            if (slot < PartyRoster.FirstNonPartyHandle)
            {
                PartyMarks(world, clear: false);
            }
            else
            {
                world.Placer.SetFootprint(slot, (x, y));
            }
            tries++;
        }
        if (tries == Tries || paths.Direction(slot) == PathTable.NoDirection)
        {
            return;
        }
        var facing = (sbyte)paths.Direction(slot);
        if (facing is < 0 or > 7)
        {
            facing = 0;
        }
        var cache = animations.Cache ?? throw new ScriptUnsupportedException("The animation cache is not attached to the actor animations.");
        var animation = actors.Animation(slot);
        if (animation < 0)
        {
            return;
        }
        var entry = WalkEntry[facing];
        var selector = cache.Selector(animation, entry);
        var command = Command(cache, animation, selector);
        if ((sbyte)command[3] != StepX[facing] * PixelsPerStep || (sbyte)command[4] != StepY[facing] * PixelsPerStep)
        {
            // the animation has no walk of four pixels in this direction: the actor is marked busy and does not move
            actors.SetFlags(slot, (byte)(actors.Flags(slot) | ActorFlags.Moving));
            return;
        }
        world.Placer.ClearFootprint(slot, (x, y));
        var (nextX, nextY) = (x + StepX[facing], y + StepY[facing]);
        world.Placer.SetFootprint(slot, (nextX, nextY));
        SetCombatFacing(slot, (short)facing);
        actors.SetFlags(slot, (byte)(actors.Flags(slot) | ActorFlags.Moving));
        animations.SetCommand(slot, (byte)selector);
        if (activeActor() == slot)
        {
            direction = (sbyte)paths.Direction(slot);
        }
    }

    // orig: exe 0x1C71C..0x1C7A5: an actor with no walk shows the idle animation of its facing
    private void Idle(int slot)
    {
        var actors = world.Actors;
        if (world.Objects.Entry(slot).Kind != ObjectKind.Combatant || actors.VisibleIndex(slot) <= -1 || (actors.Flags(slot) & ActorFlags.Moving) != 0)
        {
            return;
        }
        var facing = CombatFacingOf(slot);
        if (facing is < 0 or > 7)
        {
            facing = 0;
        }
        var animations = world.Engine.Animations;
        animations.Materialize(slot);
        var cache = animations.Cache ?? throw new ScriptUnsupportedException("The animation cache is not attached to the actor animations.");
        var animation = actors.Animation(slot);
        if (animation < 0)
        {
            return;
        }
        var selector = cache.Selector(animation, IdleEntry[facing]);
        if (actors.Command(slot) != selector)
        {
            animations.SetCommand(slot, (byte)selector);
        }
    }

    // the command record a selector names in the animation's stream
    private static byte[] Command(AnimationCache cache, int slot, int index)
    {
        var stream = cache.Commands(slot);
        var record = new byte[8];
        if (stream is not null && (index + 1) * 8 <= stream.Length)
        {
            Array.Copy(stream, index * 8, record, 0, 8);
        }
        return record;
    }

    // orig: sub_2455D exe 0x1995D (clear flags 20 and 40 at the four party tiles) and sub_245A9 exe 0x199A9 (set them for the living members);
    // a member of kind 2 that is not hidden only
    internal static void PartyMarks(GameWorld world, bool clear)
    {
        var tiles = world.Placer.PartyTiles;
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            var (kind, index) = world.Objects.Entry(member);
            if (kind != ObjectKind.Combatant || (world.Actors.Flags(member) & ActorFlags.Hidden) != 0)
            {
                continue;
            }
            if (clear)
            {
                RegionGrid.ClearFlag(world.Map, tiles[member].X, tiles[member].Y, ActorPlacer.OccupiedMask);
            }
            else if (CombatWord(world, index, 0) > 0)
            {
                RegionGrid.SetFlag(world.Map, tiles[member].X, tiles[member].Y, ActorPlacer.OccupiedMask);
            }
        }
    }

    private short CombatWord(int record, int offset) => CombatWord(world, record, offset);

    private static short CombatWord(GameWorld world, int record, int offset)
    {
        var pool = world.Objects.Pool(ObjectKind.Combatant) ?? throw new ScriptUnsupportedException("The Combatant pool is not loaded.");
        return System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(pool.AsSpan(record * world.Objects.Layout.Stride(ObjectKind.Combatant) + offset));
    }

    private short CombatFacingOf(int slot) => CombatWord(world.Objects.Entry(slot).Index, CombatRecords.Facing);

    private void SetCombatFacing(int slot, short facing)
    {
        var pool = world.Objects.Pool(ObjectKind.Combatant)!;
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(
            pool.AsSpan(world.Objects.Entry(slot).Index * world.Objects.Layout.Stride(ObjectKind.Combatant) + CombatRecords.Facing), facing);
    }
}
