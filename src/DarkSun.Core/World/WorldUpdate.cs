using DarkSun.Core.Objects;

namespace DarkSun.Core.World;

/// <summary>
/// The world's work in one iteration of the original's main loop outside combat: the active actors take their steps (the order
/// update pass with its idle and visibility callbacks, the walk along routes, the idle animations) and the animation pass runs the
/// pending animation commands, which move the actors pixel by pixel and, when a step ends, plan the next one.
/// </summary>
/// <remarks>
/// The host calls <see cref="Tick"/> at 96 Hz (the original's timer: the AIL timer is set to 0x60 hertz at exe 0x233DA..0x233F5, and
/// its routine, the 82-byte placement at exe 0x25D18 (image 1DF3:29E8), advances the clock) and <see cref="Frame"/> as often as it likes (the original runs it once per main-loop
/// iteration): an actor steps at most once per tick. In input mode 1 the frame also runs the timed event dispatch (sub_329B8). What the
/// host does itself: the GUI message loop, palette cycling (every 8th tick, <see cref="PaletteDue"/>), the mouse and screen-edge
/// scrolling, input mode 5's targeting (sub_5300A), and the drawing of the changed rectangles (<see cref="IWorldUpdateHost.Changed"/>).
/// </remarks>
// orig: world_idle_pump sub_27661 exe 0x1CA61 (the world part), world_update_active_actor sub_273B3 exe 0x1C7B3 (the noncombat part),
// sub_294E4 exe 0x1E8E4 (the animation pass), the timer callback exe 0x25D18 (image 1DF3:29E8, seg_1df3 chunk 025D18); the maintainers' notes (not published)
// the combat branch (name 0x20 not 0) is CombatFlow.Update; the combat walk sub_26BB6 exe 0x1BFB6 is the cmove part's (CombatLinks.Walk)
public sealed class WorldUpdate
{
    /// <summary>The timer's rate in hertz.</summary>
    // orig: AIL_set_timer_frequency(timer, 0x60) in sub_2DF36 exe 0x23336..0x233F5
    public const int TicksPerSecond = 96;

    private const int PaletteCycleMask = 7;
    private const int GameTimeMask = 63;

    private readonly GameWorld _world;
    private readonly ActorUpdatePass _pass;
    private readonly NoncombatWalk _walk;

