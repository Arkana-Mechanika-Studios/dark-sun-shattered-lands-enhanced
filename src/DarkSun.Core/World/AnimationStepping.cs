using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>
/// The animation stepping of the update pass: each tick every actor with a pending command runs one command record of its
/// animation (a frame, a delay, a movement of a few pixels, new anchors, a sound), and an actor whose step ended is handed to the
/// order path service for its next one.
/// </summary>
// orig: sub_3060C exe 0x25A0C (the pass over the actors), sub_302D9 exe 0x256D9 (one actor), sub_30568 exe 0x25968 (the screen test
// alone), sub_314DB exe 0x268DB (the union of the redraw rectangles of an actor's records), sub_2FB1F exe 0x24F1F (one command
// record), sub_306DC exe 0x25ADC (the steps that ended) and sub_318B2 exe 0x26CB2 (what ends a step), all named symbolic assembly
// read from the disassembly; the maintainers' notes (not published)
// DS:11AC is the [HelpAnimations] option (toggled in the options menu, overlays 176 and 188): when it is 0 a combatant's moving command
// is carried out by the combat stepper sub_2FE55 exe 0x25255 (CombatAnimationStep)
public sealed class AnimationStepping(GameWorld world, IWorldUpdateHost host, Func<short> activeActor, Action<short> setActiveActor)
{
    private const byte Redraw = 0x40;
    private const byte VisibleHidden = 0x80;
    private const int Actors = ActorTable.Capacity;
    private const int NoActor = ObjectStore.NoObject;

    private readonly UpdateRect[] _rectangles = new UpdateRect[Actors + 1];

    private ActorTable A => world.Actors;

    /// <summary>
    /// Whether a tick has passed since the last pass: the timer sets it, and the pass over the actors clears it, so an actor steps at most once
    /// per tick.
    /// </summary>
    // orig: word DS:1F7E (set by the timer callback exe 0x25D18, cleared by sub_3060C)
    public bool TickPending { get; set; }

    /// <summary>Whether combatants move by their commands (animations on); false uses the combat routine (sub_2FE55, CombatAnimationStep).</summary>
    // orig: word DS:11AC (1 at start)
    public bool CommandMovement
    {
        get => world.CombatState.AnimationMode != 0;
        set => world.CombatState.AnimationMode = (short)(value ? 1 : 0);
    }

    /// <summary>Puts a rectangle where a pass left it (a replay's start state: the records at DS:57D0).</summary>
    internal void LoadRectangle(int index, UpdateRect rectangle) => _rectangles[index] = rectangle;

    /// <summary>The rectangles the last pass marked, in the order of the actors that made them.</summary>
    public IReadOnlyList<UpdateRect> Rectangles => _rectangles;

    /// <summary>
    /// Runs the pass over the 320 actors for a view; returns how many rectangles it marked. <paramref name="changed"/> is set when
    /// an actor's rectangle meets the view.
    /// </summary>
    /// <param name="includeMoving">also step actors that are mid-step (the input mode 1 passes true)</param>
    /// <param name="mode">0 for the stepping pass (sub_294E4 passes 0); nonzero also tests actors that did not step for being on screen</param>
    // orig: sub_3060C exe 0x25A0C
    public int Pass(short viewX, short viewY, bool includeMoving, out bool changed, int mode)
    {
        changed = false;
        var animations = world.Engine.Animations;
        if (!animations.CommandsEnabled || !TickPending || !animations.ResourcesEnabled)
        {
            return 0;
        }
        var (right, bottom) = ((short)(viewX + 320), (short)(viewY + 200));
        var count = 0;
        for (var actor = 0; actor < Actors; actor++)
        {
            if (A.VisibleIndex(actor) < 0)
            {
                continue;
            }
            if ((A.Flags(actor) & ActorFlags.Moving) != 0 && !includeMoving && (mode != -1 || (A.Flags(actor) & 8) != 0))
            {
                continue;
            }
            var result = Animate(viewX, viewY, right, bottom, actor, count);
            if ((result & 1) != 0)
            {
                count++;
            }
            else if (mode != 0)
            {
                result = OnScreen(viewX, viewY, right, bottom, actor, count);
                if ((result & 2) != 0)
                {
                    count++;
                }
            }
            if ((result & 2) != 0)
            {
                changed = true;
            }
        }
        TickPending = false;
        return count;
    }

