using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>
/// Removes a visible object from the world. An ordinary one takes its actor with it: the map marks it set, its extra visible
/// records, the effects and timed events it owned, its animation slot, its records and handle, and its order slot; the screen
/// area it covered is repainted.
/// </summary>
// orig: actor_remove_visible sub_2E839 exe 0x23C39 (mechanical symbolic assembly, read against the disassembly) with the
// actor release sub_2E6D4 exe 0x23AD4 (matched) and the effect removal sub_7F334 exe 0x76BE4; the maintainers' notes (not published)
// "Animation, toggle and replacement"; tests: ActorRemovalTests, ActorReplayTests (actors/world/0b67e)
public sealed class ActorRemoval(ObjectStore objects, ActorTable actors, OrderSlotResolver resolver, ActorPlacer placer, Func<EngineServices> engine,
    Func<RegionGrid?> map, Func<ActorEffects?> effects, Func<IRemovalServices> services)
{
    /// <summary>The flags the view's create-animate-remove and the replacement pass: repaint, with repaint mode 1.</summary>
    // orig: the dword 0x00010001 of sub_8A55E exe 0x82ABE and request_replace_actor exe 0x80E4C (both with mode 1)
    public const uint RepaintFlags = 0x00010001;

    /// <summary>The removal mode every caller passes: a creature also loses its effects and timed events.</summary>
    public const int WithEffects = 1;

    private const byte OverlayRecord = 0x20;
    private const byte HasExtraRecords = 0x02;
    private const byte AtAnimationEnd = 0x02;
    private const byte NoOrdersMark = 0x20;
    private const byte ClearBlocksSightBit = 0x10;
    private const byte ClearBlockedBit = 0x20;
    private const ushort NoAnimationEntry = 0x00FF;
    private const int CommandSize = 8;
    private const int CommandFlags = 2;
    private const int CommandDeltaX = 3;
    private const int CommandDeltaY = 4;
    private const int FirstParameterMark = 0x8A;
    private const int NoBitmap = -1;
    private const int NoType = -1;

    private ObjectGraphs? _graphs;

    private VisibleObjects Visible => resolver.Visible;

    /// <summary>
    /// Removes the visible record at an index, and when it is the actor's own (not an overlay record) the actor with it.
    /// An index below 0 or at the end of the list does nothing.
    /// </summary>
    /// <param name="mode">not 0: a creature also loses its effects and timed events (Teleport and the replacement pass 1)</param>
    /// <param name="flags">the low word not 0 repaints the area the object covered (an overlay record only with exactly 1); the high word is the repaint's mode</param>
    // orig: sub_2E839(visible, mode, flags) exe 0x23C39; Teleport to region 255 passes (index, 1, 0), the replacement and the view's
    // create-animate-remove (index, 1, 0x00010001)
    // C: the record's owner, not the index, names the actor; the second pass takes every other overlay record of the same owner when
    // the actor has flag 2; the catalog's kind of the owner (item or creature) decides what its removal does besides
    // DIVERGENCE: a record whose owner is not an actor of the table (the original reads whatever lies there) is only taken out of the list
    public void Remove(int visibleIndex, int mode, uint flags)
    {
        var (low, high) = ((short)flags, (short)(flags >> 16));
        mode = (short)mode;
        visibleIndex = (short)visibleIndex;
        if (visibleIndex < 0 || (ushort)visibleIndex >= Visible.Count)
        {
            return;
        }
        var view = engine().View;
        var record = Visible.Get(visibleIndex);
        var owner = (int)record.Owner;
        var known = (uint)owner < ActorTable.Capacity;
        var overlay = (record.Flags & OverlayRecord) != 0;
        var type = known ? TypeOf(owner) : NoType;
        // the effect type's record is looked up before anything changes, so a table that is not held stops the call whole
        var typeFlags = type == NoType ? (byte)0 : services().EffectTypeFlags(type);
        (int Left, int Top, int Right, int Bottom) area = default;
        if (overlay && low != 0 && known)
        {
            area = Area(record, owner, view);
        }
        ClearTypeFlags(typeFlags, type, record);
        RemoveRecord(visibleIndex);
        if (!known)
        {
            return;
        }
        if (overlay)
        {
            if (low == 1)
            {
                Repaint(view, high, area);
            }
            return;
        }
        if ((actors.Flags(owner) & HasExtraRecords) != 0)
        {
            RemoveOverlayRecords(owner, low, high, type, typeFlags);
        }
        ReleaseActor(owner, mode, low, high);
    }

    // orig: the loop of sub_2E839 from exe 0x23E09: every record left that is an overlay of the same owner goes the same way; a
    // removal leaves the next record at the same index
    private void RemoveOverlayRecords(int owner, int low, int high, int type, byte typeFlags)
    {
        var view = engine().View;
        var index = 0;
        while ((ushort)index < Visible.Count)
        {
            var record = Visible.Get(index);
            if ((record.Flags & OverlayRecord) == 0 || record.Owner != owner)
            {
                index++;
                continue;
            }
            (int Left, int Top, int Right, int Bottom) area = default;
            if (low != 0)
            {
                area = Area(record, owner, view);
            }
            ClearTypeFlags(typeFlags, type, record);
            RemoveRecord(index);
            if (low != 0)
            {
                Repaint(view, high, area);
            }
        }
    }

    // orig: sub_25624 exe 0x1AA24 on the list and its count DS:1F72, the clear of the flags of the record that is the new sentinel,
    // and the draw cursor DS:57C8 held down to the count
    private void RemoveRecord(int index)
    {
        Visible.RemoveAt(index, actors);
        Visible.ClearFlags(Visible.Count);
        if ((ushort)Visible.ScanCursor > (ushort)Visible.Count)
        {
            Visible.ScanCursor = (short)Visible.Count;
        }
    }

    // orig: the two occupancy calls of sub_2E839: bit 4 of the effect type's flags clears map flag 80 (sub_2452E), bit 5 flag 40
    // (sub_244FF), at the record's tile (its position shifted right by 4, as unsigned words); the actor fade sub_32B8C makes the same two calls
    internal void ClearTypeFlags(byte typeFlags, int type, VisibleRecord record)
    {
        if (type == NoType)
        {
            return;
        }
        if ((typeFlags & ClearBlocksSightBit) != 0)
        {
            RegionGrid.ClearFlag(map(), record.X >> 4, record.Y >> 4, RegionGrid.BlocksSight);
        }
        if ((typeFlags & ClearBlockedBit) != 0)
        {
            RegionGrid.ClearFlag(map(), record.X >> 4, record.Y >> 4, RegionGrid.Blocked);
        }
    }

    // the effect type is the actor's state byte less one (a state of 0 gives none)
    private int TypeOf(int owner) => actors.State(owner) - 1 is var type and >= 0 ? type : NoType;

    /// <summary>
    /// The rectangle an overlay record covers on the screen: its position less the actor's anchor, its height and the view's
    /// origin, and the actor's width and height further on. A screen that is waiting to be redrawn is flushed first.
    /// </summary>
    // orig: the arithmetic of sub_2E839 at exe 0x23C70 on 16-bit words
    private (int Left, int Top, int Right, int Bottom) Area(VisibleRecord record, int owner, Viewport view)
    {
        Flush(view);
        var (anchorX, anchorY) = actors.Anchor(owner);
        var (width, height) = actors.BitmapSize(owner);
        var left = unchecked((short)(record.X - anchorX - view.X));
        var top = unchecked((short)(record.Y - anchorY - record.Z - view.Y));
        return (left, top, unchecked((short)(left + width)), unchecked((short)(top + height)));
    }

    // orig: if (DS:11B6) { sub_3988F(); sub_24A90(0x10000); sub_3964D(); DS:11B6 = 0 }
    private void Flush(Viewport view)
    {
        if (view.Pending != 0)
        {
            services().FlushBackBuffer();
            view.Pending = 0;
        }
    }

    // orig: sub_2E839 from exe 0x23F87: by the catalog's kind of the owner
    private void ReleaseActor(int owner, int mode, int low, int high)
    {
        switch (objects.Entry(owner).Kind)
        {
            case ObjectKind.Item:
                // orig: 4211:0089 is sub_6C6B3 (the template is a door or gate icon), 4211:008E is sub_6CB78(actor, 0) matched
                if (Portals.IsPortalIcon(actors.Template(owner)))
                {
                    engine().Portals.Footprint(map(), owner, 0);
                }
                break;
            case ObjectKind.Combatant:
                // orig: sub_24638(owner) puts a party member's recorded tile back to "none" (0x81, 0x63)
                placer.ResetPartyTile(owner);
                if ((actors.Flags(owner) & NoOrdersMark) != 0)
                {
                    engine().Animations.Materialize(owner);
                    RunAnimationToEnd(owner);
                }
                var (x, y) = actors.CachedPosition(owner);
                placer.ClearFootprint(owner, (x >> 4, y >> 4));
                break;
        }
        FreeActor(owner, mode, low, high);
    }

    // orig: exe 0x23F9E: while the current command of the actor's animation is not an end command (flag 2), take the next one
    // and add its movement to the actor's cached position
    // DIVERGENCE: an animation that is still deferred (negative) or has no command stream stops the call; the original indexes
    // its tables with it
    private void RunAnimationToEnd(int owner)
    {
        var animation = actors.Animation(owner);
        if ((ushort)animation == NoAnimationEntry)
        {
            return;
        }
        // DIVERGENCE: while the animation resources are off (a region change removes everything after sub_2E0E8) a deferred animation stays negative and the
        // original indexes its tables with it, moving the actor by whatever it finds; the actor is not moved
        if (animation < 0)
        {
            return;
        }
        var commands = Commands(animation);
        while ((Command(commands, actors.Command(owner))[CommandFlags] & AtAnimationEnd) == 0)
        {
            actors.SetCommand(owner, (byte)(actors.Command(owner) + 1));
            var command = Command(commands, actors.Command(owner));
            var (x, y) = actors.CachedPosition(owner);
            actors.SetCachedPosition(owner, unchecked((ushort)(x + (sbyte)command[CommandDeltaX])), unchecked((ushort)(y + (sbyte)command[CommandDeltaY])));
        }
    }

    private byte[] Commands(int animation)
    {
        var cache = engine().Animations.Cache ?? throw new ScriptUnsupportedException("The animation cache is not held by this world.");
        return animation is >= 0 and < AnimationCache.Slots && cache.Commands(animation) is { } commands ? commands
            : throw new ScriptFatalException($"Animation {animation} has no command stream to run to its end.");
    }

    private static ReadOnlySpan<byte> Command(byte[] commands, int index) => (index + 1) * CommandSize <= commands.Length
        ? commands.AsSpan(index * CommandSize, CommandSize)
        : throw new ScriptFatalException($"Animation command {index} lies outside the stream.");

    /// <summary>
    /// Frees an actor: a creature (with a mode) loses its effects and timed events, the animation slot it used is given up, and
    /// its records, handle and order slot go; the screen area its sprite covered is repainted. Nothing happens while commands are off.
    /// </summary>
    // orig: sub_2E6D4(actor, mode, low, high) exe 0x23AD4 matched
    private void FreeActor(int owner, int mode, int low, int high)
    {
        var engineServices = engine();
        if (!engineServices.Animations.CommandsEnabled)
        {
            return;
        }
        if (objects.Entry(owner).Kind == ObjectKind.Combatant && mode != 0)
        {
            RemoveEffects(owner);
            services().CancelTimedEvents(owner);
        }
        var view = engineServices.View;
        (int Left, int Top, int Right, int Bottom) area = default;
        if (low != 0)
        {
            // orig: the sprite's origin, not the record's position
            var (spriteX, spriteY) = actors.SpriteOrigin(owner);
            var (width, height) = actors.BitmapSize(owner);
            var left = unchecked((short)(spriteX - view.X));
            var top = unchecked((short)(spriteY - view.Y));
            area = (left, top, unchecked((short)(left + width)), unchecked((short)(top + height)));
        }
        var animation = actors.Animation(owner);
        if (animation > 0)
        {
            (engineServices.Animations.Cache ?? throw new ScriptUnsupportedException("The animation cache is not held by this world.")).Drop(animation);
        }
        actors.SetBitmapSlot(owner, NoBitmap);
        Graphs().Free(owner);
        resolver.Release(owner);
        actors.Fill(owner, byte.MaxValue);
        if (low != 0)
        {
            Flush(view);
            Repaint(view, high, area);
        }
    }

    /// <summary>
    /// Repaints the screen rectangle a removed or released object covered: the host paints it, and the world's part of the repaint, the
    /// scene draw over the rectangle, builds the deferred objects it reaches and leaves it as the visible list's last window.
    /// </summary>
    // orig: sub_2F35F exe 0x2475F (viewX, viewY, mode, left, top, right, bottom, 1): the rectangle is clipped to the screen (nothing when its left is
    // past 319, its top past 199, or its right or bottom below 0), its left goes down and its right up to a multiple of 4, then the surface
    // sub_1C02D(mode, left, top, right - 1, bottom), the background sub_31D62 and the scene draw sub_2DBD2(viewX, viewY, surface, 3), whose range is
    // the view origin to the surface's right and bottom edges. Recorded-session stage cr16-gpl052-b07: the last view object's removal leaves the window the
    // next clone's reclaim sub_2EEAC reads
    private void Repaint(Viewport view, int mode, (int Left, int Top, int Right, int Bottom) area)
    {
        services().Repaint(view.X, view.Y, mode, area.Left, area.Top, area.Right, area.Bottom);
        var (left, top, right, bottom) = area;
        if (left > ScreenRight)
        {
            return;
        }
        if (top > ScreenBottom)
        {
            return;
        }
        if (right > ScreenRight)
        {
            right = ScreenRight;
        }
        else if (right < 0)
        {
            return;
        }
        if (bottom > ScreenBottom)
        {
            bottom = ScreenBottom;
        }
        else if (bottom < 0)
        {
            return;
        }
        // the left and top edges only clip the pixels; the draw's range starts at the view origin
        right = (right + 4) & -4;
        view.Caches?.Draw(view.X, view.Y, view.X + right - 1, view.Y + bottom, SceneDrawMask);
    }

    private const int ScreenRight = 0x13F;
    private const int ScreenBottom = 0xC7;
    private const int SceneDrawMask = 3;

    private const byte BeingRemoved = 0x02;
    private const int ClassLimit = 6;

    /// <summary>
    /// Releases an actor to make room, leaving its visible record in the list: the actor's animation slot and bitmap are given up (when it has a
    /// bitmap), a creature loses its effects and timed events, and its records, handle and order slot go. Nothing happens, and 0 is answered, while
    /// commands are off, for an actor whose flag 2 is set and for a visible record of class 6 or more; else 1.
    /// </summary>
    /// <param name="repaint">not 0: the screen area the sprite covered is repainted</param>
    /// <param name="mode">the repaint's mode word</param>
    // orig: sub_2ED17 exe 0x24117 (matched C, seg 1df3), the reclaim-time sibling of sub_2E6D4 (FreeActor): the class is the low three bits of the flags of
    // the record at the actor's visible index; the effects and timed events go for any creature (not by a mode); the animation slot is dropped only
    // when the actor has a bitmap slot (+15 not -1) and the slot is set to -1 inside the same test; the sprite area is the sprite origin less the
    // view's, the width and height further on (as signed bytes)
    // DIVERGENCE: a visible index outside the list is fatal (the original reads whatever lies there)
    public bool Reclaim(int actor, int repaint, int mode)
    {
        var engineServices = engine();
        if (!engineServices.Animations.CommandsEnabled)
        {
            return false;
        }
        var recordFlags = Visible.Get(actors.VisibleIndex(actor)).Flags;
        var bitmap = actors.BitmapSlot(actor);
        if ((actors.Flags(actor) & BeingRemoved) != 0 || (recordFlags & 7) >= ClassLimit)
        {
            return false;
        }
        var view = engineServices.View;
        (int Left, int Top, int Right, int Bottom) area = default;
        if (repaint != 0)
        {
            var (spriteX, spriteY) = actors.SpriteOrigin(actor);
            var (width, height) = actors.BitmapSize(actor);
            var left = unchecked((short)(spriteX - view.X));
            var top = unchecked((short)(spriteY - view.Y));
            area = (left, top, unchecked((short)(left + width)), unchecked((short)(top + height)));
        }
        if (bitmap != NoBitmap)
        {
            var animation = actors.Animation(actor);
            if (animation > 0)
            {
                (engineServices.Animations.Cache ?? throw new ScriptUnsupportedException("The animation cache is not held by this world.")).Drop(animation);
            }
            actors.SetBitmapSlot(actor, NoBitmap);
        }
        if (objects.Entry(actor).Kind == ObjectKind.Combatant)
        {
            RemoveEffects(actor);
            services().CancelTimedEvents(actor);
        }
        Graphs().Free(actor);
        resolver.Release(actor);
        actors.Fill(actor, byte.MaxValue);
        if (repaint != 0)
        {
            Flush(view);
            Repaint(view, mode, area);
        }
        return true;
    }

    // orig: sub_7F334 exe 0x76BE4: each effect of the actor goes by its serial; the mark of a party member's effect with a big
    // parameter is cleared first. A world with no effects has none to remove
    private void RemoveEffects(int owner)
    {
        if (effects() is not { } held)
        {
            return;
        }
        var table = held.Table;
        var index = table.LowerBound((short)owner);
        while (table.Owner(index) == owner && index < table.Count)
        {
            if (table.Parameter(index) >= FirstParameterMark && table.Source(index) < PartyRoster.FirstNonPartyHandle)
            {
                services().ClearPartyMark(table.Source(index), table.Parameter(index));
            }
            if (!held.RemoveSerial((short)owner, table.Serial(index)))
            {
                index++;
            }
        }
    }

    private ObjectGraphs Graphs() => _graphs ??= new ObjectGraphs(objects, resolver.FreeLists, new RecordPools(objects));
}