    /// <param name="world">the world to update; its animation cache must be attached (an <see cref="AnimationCache"/> made over its animations)</param>
    /// <param name="events">the script events the order callbacks (idle, visibility) and move events run</param>
    public WorldUpdate(GameWorld world, ScriptEvents events)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        ArgumentNullException.ThrowIfNull(events);
        Host = NullWorldUpdateHost.Instance;
        _pass = new ActorUpdatePass(world, events, new HostProxy(this));
        _walk = new NoncombatWalk(world, _pass, () => Running, () => world.Engine.Input.CursorSource);
        Stepping = new AnimationStepping(world, new HostProxy(this), () => world.Engine.Input.CursorSource, active => world.Engine.Input.CursorSource = active);
        world.Camera.Stepping = Stepping;
        world.Flow.Links.Visibility = events.Visibility;
        world.Attacks.AttackEvent = (attacker, target) => events.Attack(attacker, target);
        // orig: start_of_turn_check sub_8064B exe 0x781AB calls sub_7E49E (actor, 1): the flag word is 1 (an effect met again runs unless its class is 2)
        world.Flow.Links.Awareness = actor => Introduce(actor, 1);
        // orig: sub_28979 / sub_28B52 end with sub_294E4(DS:11B8 == 1), the animation pass, which clears the pending bits their placement set
        world.CombatMove.Start.AfterPlacement = () => AnimationPass(world.Engine.Input.UpdateMode == 1);
    }

    /// <summary>The host's services (sound, camera, redraw, the not yet ported fight and greeting).</summary>
    public IWorldUpdateHost Host { get; set; }

    /// <summary>The animation stepping (its tick-pending word and rectangles).</summary>
    public AnimationStepping Stepping { get; }

    /// <summary>The update pass over the order slots (its rolling cursor).</summary>
    public ActorUpdatePass Pass => _pass;

    /// <summary>Whether the world is running; the original's pump does nothing while it is 0.</summary>
    // orig: word DS:0BB6
    public bool Running { get => _world.WorldEnabled; set => _world.WorldEnabled = value; }

    /// <summary>The scene mode: while it is 2 the game time does not advance with the clock.</summary>
    // orig: word DS:0BC9
    public short SceneMode { get => _world.SceneMode; set => _world.SceneMode = value; }

    /// <summary>Set every 8th tick for the host's palette cycling; the host clears it.</summary>
    // orig: word DS:1194
    public bool PaletteDue { get; set; }

    /// <summary>The "a tick happened" flag the animation pass consumes; a v2 request seeds it.</summary>
    // orig: word DS:1F7E (set by every timer callback, cleared by the animation pass sub_3060C)
    public bool TickPending { get => Stepping.TickPending; set => Stepping.TickPending = value; }

    /// <summary>The direction the active actor began a step in during the last frame (<see cref="NoncombatWalk.NoDirection"/> for none).</summary>
    public int StepDirection { get; private set; } = NoncombatWalk.NoDirection;

    /// <summary>
    /// The timer routine: the clock advances, the animation pass may run again, every 8th tick palette cycling is due, and every
    /// 64th tick the game time advances when exploring in input mode 1.
    /// </summary>
    // orig: the timer callback exe 0x25D18 (82 bytes, image 1DF3:29E8, m3_chunk_025D18.asm): DS:1F7E = 1; DS:11D6 (uint32) += 1; if the clock
    // & 7 == 0 then DS:1194 = 1; if the clock & 63 == 0 and DS:11B8 == 1 and name 0x20 (377E:0019) == 0 and DS:0BC9 != 2 then name 0x29 += 1
    public void Tick()
    {
        var animations = _world.Engine.Animations;
        TickPending = true;
        animations.Clock++;
        if ((animations.Clock & PaletteCycleMask) == 0)
        {
            PaletteDue = true;
        }
        if ((animations.Clock & GameTimeMask) == 0 && _world.Engine.Input.UpdateMode == 1 && !_world.Registers.InCombat && SceneMode != SceneModes.Suspended)
        {
            _world.Registers.Time++;
        }
    }

    /// <summary>The hover highlight's look under the pointer (sub_28D26(0x270F)) the idle pump makes before the active-actor update; the interface's, none: nothing.</summary>
    // orig: sub_27661 exe 0x1CA61 (mode 1 with 377E:09039c set and DS:4979 below 4; the other modes with DS:11B8 not 0 and DS:4979 below 4; the interface tests its own gate)
    public Action? HoverPump { get; set; }

    // the selection word DS:4979 below which the pump looks under the pointer (a party member is selected)
    private const int HoverSourceLimit = 4;

    /// <summary>One main-loop iteration's world work.</summary>
    // orig: world_idle_pump sub_27661 exe 0x1CA61: input mode 1 updates the active actor; mode 5 (targeting) and the other modes
    // only do so in combat; then, unless the camera moved, the animation pass runs
    // orig: sub_317C7 exe 0x26BC7 (mapped by the gap audit: this reproduces it)
    public void Frame()
    {
        if (!Running)
        {
            return;
        }
        var scrolled = false;
        switch (_world.Engine.Input.UpdateMode)
        {
            case 1:
                // orig: mode 1 calls the hover highlight sub_28D26(0x270F) before the active-actor update (exe 0x1CAB2..0x1CAD5), and only in combat (the mode word
                // 377E:0019 not 0) with DS:4979 below 4: outside combat the pointer over a creature shows no name plate (sweeps/scripts/cr16-gpl062-x4)
                if (_world.Registers.InCombat && _world.Engine.Input.CursorSource < HoverSourceLimit)
                {
                    HoverPump?.Invoke();
                }
                scrolled = ActiveActorUpdate();
                // orig: sub_27661 exe 0x1CA61, input mode 1: after the active-actor update (near 1587:1B43) the timed event dispatch far 2267:0348
                // (sub_329B8 exe 0x27DB8) runs, in combat too: an effect of duration 0 (due now) expires in the same frame it was given
                _world.Time.Dispatch();
                break;
            case 5:
                break;
            default:
                // orig: the other modes (exe 0x1CB32): sub_28D26(0x270F) first when DS:11B8 is not 0 and DS:4979 is below 4, then the update in combat
                if (_world.Engine.Input.UpdateMode != 0 && _world.Engine.Input.CursorSource < HoverSourceLimit)
                {
                    HoverPump?.Invoke();
                }
                if (_world.Registers.InCombat)
                {
                    scrolled = ActiveActorUpdate();
                }
                break;
        }
        if (!scrolled)
        {
            AnimationPass(_world.Engine.Input.UpdateMode == 1);
        }
    }

    /// <summary>
    /// The active-actor update: in combat the turn machine (<see cref="Combat.CombatFlow.Update"/>) decides; outside it nothing happens while
    /// the active actor is mid-step, otherwise the noncombat walk runs. The camera follows a step the active actor began. Returns whether
    /// the camera moved.
    /// </summary>
    // orig: sub_273B3 exe 0x1C7B3 (the mode 0 path: exe 0x1C7C5..0x1C8DE, 0x1C919..0x1C9B7)
    // DIVERGENCE: outside combat an active actor that is not a visible combatant is not handled by the combat-mode check sub_41BE:0039
    // the original reaches then (mode 0 of the state machine), and its walk runs all the same
    internal bool ActiveActorUpdate()
    {
        StepDirection = NoncombatWalk.NoDirection;
        var active = _world.Engine.Input.CursorSource;
        if (_world.Registers.InCombat)
        {
            if (_world.Flow.Update(_walk.Run) is not { } direction)
            {
                return false;
            }
            StepDirection = direction;
            active = _world.Engine.Input.CursorSource;
        }
        else
        {
            if ((ushort)active < ActorTable.Capacity && _world.Actors.VisibleIndex(active) != -1)
            {
                if ((_world.Actors.Flags(active) & 0x20) != 0 || _world.Objects.Entry(active).Kind != ObjectKind.Combatant)
                {
                    return false;
                }
            }
            StepDirection = _walk.Run();
        }
        // orig: the camera follows the party's steps; in combat every active actor's
        if (StepDirection == NoncombatWalk.NoDirection || (active > 4 && !_world.Registers.InCombat))
        {
            return false;
        }
        var (x, y) = _world.Actors.CachedPosition(active);
        // orig: sub_324F3 moves the window and sub_31F58 redraws it (CameraScroll); DS:11B6 = 0 is set by the redraw's caller
        var followed = StepDirection;
        if (!_world.Camera.Follow(ref followed, x, y))
        {
            return false;
        }
        Host.Scrolled(followed);
        return true;
    }

    /// <summary>The animation pass: the pending commands step, the changed rectangles are drawn (the host paints them), and the steps that ended are completed.</summary>
    // orig: sub_294E4 exe 0x1E8E4 (sub_3060C at the view origin DS:1178/117A, the drawing, then sub_306DC)
    public void AnimationPass(bool includeMoving)
    {
        var view = _world.Engine.View;
        var count = Stepping.Pass(view.X, view.Y, includeMoving, out var changed, 0);
        if (changed)
        {
            view.Pending = 0;
            DrawChanged(view, count);
            Host.Changed([.. Stepping.Rectangles.Take(count)]);
        }
        if (count > 0)
        {
            Stepping.Complete(count);
        }
    }

    private const int ScreenRight = 0x13F;
    private const int ScreenBottom = 0xC7;
    private const int SceneDrawMask = 3;
    private const byte KeepsRectangle = 0x02;

    /// <summary>
    /// The world's part of the changed rectangles' redraw: the scene draw over the box that holds them on the screen, which builds the deferred
    /// objects the box reaches and leaves it as the visible list's last window. A rectangle counts with the actor's present sprite unless the
    /// actor's flag 2 is set; an actor without a bitmap, and a rectangle that misses the screen both before and now, add nothing.
    /// </summary>
    // the world's half of sub_2F51A (exe 0x2491A, whose pixels Presentation/WorldRenderer.cs and HoverRedraw.cs draw), called by sub_294E4 as
    // orig: sub_2F51A(view x, view y, 1, count, 1): while the animation commands are on
    // (DS:1F80), the union of the 10-byte records of DS:57D0 clipped to 0..319 x 0..199 (the left edge down and the right edge up to a
    // multiple of 4, less one), then the surface sub_1C02D and the scene draw sub_2DBD2(view x, view y, surface, 3); the pixels, the
    // background restore sub_31D62 and the interface redraw are the host's (Host.Changed). Recorded-session stage cr16-gpl052-b07: without this
    // draw the window the reclaim sub_2EEAC reads stayed where an awareness query left it, and the clones dropped other objects
    private void DrawChanged(Viewport view, int count)
    {
        if (!_world.Engine.Animations.CommandsEnabled || view.Caches is not { } caches)
        {
            return;
        }
        var actors = _world.Actors;
        int left = view.X, top = view.Y, right = view.X + ScreenRight, bottom = view.Y + ScreenBottom;
        var (boxLeft, boxRight, boxTop, boxBottom) = (20000, -20000, 20000, -20000);
        var any = false;
        foreach (var rectangle in Stepping.Rectangles.Take(count))
        {
            var actor = rectangle.Actor;
            if (actors.BitmapSlot(actor) == -1)
            {
                continue;
            }
            var (oldLeft, oldTop) = ((short)rectangle.X, (short)rectangle.Y);
            var (oldRight, oldBottom) = ((short)(rectangle.X + rectangle.Width), (short)(rectangle.Y + rectangle.Height));
            int nowLeft, nowTop, nowRight, nowBottom;
            if ((actors.Flags(actor) & KeepsRectangle) != 0)
            {
                (nowLeft, nowTop, nowRight, nowBottom) = (oldLeft, oldTop, oldRight, oldBottom);
            }
            else
            {
                var (x, y) = actors.SpriteOrigin(actor);
                var (width, height) = actors.BitmapSize(actor);
                (nowLeft, nowTop, nowRight, nowBottom) = (x, y, (short)(x + width), (short)(y + height));
            }
            var nowShows = !(nowRight < left || nowLeft > right || nowBottom < top) && nowTop <= bottom;
            if (!nowShows && (oldRight < left || oldLeft > right || oldBottom < top || oldTop > bottom))
            {
                continue;
            }
            var l = Math.Min(oldLeft, nowLeft);
            l = l > left ? l - left : 0;
            var t = Math.Min(oldTop, nowTop);
            t = t > top ? t - top : 0;
            var r = Math.Max(oldRight, nowRight);
            r = r < right ? r - left : ScreenRight;
            var b = Math.Max(oldBottom, nowBottom);
            b = b < bottom ? b - top : ScreenBottom;
            r = (r & -4) + 3;
            boxLeft = Math.Min(boxLeft, l & -4);
            boxRight = Math.Max(boxRight, r);
            boxTop = Math.Min(boxTop, t);
            boxBottom = Math.Max(boxBottom, b);
            any = true;
        }
        if (any)
        {
            // orig: the scene draw's range is the view origin to the surface's right and bottom edges (a native query of the GPL 52 spawns:
            // origin 1296,920, box 24,109..263,185, query 1296,920..1559,1105); the box's left and top only clip the pixels
            caches.Draw(view.X, view.Y, view.X + boxRight, view.Y + boxBottom, SceneDrawMask);
        }
    }

    /// <summary>Runs the animation pass a given number of times, each with the current input mode deciding whether moving actors take part (a count of 0 or less runs none).</summary>
    // orig: sub_8A00B exe 0x8256B matched: for n times sub_294E4(DS:11B8 == 1); the combat pump "redraw n times"; tests: WorldUpdateTests,
    // PlaythroughReplayTests (PlaythroughPresentation.Passes)
    public void PumpAnimation(short count)
    {
        for (short pass = 0; pass < count; pass++)
        {
            AnimationPass(_world.Engine.Input.UpdateMode == 1);
        }
    }

    /// <summary>Runs the animation pass until an actor's pending animation update is done, a given number of times over.</summary>
    /// <param name="actor">the actor whose record is watched</param>
    /// <param name="cycles">how many times to wait (a count of 0 or less waits for none)</param>
    /// <param name="yield">run before each pass: a host's clock yield at the wait loop (the playthrough delivers the render loop's quantum there)</param>
    // orig: sub_89FC8 exe 0x82528 matched (actor, cycles): for cycles times, do sub_294E4(DS:11B8 == 1) while bit 0 of the actor's record flags (DS:6694 + 32 * actor) is set; the
    // combat overlay's wait for an animation (the call sites of ITrapHost.WaitAnimation, IRequestHost.AnimateView and ICombatHost.Animate); tests: WorldUpdateTests,
    // PlaythroughReplayTests (the step-7 playthrough's waits, PlaythroughWaits.Animate)
    // C: the test is after the pass, so each cycle runs at least one pass; an actor whose bit never clears (no animation to step) keeps the original in its loop, and this too
    public void WaitAnimation(short actor, short cycles, Action? yield = null)
    {
        for (short cycle = 0; cycle < cycles; cycle++)
        {
            do
            {
                yield?.Invoke();
                AnimationPass(_world.Engine.Input.UpdateMode == 1);
            }
            while ((_world.Actors.Flags(actor) & 1) != 0);
        }
    }

    // orig: sub_7E49E exe 0x75D4E (actor, 0): the awareness pass of an actor that finished a step or started a turn (QueuedEffectVisuals.Contact); the host is told as well
    private void Introduce(int actor, int flag = 0)
    {
        _world.QueuedVisuals.Contact((short)actor, flag);
        Host.Introduced(actor);
    }

    // the host the pieces call: whatever the current Host is
    private sealed class HostProxy(WorldUpdate owner) : IWorldUpdateHost
    {
        public void PlaySound(byte sound) => owner.Host.PlaySound(sound);

        public void Introduced(int actor) => owner.Introduce(actor);

        // orig: sub_73A4B (CombatEntry.Prepare); the host is told as well
        public void HuntArrived(int tileX, int tileY)
        {
            owner._world.Combat.Prepare(tileX, tileY);
            owner.Host.HuntArrived(tileX, tileY);
        }

        // orig: sub_7C86D exe 0x73EBD (ItemTrade.Greeted); the host is told as well
        public void Greeted(int actor, int target)
        {
            owner._world.ItemTrade.Greeted(actor, target);
            owner.Host.Greeted(actor, target);
        }

        public void Changed(IReadOnlyList<UpdateRect> rectangles) => owner.Host.Changed(rectangles);
    }
}