    /// <summary>For the first <paramref name="count"/> rectangles: an actor whose command finished and who was moving is released and its next step planned.</summary>
    // orig: sub_306DC exe 0x25ADC
    public void Complete(int count)
    {
        for (var i = 0; i < count; i++)
        {
            var actor = _rectangles[i].Actor;
            var flags = A.Flags(actor);
            if ((flags & ActorFlags.Pending) != 0 || (flags & ActorFlags.Moving) == 0)
            {
                continue;
            }
            var owner = world.Resolver.Visible.Owner(A.VisibleIndex(actor));
            A.SetFlags(actor, (byte)(flags & ~ActorFlags.Moving));
            if (owner == activeActor())
            {
                setActiveActor((short)EndStep(owner));
            }
            else
            {
                EndStep(owner);
            }
        }
    }

    /// <summary>The announcement, the release of the moving mark and the order path service's next step for an actor that ended a step.</summary>
    // orig: sub_318B2 exe 0x26CB2 (its store 3931:0001 = 1 has no reader found)
    // in combat (name 0x20 not 0) the original also runs the status-bit refresh sub_839AD (overlay 183, exe 0x7B5BD) here
    // orig: sub_318B2 exe 0x26CB2 (mapped by the gap audit: this reproduces it)
    private int EndStep(int actor)
    {
        host.Introduced(actor);
        if (world.Registers.InCombat)
        {
            world.CombatMove.Permissions.Refresh(actor);
        }
        if ((short)actor != NoActor)
        {
            A.SetFlags(actor, (byte)(A.Flags(actor) & ~ActorFlags.Moving));
        }
        return world.PathService.Run(actor, false);
    }

    // orig: sub_302D9 exe 0x256D9; returns bit 1 (the actor made a rectangle) and bit 2 (it meets the view); the object flight (sub_89975) runs it for one actor
    internal int Animate(short viewX, short viewY, short right, short bottom, int actor, int index)
    {
        var animations = world.Engine.Animations;
        var visible = world.Resolver.Visible;
        if (!animations.CommandsEnabled || !TickPending)
        {
            return 0;
        }
        var flags = A.Flags(actor);
        if ((flags & ActorFlags.Hidden) != 0)
        {
            A.SetFlags(actor, (byte)(flags & ~ActorFlags.Pending));
            return 0;
        }
        var state = A.AnimationState(actor);
        var delay = state > 99 ? (short)(state * 10) : state;
        if ((uint)(A.AnimationTick(actor) + (uint)delay) > animations.Clock)
        {
            return 0;
        }
        if ((flags & ActorFlags.Pending) == 0 && (visible.Get(A.VisibleIndex(actor)).Flags & Redraw) == 0)
        {
            return 0;
        }
        var (width, height) = A.BitmapSize(actor);
        if (width < 0 || height < 0)
        {
            world.Bitmaps.Prepare(actor, false, flags & ActorFlags.Alternate);
        }
        if ((flags & 2) != 0)
        {
            Union(index, actor);
        }
        else
        {
            _rectangles[index] = Current(actor);
        }
        var old = _rectangles[index];
        animations.Materialize(actor);
        if (A.Animation(actor) <= -1)
        {
            A.SetFlags(actor, (byte)(A.Flags(actor) & ~ActorFlags.Pending));
        }
        else if ((visible.Get(A.VisibleIndex(actor)).Flags & Redraw) == 0)
        {
            RunCommand(actor);
        }
        var shown = A.VisibleIndex(actor);
        var record = visible.Get(shown);
        visible.Set(shown, record with { Flags = (byte)(record.Flags & ~Redraw) });
        var result = Meets(old, viewX, viewY, right, bottom) || Meets(Current(actor), viewX, viewY, right, bottom) ? 2 : 0;
        return result | 1;
    }

    // the actor's current command record: step it, then move on to the next command of the animation
    private void RunCommand(int actor)
    {
        var cache = world.Engine.Animations.Cache ?? throw new ScriptUnsupportedException("The animation cache is not attached to the actor animations.");
        var slot = A.Animation(actor);
        var index = (int)A.Command(actor);
        if (index >= cache.CommandCount(slot))
        {
            A.SetFlags(actor, (byte)(A.Flags(actor) & ~ActorFlags.Pending));
            index = 0;
        }
        var command = Command(cache, slot, index);
        if (!CommandMovement && world.Objects.Entry(actor).Kind == ObjectKind.Combatant && (command[3] != 0 || command[4] != 0))
        {
            // orig: sub_302D9 exe 0x256D9 calls sub_2FE55(actor, the combatant's facing word, 16)
            world.CombatMove.Step.Move(actor, CombatFacing(actor), 16);
        }
        else
        {
            Step(actor, command);
        }
        if ((command[2] & 2) == 0)
        {
            A.SetCommand(actor, (byte)(A.Command(actor) + 1));
            command = Command(cache, slot, A.Command(actor));
        }
        if ((command[2] & 1) != 0)
        {
            A.SetCommand(actor, command[0]);
        }
    }

