using DarkSun.Core.World.Time;

namespace DarkSun.Core.World;

/// <summary>
/// The fade of an actor, the timed event of kind 3: the extra visible records an effect object put on the map (those that carry their own position) are taken away, ten at
/// a time, the box of the screen they covered is repainted, and the actor itself goes when no such record is left.
/// </summary>
/// <param name="world">the world whose actor, visible records, removal services and event queue are used</param>
/// <param name="visuals">the contact pass of the effect object (sub_7E21A)</param>
// orig: sub_32B8C exe 0x27F8C (matched C, seg_2267 sub_3287d_night_group.c); tests: ActorFadeEventTests
public sealed class ActorFadeEvent(GameWorld world, QueuedEffectVisuals visuals)
{
    private const int FadeKind = TimedEventQueue.KindFade;
    private const byte OwnPosition = 0x20;
    private const int RemovalBatch = 10;
    private const int Unset = 10000;
    private const ushort NoPosition = 0x840;
    private const int PayloadSecondWord = 2;
    private const uint RemoveRepaintMode = 0x00010000;

    /// <summary>
    /// Fades an actor. An actor with an effect type that stands somewhere first gets the contact pass of its object (timed). Then its visible records that carry their own
    /// position are taken out of the list, at most ten unless the flag is set, each widening the box of the screen the actor covered and clearing the map flags its effect
    /// type marks at its tile. With no record taken out, or with the flag set, the actor's own record is removed (repainting unless the flag is set); otherwise the box is
    /// repainted and the fade is queued again on the tick queue, due at the tick clock's divided value.
    /// </summary>
    /// <param name="actor">the owner of the records (the actor's handle)</param>
    /// <param name="flag">the dispatch's flag word: 0 when the clock reached the event, not 0 when a cancel took the event out of the queue, which ends the fade at once</param>
    // orig: sub_32B8C exe 0x27F8C (a0 the actor, a2 the flag): the effect type is the actor record's byte +14 less one; with a type, a position other than 0x840 in
    // either of the words +9 and +11 gives the contact pass sub_7E21A(the actor's visible index, 1); the loop walks the visible list from the start while the index
    // is below the count and fewer than ten records are removed (any number with the flag): a record with the flag 0x20 whose owner is the actor widens the box
    // (left = x - anchor x - view x, right = left + width, top = y - anchor y - height - view y, bottom = top + height), clears the map flags 80 and 40 at its tile
    // when the effect type's flags bits 4 and 5 say so (sub_2452E, sub_244FF), is removed from the list (sub_25624) and the flags byte of the new end of the list is
    // cleared; any other record is skipped. With no record removed or with the flag, sub_2E839(the actor's visible index, 1, (flag == 0) | 1 << 16); otherwise the
    // repaint sub_2F35F (view x, view y, 1, the box) and the event again: sub_3287D (queue 1, the tick clock over its divisor, kind 3, the payload { actor, 2 })
    // C: the box and the sums are 16-bit words compared as signed values; the starting box is 10000 and -1, so a box the loop did not widen stays that way;
    // the actor's visible index is read again after the loop, since a removal moves the indices of the records after it
    public void Run(short actor, int flag)
    {
        var actors = world.Actors;
        var visible = world.Resolver.Visible;
        var view = world.Engine.View;
        var removed = 0;
        var index = 0;
        int left = Unset, right = -1, top = Unset, bottom = -1;
        var type = actors.State(actor) - 1;
        if (type != -1)
        {
            var (cachedX, cachedY) = actors.CachedPosition(actor);
            if (cachedX != NoPosition || cachedY != NoPosition)
            {
                visuals.ContactPass(actors.VisibleIndex(actor), timed: true);
            }
            while ((ushort)index < (ushort)visible.Count && (removed < RemovalBatch || (short)flag != 0))
            {
                var record = visible.Get(index);
                if ((record.Flags & OwnPosition) == 0 || record.Owner != actor)
                {
                    index++;
                    continue;
                }
                Widen(record, actor, view, ref left, ref right, ref top, ref bottom);
                world.Removal.ClearTypeFlags(world.RemovalServices.EffectTypeFlags(type), type, record);
                visible.RemoveAt(index, actors);
                visible.ClearFlags(visible.Count);
                removed++;
            }
        }
        if (removed == 0 || (short)flag != 0)
        {
            world.Removal.Remove(actors.VisibleIndex(actor), ActorRemoval.WithEffects, RemoveRepaintMode | ((short)flag == 0 ? 1u : 0u));
            return;
        }
        world.RemovalServices.Repaint(view.X, view.Y, 1, left, top, right, bottom);
        world.Time.Queue.Insert(1, world.Time.DividedClock(1), FadeKind, [(byte)actor, (byte)(actor >> 8), PayloadSecondWord, 0]);
    }

    // the box of a record on the screen: the minima and maxima of the sprite's rectangle
    private void Widen(VisibleRecord record, short actor, Viewport view, ref int left, ref int right, ref int top, ref int bottom)
    {
        var (anchorX, anchorY) = world.Actors.Anchor(actor);
        var (width, height) = world.Actors.BitmapSize(actor);
        var x = unchecked((short)(record.X - anchorX - view.X));
        left = Math.Min(left, x);
        right = Math.Max(right, unchecked((short)(x + width)));
        var y = unchecked((short)(record.Y - anchorY - record.Z - view.Y));
        top = Math.Min(top, y);
        bottom = Math.Max(bottom, unchecked((short)(y + height)));
    }
}
