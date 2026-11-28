using System.Text.Json.Nodes;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;
using DarkSun.Persistence;

namespace DarkSun.Host.Headless.Playthrough;

/// <summary>
/// The playthrough's source-bound clock yields: the three overlay-192
/// presentation waits of the original deliver native timer callbacks at the point in the frame where the original blocks, and nowhere else.
/// Host elapsed time never decides a delivery. Each delivery is a receipt in the event's <c>waits</c> array.
/// </summary>
internal sealed class PlaythroughWaits(PlayedGame game, FrameClock clock)
{
    /// <summary>A declared wait site: its logical name, the original function's file offset, the wait loop's displacement in it and the
    /// ticks it needs (the animation helper's ticks are the render loop's quantum per iteration).</summary>
    public sealed record Site(string Name, int FileOffset, int Relative, uint Ticks);

    // orig: sub_8A13E exe 0x8269E (42F2:0048), loop at +0x24B on the dword SS:BP-8 saved at entry: the damage number
    public static readonly Site CombatNumber = new("combat-number", 0x8269E, 0x24B, 40);

    // orig: sub_8A603 exe 0x82B63 (42F2:004D), loop at +0xE9 on the dword SS:BP-6: the combat message
    public static readonly Site CombatMessage = new("combat-message", 0x82B63, 0xE9, 40);

    // orig: sub_89FC8 exe 0x82528 (42F2:002F), the do/while at +0x1D around the redraw sub_294E4
    public static readonly Site CombatAnimation = new("combat-animation", 0x82528, 0x1D, 8);

    private readonly JsonArray _receipts = [];

    /// <summary>The receipts of the event being run.</summary>
    public JsonArray Receipts => _receipts;

    /// <summary>The ticks the waits of the event delivered.</summary>
    public uint Delivered { get; private set; }

    public void Begin()
    {
        _receipts.Clear();
        Delivered = 0;
    }

    /// <summary>A timed wait: the clock is saved at the function's entry and the loop spins until saved + duration (unsigned); the ticks
    /// are the original's timer callbacks, delivered here one by one.</summary>
    public void Wait(Site site)
    {
        var saved = clock.Tick;
        var target = unchecked(saved + site.Ticks);
        var before = clock.Tick;
        var needed = unchecked(target - before);
        for (uint i = 0; i < needed; i++)
        {
            game.Update.Tick();
        }
        Delivered += needed;
        _receipts.Add(new JsonObject
        {
            ["after_tick"] = clock.Tick,
            ["before_tick"] = before,
            ["file_offset"] = site.FileOffset,
            ["frame"] = clock.Started,
            ["relative"] = site.Relative,
            ["saved_tick"] = saved,
            ["site"] = site.Name,
            ["ticks"] = needed,
        });
    }

    /// <summary>
    /// Plays an actor's animation to its end, <paramref name="cycles"/> times: each iteration delivers the render loop's quantum, redraws
    /// (the animation pass) and tests the actor's flag bit 0, which the animation stepping clears when the animation ends.
    /// </summary>
    // sub_89FC8 is WorldUpdate.WaitAnimation; the playthrough's yield (the wait site CombatAnimation) runs before each pass
    // DIVERGENCE: a number that is not an actor slot (PlayObject passes an object handle) waits for nothing; the original reads past the actor records
    public void Animate(int actor, int cycles)
    {
        if (actor < 0 || actor >= ActorTable.Capacity)
        {
            return;
        }
        game.Update.WaitAnimation((short)actor, (short)cycles, () => Wait(CombatAnimation));
    }
}