    // DIVERGENCE: a command past the end of the stream is read from the heap beyond it by the original; here it is a record of zeros
    internal static byte[] Command(AnimationCache cache, int slot, int index)
    {
        var stream = cache.Commands(slot);
        var record = new byte[8];
        if (stream is not null && (index + 1) * 8 <= stream.Length)
        {
            Array.Copy(stream, index * 8, record, 0, 8);
        }
        return record;
    }

    // orig: combat+0x38, the word the combat step writes (the facing of the last step)
    private short CombatFacing(int actor)
    {
        var (kind, index) = world.Objects.Entry(actor);
        var pool = world.Objects.Pool(kind) ?? throw new ScriptUnsupportedException("The Combatant pool is not loaded.");
        return System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(pool.AsSpan(index * world.Objects.Layout.Stride(kind) + 56));
    }

    private UpdateRect Current(int actor)
    {
        var (x, y) = A.SpriteOrigin(actor);
        var (w, h) = A.BitmapSize(actor);
        return new UpdateRect(x, y, w, h, actor);
    }

    /// <summary>
    /// Marks an actor's sprite rectangle as one to redraw, in a slot of the list the update pass fills: its origin, its size and its
    /// handle. Nothing is marked while animation commands are off, before a tick has passed, for an actor above 319 or for one with no
    /// visible record.
    /// </summary>
    // orig: sub_3176C exe 0x26B6C (matched C): the hover highlight (sub_28D26) marks the pointed-at actor with it, and the redraw
    // sub_2F51A repaints the rectangle
    // DIVERGENCE: a slot beyond the list (the original writes past the 10-byte records of DS:57D0) is a fatal error
    public void MarkRectangle(int actor, int index)
    {
        var animations = world.Engine.Animations;
        if (!animations.CommandsEnabled || !TickPending || (ushort)actor >= Actors || A.VisibleIndex(actor) < 0)
        {
            return;
        }
        if ((uint)index >= _rectangles.Length)
        {
            throw new ScriptFatalException($"The update rectangle {index} lies outside the list.");
        }
        _rectangles[index] = Current(actor);
    }

    private static bool Meets(UpdateRect r, short viewX, short viewY, short right, short bottom) =>
        r.X <= right && r.X + r.Width >= viewX && r.Y <= bottom && r.Y + r.Height >= viewY;

    // orig: sub_30568 exe 0x25968: the rectangle of an actor that did not step, and whether it meets the view
    private int OnScreen(short viewX, short viewY, short right, short bottom, int actor, int index)
    {
        var animations = world.Engine.Animations;
        if (!animations.CommandsEnabled || !TickPending || (A.Flags(actor) & 8) != 0)
        {
            return 0;
        }
        var (width, height) = A.BitmapSize(actor);
        if (width < 0 || height < 0)
        {
            world.Bitmaps.Prepare(actor, false, A.Flags(actor) & ActorFlags.Alternate);
        }
        _rectangles[index] = Current(actor);
        return Meets(_rectangles[index], viewX, viewY, right, bottom) ? 2 : 0;
    }

