using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World.Combat;

/// <summary>
/// The combat movement of an animation command, used when the animations are off (DS:11AC = 0): the actor shows the standing pose of
/// its facing and jumps a whole tile (16 pixels) in that direction in one tick instead of sliding four pixels at a time.
/// </summary>
// orig: sub_2FE55 exe 0x25255 (mechanical asm, seg_1df3), chosen by sub_302D9 exe 0x256D9 for a combatant whose command moves; a failure leaves
// its reason in DS:1F7C
// DIVERGENCE: the bitmap cache's "resident" test (sub_30xxx exe 0x25D6A, flag 2 of the slot record) is not modelled; a bitmap with a slot is resident
public sealed class CombatAnimationStep(GameWorld world)
{
    private const byte VisibleHidden = 0x80;
    private const int FirstActorAbove = 4;
    private const int RoutineKindHide = 0x0B;

    private static readonly sbyte[] StepX = [0, 1, 1, 1, 0, -1, -1, -1];
    private static readonly sbyte[] StepY = [-1, -1, 0, 1, 1, 1, 0, -1];
    private static readonly byte[] IdleEntry = [0, 8, 8, 8, 16, 24, 24, 24];

    /// <summary>Why the last call stopped without moving: 1 animations disabled, 2 bad direction, 3 bad actor, 4 no animation, 5 bitmap not resident, 6 frame missing, 7 off the map; 0 none.</summary>
    // orig: word DS:1F7C
    public int Failure { get; private set; }

    /// <summary>Moves an actor <paramref name="pixels"/> pixels in a direction, showing the standing pose of that direction.</summary>
    // orig: sub_2FE55 (actor, direction, pixels)
    public void Move(int actor, int direction, int pixels)
    {
        var animations = world.Engine.Animations;
        var actors = world.Actors;
        var visible = world.Resolver.Visible;
        var bitmaps = world.Bitmaps;
        if (!animations.CommandsEnabled)
        {
            Failure = 1;
            return;
        }
        if (direction is < 0 or > 7)
        {
            Failure = 2;
            return;
        }
        if (actor >= ActorTable.Capacity)
        {
            Failure = 3;
            return;
        }
        if ((actors.Flags(actor) & ActorFlags.Alternate) != 0)
        {
            bitmaps.Prepare(visible.Owner(actors.VisibleIndex(actor)), true, 0);
            actors.SetFlags(actor, (byte)(actors.Flags(actor) & ~ActorFlags.Alternate));
        }
        animations.Materialize(actor);
        if (actors.Animation(actor) < 0)
        {
            Failure = 4;
            return;
        }
        var cache = animations.Cache ?? throw new ScriptUnsupportedException("The animation cache is not attached to the actor animations.");
        var animation = actors.Animation(actor);
        var selector = cache.Selector(animation, IdleEntry[direction]);
        animations.SetCommand(actor, (byte)selector);
        var command = AnimationStepping.Command(cache, animation, selector);
        if (command[0] != 0xFF)
        {
            if (actors.BitmapSlot(actor) != -1)
            {
                var slot = actors.BitmapSlot(actor);
                if (command[0] >= bitmaps.FrameCount(slot))
                {
                    Failure = 6;
                    Release(actor);
                    return;
                }
                actors.SetBitmapFrame(actor, command[0]);
                var (width, height) = bitmaps.FrameBytes(slot, command[0]);
                actors.SetBitmapSize(actor, width, height);
            }
            var owner = visible.Owner(actors.VisibleIndex(actor));
            if (world.Objects.Entry(owner).Kind == ObjectKind.Combatant && actors.BitmapSlot(actor) != -1)
            {
                var (width, height) = actors.BitmapSize(actor);
                actors.SetAnchor(actor, (sbyte)(width / 2), height);
            }
            else
            {
                actors.SetAnchor(actor, (sbyte)command[5], (sbyte)command[6]);
            }
            var (x, y) = actors.CachedPosition(actor);
            actors.SetCachedPosition(actor, (ushort)(x + StepX[direction] * pixels), (ushort)(y + StepY[direction] * pixels));
            var index = actors.VisibleIndex(actor);
            var record = world.Placer.Resync(actor, visible.Get(index));
            actors.SetVisibleIndex(actor, (short)visible.Place(index, record, visible.Count, actors));
            var (spriteX, spriteY) = actors.SpriteOrigin(actor);
            if (spriteX < -0x40 || spriteY < -0x40 || spriteX > 0x800 || spriteY > 0x620)
            {
                Failure = 7;
                Release(actor);
                return;
            }
            actors.SetFlags(actor, (byte)(actors.Flags(actor) | ActorFlags.Moving));
        }
        // orig: an ordinary actor (not one of the first five, not hiding) that moves outside combat waits 16 ticks before its next command
        if (actor > FirstActorAbove && KindOf(actor) != RoutineKindHide && !world.Registers.InCombat)
        {
            actors.SetAnimationState(actor, 0x10);
            actors.SetAnimationTick(actor, animations.Clock);
        }
        actors.SetFlags(actor, (byte)(actors.Flags(actor) & ~ActorFlags.Pending));
        var shown = actors.VisibleIndex(actor);
        var shownRecord = visible.Get(shown);
        visible.Set(shown, shownRecord with { Flags = (byte)((command[2] & 4) != 0 ? shownRecord.Flags | VisibleHidden : shownRecord.Flags & ~VisibleHidden) });
    }

    // orig: exe 0x25581..: a failure after the bitmap work clears the pending mark and leaves
    private void Release(int actor) => world.Actors.SetFlags(actor, (byte)(world.Actors.Flags(actor) & ~ActorFlags.Pending));

    // UNCERTAIN: the original reads 3972:08AA + 19 * actor for any actor; beyond the 48 order slots that is other memory (taken as not hiding)
    private int KindOf(int actor) => actor < OrderTable.Slots ? world.Orders.Kind(actor) : -1;
}