/// <summary>
/// The playthrough host's presentation: what combat, the power engine and rest show. Nothing is drawn; the original's blocking waits yield
/// the clock (<see cref="PlaythroughWaits"/>), notices take the event's explicit acknowledgements, and an unplanned GUI wait fails.
/// </summary>
// DIVERGENCE: the presentation's display work (sounds, the projectile and impact animations' pixels) is not reproduced; the waits and the
// notices' acknowledgements are
internal sealed class PlaythroughPresentation(PlayedGame game, PlaythroughWaits waits, EventInput input, List<string> services)
    : ICombatHost, IPowerPresentation
{
    // ---- ICombatHost

    public void Pump()
    {
    }

    // sub_89FC8 with the playthrough's yield (PlaythroughWaits.Animate)
    public void Animate(int actor, int cycles)
    {
        var before = waits.Receipts.Count;
        waits.Animate(actor, cycles);
        services.Add($"animate {actor} x{cycles}: {waits.Receipts.Count - before} pass(es)");
    }

    // sub_8A00B (WorldUpdate.PumpAnimation): the redraw passes, with no clock wait
    public void Passes(int count) => game.Update.PumpAnimation((short)count);

    // orig: sub_292E1 exe 0x1E6E1 + sub_284FD: the scene redraw. Its pixels are not drawn, but the draw's effects on the world are made: the deferred objects in the window get
    // their actors and the actors without a bitmap slot their bitmaps (Viewport.Redraw -> ViewportCaches.Acquire)
    public void Redraw() => game.World.Engine.View.Redraw();

    public void CenterOn(int actor)
    {
    }

    /// <summary>The combat command menu (sub_5F861 over the world): a service event that opens it carries the choice as its next menu answer; an
    /// event with no answer left is an unplanned GUI wait (input exhausted).</summary>
    // orig: the popup sub_5F861 exe 0x54F21 suspends the scene while it waits (sub_27B2A: the world and the animations off; the native first poll shows
    // animation_enabled 0, world_enabled 0) and the caller sub_2871F resumes it (sub_27CC9) after the choice
    public int Menu(string title, IReadOnlyList<string> options)
    {
        var world = game.World;
        world.SuspendScene();
        var choice = input.ChooseCombatItem(title, options.Count);
        world.ResumeScene();
        return choice;
    }

    /// <summary>The generic notice (sub_5FCAE): its text, then the event's next explicit acknowledgement.</summary>
    public void Message(string text) => input.Notice(text);

    public void Sound(int id) => services.Add($"sound {id}");

    public void Music(int id) => services.Add($"music {id}");

    // ---- IPowerPresentation

    public int Mode => game.World.SceneMode;

    void IPowerPresentation.Sound(int sound) => services.Add($"sound {sound}");

    public void BeginAnimation()
    {
    }

    // the objects whose impact animation was started (the cast's second branch): it has no sub_89FC8 pump, only the removal
    private readonly HashSet<int> _impacts = [];

    /// <summary>The temporary effect object of the cast: a real actor made by the world's creation (the visible list, the handle, the tile
    /// bookkeeping), as the original's call does; -1 when the creation fails.</summary>
    // orig: sub_2E48A(image, -1, x, y, z, 5, 3) exe 0x2388A in sub_7D86B exe 0x7511B (the launch branch; the impact branch passes z 0 and flags 3 too)
    public int CreateObject(int image, int x, int y, int z)
    {
        services.Add($"create object {image} at ({x},{y},{z})");
        return game.World.Creation is { } creation ? creation.Create(image, -1, x, y, z, 5, 3) : -1;
    }

    /// <summary>The launch branch: the animation pumped to its end twice (sub_89FC8(object, 2): the combat-animation yields), then the object is
    /// removed with the repaint flags and the scene redrawn. The impact branch's flight is not pumped here.</summary>
    // orig: sub_7D86B exe 0x7511B: sub_89FC8(handle, 2); sub_2E839(visible index, 1, 0x10001); sub_284FD(1). The impact branch (after
    // StartImpact, sub_89975 exe 0x81ED5) calls no sub_89FC8: it goes from the flight to the same removal
    // DIVERGENCE: the impact flight sub_89975 (ported as W/ObjectFlight, wired in the SDL host's WorldPresentation) delivers no waits here; the removal follows it as in the original
    public void PlayObject(int handle)
    {
        if (!_impacts.Remove(handle))
        {
            waits.Animate(handle, 2);
        }
        game.World.Removal.Remove(game.World.Actors.VisibleIndex(handle), 1, ActorRemoval.RepaintFlags);
        services.Add($"remove object {handle}");
    }

    // orig: 42F2:002A = sub_89975 exe 0x81ED5 (object, x, y, scale 4): the object flies to the impact point, its animation stepping at each point (the bitmaps its commands
    // ask for take cache slots, the view follows it); the screen is not drawn
    public void StartImpact(int handle, int x, int y)
    {
        _impacts.Add(handle);
        Flight.FlyTo(handle, x, y, FlightScale);
    }

    // orig: sub_89F7E exe 0x824DE -> sub_89975 (a ranged attack's missile flies to its target)
    public void Missile(int missile, int target) => Flight.FlyToActor(missile, target, FlightScale);

    private const int FlightScale = 4;

    private ObjectFlight? _flight;

    private ObjectFlight Flight => _flight ??= new ObjectFlight(game.World, game.Update.Stepping, NullFlightScreen.Instance);

    public void EndAnimation()
    {
    }

    public void EffectVisual(int descriptor, int level, int allegiance, int sourceX, int sourceY, int x1, int y1, int x2, int y2) =>
        services.Add($"effect visual {descriptor} level {level} allegiance {allegiance} from ({sourceX},{sourceY}) ({x1},{y1})-({x2},{y2})");

    public void FlagVisual(int descriptor, int x1, int y1, int allegiance)
    {
    }

    /// <summary>The effect visual's drawing: the burst makes its effect object in the window and removes it again (the object's sprite takes a bitmap cache slot); the pixels are not drawn.</summary>
    // orig: sub_7DDF7 exe 0x756A7 ends in sub_7F83D (the burst, row byte 2 low nibble 1: SpellBurst.Play) or sub_7DFBA (the trail: EffectTrail.Play)
    // DIVERGENCE: the trail's drawing is not made here (no recording has shown it yet)
    public void EffectDrawn(EffectVisualDrawing drawing)
    {
        if (drawing.Style == 1)
        {
            _burst ??= new SpellBurst(game.World);
            _burst.Play(drawing.X, drawing.Y, drawing.Points, (short)drawing.Points.Count, (byte)drawing.Selector);
        }
    }

    private SpellBurst? _burst;

    void IPowerPresentation.Pump()
    {
    }

    public void AfterDamage(int source, int descriptor)
    {
    }

    void IPowerPresentation.Message(int text) => input.Notice($"power message {text}");

    /// <summary>The damage number over a target: the original holds it 40 ticks.</summary>
    // orig: 42F2:0048, sub_8A13E exe 0x8269E
    public void DamageShown(short damage, short target, ushort mask)
    {
        services.Add($"damage {damage} on {target} mask {mask}");
        waits.Wait(PlaythroughWaits.CombatNumber);
    }

    /// <summary>The combat message of a target: the original holds it 40 ticks.</summary>
    // orig: 42F2:004D, sub_8A603 exe 0x82B63
    public void TargetShown(short target)
    {
        services.Add($"target shown {target}");
        waits.Wait(PlaythroughWaits.CombatMessage);
    }
}