    /// <summary>The rectangle that covers every redraw-marked visible record of an actor; the marks are cleared.</summary>
    // orig: sub_314DB exe 0x268DB
    // C: the empty union keeps its start values (20000, 20000 and -1, -1): x = 20000, width = -1 - 20000
    internal void Union(int index, int actor)
    {
        var visible = world.Resolver.Visible;
        int minX = 0x4E20, minY = 0x4E20, maxX = -1, maxY = -1;
        var (anchorX, anchorY) = A.Anchor(actor);
        var (width, height) = A.BitmapSize(actor);
        for (var i = 0; i < visible.Count; i++)
        {
            var record = visible.Get(i);
            if (record.Owner != actor || (record.Flags & Redraw) == 0)
            {
                continue;
            }
            var x = (short)(record.X - anchorX);
            var y = (short)(record.Y - anchorY - record.Z);
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, (short)(x + width));
            maxY = Math.Max(maxY, (short)(y + height));
            visible.Set(i, record with { Flags = (byte)(record.Flags & ~Redraw) });
        }
        _rectangles[index] = new UpdateRect(minX, minY, maxX - minX, maxY - minY, actor);
    }

    /// <summary>Runs one command record on an actor: its frame, size, anchors, movement, delay, sound and end marks.</summary>
    // orig: sub_2FB1F exe 0x24F1F
    // C: the record's movement bytes are signed, the anchors are compared as bytes, a combatant's anchor is half its width (toward zero)
    internal void Step(int actor, byte[] c)
    {
        var animations = world.Engine.Animations;
        var visible = world.Resolver.Visible;
        var bitmaps = world.Bitmaps;
        var moved = false;
        if (!animations.CommandsEnabled)
        {
            return;
        }
        if (c[0] != 0xFF)
        {
            var owner = visible.Owner(A.VisibleIndex(actor));
            var flags = A.Flags(actor);
            if ((c[2] & 0x20) != 0)
            {
                if ((flags & ActorFlags.Alternate) == 0)
                {
                    bitmaps.Prepare(owner, true, 1);
                    A.SetFlags(actor, (byte)(A.Flags(actor) | ActorFlags.Alternate));
                }
            }
            else if ((flags & ActorFlags.Alternate) != 0)
            {
                bitmaps.Prepare(owner, true, 0);
                A.SetFlags(actor, (byte)(A.Flags(actor) & ~ActorFlags.Alternate));
            }
            if (A.BitmapSlot(actor) == -1)
            {
                bitmaps.Prepare(owner, true, 0);
                A.SetFlags(actor, (byte)(A.Flags(actor) & ~ActorFlags.Alternate));
            }
            if (A.BitmapSlot(actor) != -1)
            {
                var slot = A.BitmapSlot(actor);
                if (c[0] >= bitmaps.FrameCount(slot))
                {
                    A.SetFlags(actor, (byte)(A.Flags(actor) & ~ActorFlags.Pending));
                    return;
                }
                A.SetBitmapFrame(actor, c[0]);
                var (frameWidth, frameHeight) = bitmaps.FrameBytes(slot, c[0]);
                A.SetBitmapSize(actor, frameWidth, frameHeight);
            }
            var anchor = A.Anchor(actor);
            if (!(c[3] == 0 && c[4] == 0 && c[5] == (byte)anchor.X && c[6] == (byte)anchor.Y))
            {
                // orig: exe 0x2517B; a combatant keeps its sprite centred on its tile, anything else takes the record's anchors
                var kind = world.Objects.Entry(visible.Owner(A.VisibleIndex(actor))).Kind;
                if (kind == ObjectKind.Combatant && !ActorConditions.Test(c, EffectKind.Hasted) && A.BitmapSlot(actor) != -1)
                {
                    var (width, height) = A.BitmapSize(actor);
                    A.SetAnchor(actor, (sbyte)(width / 2), height);
                }
                else
                {
                    A.SetAnchor(actor, (sbyte)c[5], (sbyte)c[6]);
                }
                var (cachedX, cachedY) = A.CachedPosition(actor);
                A.SetCachedPosition(actor, (ushort)(cachedX + (sbyte)c[3]), (ushort)(cachedY + (sbyte)c[4]));
                moved = c[3] != 0 || c[4] != 0;
                var index = A.VisibleIndex(actor);
                var record = world.Placer.Resync(actor, visible.Get(index));
                A.SetVisibleIndex(actor, (short)visible.Place(index, record, visible.Count, A));
                var (spriteX, spriteY) = A.SpriteOrigin(actor);
                if (spriteX < -0x40 || spriteY < -0x40 || spriteX > 0x800 || spriteY > 0x620)
                {
                    A.SetFlags(actor, (byte)(A.Flags(actor) & ~ActorFlags.Pending));
                    return;
                }
                if (c[3] != 0 || c[4] != 0 || (c[2] & 0x10) != 0)
                {
                    A.SetFlags(actor, (byte)(A.Flags(actor) | ActorFlags.Moving));
                }
            }
        }
        A.SetAnimationState(actor, moved && world.Registers.InCombat ? (byte)0 : c[1]);
        A.SetAnimationTick(actor, animations.Clock);
        if (c[7] != 0)
        {
            host.PlaySound(c[7]);
        }
        if ((c[2] & 2) != 0)
        {
            A.SetFlags(actor, (byte)(A.Flags(actor) & ~ActorFlags.Pending));
        }
        var shown = A.VisibleIndex(actor);
        var shownRecord = visible.Get(shown);
        visible.Set(shown, shownRecord with { Flags = (byte)((c[2] & 4) != 0 ? shownRecord.Flags | VisibleHidden : shownRecord.Flags & ~VisibleHidden) });
    }
}