/// <summary>The playthrough host's devices: as the world's own null devices, except that a view object's animation plays to its end
/// through the source-bound animation yield.</summary>
internal sealed class PlaythroughRequestHost(PlayedGame game, PlaythroughWaits waits) : IRequestHost
{
    private readonly WorldRequestHost Devices = new(game.World);

    public bool CursorOverrideActive() => Devices.CursorOverrideActive();

    public int CursorOverrideResource() => Devices.CursorOverrideResource();

    public void ReleaseOverlayBuffer() => Devices.ReleaseOverlayBuffer();

    public void SetCursor(int resource, bool service) => Devices.SetCursor(resource, service);

    public short LoadAnimation(int resource) => Devices.LoadAnimation(resource);

    /// <summary>The selector word of a cache slot's animation: the loaded animation cache's own table (the rows of the far table DS:57CC).</summary>
    // orig: the 72-byte rows of the far table DS:57CC, read at slot * 72 + entry * 2 (AnimationCache.Selector)
    public ushort AnimationSelector(int slot, int entry) => Devices.AnimationSelector(slot, entry);

    public int ResolveItemTemplate(int actor) => Devices.ResolveItemTemplate(actor);

    public int CreateView(int template, int x, int y) => Devices.CreateView(template, x, y);

    public void RedrawView() => Devices.RedrawView();

    // orig: sub_2849C, sub_89FC8(actor, 2) exe 0x82528
    public void AnimateView(int actor) => waits.Animate(actor, 2);

    public void ReleaseView() => Devices.ReleaseView();

    public int CreateReplacement(int template, int x, int y, int z, int visibleClass, int flags) =>
        Devices.CreateReplacement(template, x, y, z, visibleClass, flags);
}
