using DarkSun.Content.Graphics;
using DarkSun.Core.World;
using DarkSun.Core.World.Powers;
using DarkSun.Core.World.Resting;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;

namespace DarkSun.Host.Sdl;

/// <summary>What the world's presentation needs of the SDL host.</summary>
/// <param name="DrawScene">draws the world (and what the host keeps over it: the cursor) onto the session page, the redraw of the scene</param>
/// <param name="Show">shows the page (the display exchange), pacing a frame</param>
/// <param name="Hold">lets game ticks pass (the clock advances by that many, the host redraws as it likes)</param>
/// <param name="Sprite">the picture of an actor at a frame</param>
/// <param name="Log">where the notes of what has no screen yet go</param>
// orig: the display exchange sub_284FD (1), the scene redraw sub_292E1 and the clock waits of the animation helpers; the host supplies them
internal sealed record WorldPresentationHost(Action<IndexedCanvas> DrawScene, Action Show, Action<int> Hold, Func<int, int, IndexedImage?> Sprite, Action<string>? Log = null);

/// <summary>
/// The SDL game's presentation of powers: what a cast shows (<see cref="IPowerPresentation"/>: the effect object made at the caster's place and played to its end, the
/// impact flight, the burst of particles), the burst's screen (<see cref="IBurstView"/>), the flight of an object over the map (<see cref="IFlightScreen"/> through the
/// stack's two pages) and the trap's animation wait (<see cref="ITrapHost"/>). It mirrors the headless playthrough host's presentation: the same objects are created and
/// removed in the same order, and the waits deliver the same ticks; the difference is that the frames are drawn onto the session page and shown.
/// </summary>
// orig: sub_7D86B exe 0x7511B (the direct cast's far calls sub_29C5F, sub_2849C, sub_2E48A, sub_89FC8, sub_2E839, sub_284FD, sub_284BD, sub_2932F), the burst's screen steps
// (sub_7F83D: sub_2849C, sub_31AB2 / sub_24A90, the particle draw 1DF3:2ADC, the flip sub_1F014, sub_284FD, sub_284BD), the flight screen of sub_89975 and the trap's sub_89FC8
// C: the sound is the session's (GameSession routes it), the power messages (sub_5FCAE with DS offsets) go to GuiInterface.Message (WorldWindow.ConnectInterface), the flag visual (sub_83617)
// creates its creature in the Core (PowerEngine.FlagVisualCast) and the trail visual sub_7DFBA makes its objects and records, which the scene redraw draws; a no-frame host (the headless test) shows
// nothing but still delivers the ticks
internal sealed class WorldPresentation : IPowerPresentation, IBurstView, ITrapHost
{
    // orig: sub_89FC8's wait loop yields the render loop's quantum (PlaythroughWaits.CombatAnimation: 8 ticks)
    private const int AnimationTicks = 8;
    private const int FlightScale = 4;

    private readonly GameWorld _world;
    private readonly GuiStack _stack;
    private readonly WorldPresentationHost _host;
    private readonly SceneFlightScreen _screen;
    private readonly HashSet<int> _impacts = [];
    private ObjectFlight? _flight;
    private SpellBurst? _burst;

    public WorldPresentation(GameWorld world, WorldUpdate update, GuiStack stack, WorldPresentationHost host)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        Update = update ?? throw new ArgumentNullException(nameof(update));
        _stack = stack ?? throw new ArgumentNullException(nameof(stack));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _screen = new SceneFlightScreen(stack, host);
    }

    /// <summary>The world's update (the animation pass the waits run).</summary>
    public WorldUpdate Update { get; }

    /// <summary>The objects created for effects, in order (image, place, handle): what a cast made.</summary>
    public List<(int Image, int X, int Y, int Z, int Handle)> Created { get; } = [];

    /// <summary>The frames the burst and the flights showed.</summary>
    public int Frames { get; private set; }

    /// <summary>
    /// The interface's damage number over a creature (<c>GuiInterface.DamageShown</c>), which holds it for 40 ticks itself; none (a host without the interface) holds the 40 ticks here and draws nothing.
    /// </summary>
    // orig: 42F2:0048, sub_8A13E exe 0x8269E
    public Action<short, short, ushort>? DamageBubble { get; set; }

    /// <summary>The interface's message icon of a party member's turn (<c>GuiInterface.TargetShown</c>), which holds it for 40 ticks itself; none holds the 40 ticks here.</summary>
    // orig: 42F2:004D, sub_8A603 exe 0x82B63
    public Action<short>? TargetBubble { get; set; }

    /// <summary>The interface's message window for a text of the executable's data segment (<c>GuiInterface.Message</c>); none logs the offset.</summary>
    // orig: sub_5FCAE (DS:offset)
    public Action<int>? MessageWindow { get; set; }

    /// <summary>Takes the display hold at the start of a burst (<c>GuiInterface.HoldDisplay</c>), which the burst's end releases through the request host; none holds nothing.</summary>
    // orig: sub_2849C, the first call of sub_7F83D
    public Action? DisplayHold { get; set; }

    /// <summary>Makes the world use this presentation for casts, bursts and traps.</summary>
    public void Connect()
    {
        _world.Powers.Presentation = this;
        _world.Traps.Host = this;
        _burst = new SpellBurst(_world) { View = this };
    }

    // ---- IPowerPresentation

    /// <inheritdoc />
    public int Mode => _world.SceneMode;

    /// <inheritdoc />
    public void Sound(int sound)
    {
        _host.Log?.Invoke($"sound {sound}");
        SoundOut?.Invoke(sound);
    }

    /// <summary>Where the presentation's sounds go once the session has a sound (<see cref="GameSession.ConnectSound"/>).</summary>
    public Action<int>? SoundOut { get; set; }

    /// <inheritdoc />
    public void BeginAnimation()
    {
    }

    /// <inheritdoc />
    // orig: sub_2E48A(image, -1, x, y, z, 5, 3) exe 0x2388A: a real actor made by the world's creation; -1 when it fails
    public int CreateObject(int image, int x, int y, int z)
    {
        var handle = _world.Creation is { } creation ? creation.Create(image, -1, x, y, z, 5, 3) : -1;
        Created.Add((image, x, y, z, handle));
        return handle;
    }

    /// <inheritdoc />
    // orig: sub_89FC8(handle, 2), sub_2E839(visible index, 1, 0x10001), sub_284FD(1); the impact branch (after StartImpact) has no sub_89FC8 pump, only the removal
    public void PlayObject(int handle)
    {
        if (!_impacts.Remove(handle))
        {
            Animate(handle, 2);
        }
        _world.Removal.Remove(_world.Actors.VisibleIndex(handle), 1, ActorRemoval.RepaintFlags);
        Redraw();
    }

    /// <inheritdoc />
    // orig: 42F2:002A = sub_89975 (object, x, y, scale 4): the object flies to the impact point
    public void StartImpact(int handle, int x, int y)
    {
        _impacts.Add(handle);
        Flight.FlyTo(handle, x, y, FlightScale);
    }

    /// <summary>A ranged attack's missile flies to its target (for the combat host to call).</summary>
    // orig: sub_89F7E exe 0x824DE -> sub_89975
    public void Missile(int missile, int target) => Flight.FlyToActor(missile, target, FlightScale);

    private ObjectFlight Flight => _flight ??= new ObjectFlight(_world, Update.Stepping, _screen);

    /// <inheritdoc />
    public void EndAnimation()
    {
    }

    /// <inheritdoc />
    public void EffectVisual(int descriptor, int level, int allegiance, int sourceX, int sourceY, int x1, int y1, int x2, int y2)
    {
    }

    /// <inheritdoc />
    // orig: sub_7DDF7 exe 0x756A7 ends in sub_7F83D (the burst, row byte 2 low nibble 1: SpellBurst.Play) or sub_7DFBA (the trail)
    // C: sub_7DFBA draws no pixels itself; the trail's redraws reach WorldRenderer.DrawRecord through the scene redraw (EffectTrail.Play)
    public void EffectDrawn(EffectVisualDrawing drawing)
    {
        if (drawing.Style == 1)
        {
            (_burst ??= new SpellBurst(_world) { View = this }).Play(drawing.X, drawing.Y, drawing.Points, (short)drawing.Points.Count, (byte)drawing.Selector);
        }
        else
        {
            // orig: sub_7DFBA exe 0x7586A (x, y, points, count, frames, damage, gate, kind, level, allegiance): the trail's effect object, its visual records and the contact pass
            // of the creatures near its points (the queued effects); the scene redraw draws its records
            Trail.Play(drawing.X, drawing.Y, drawing.Points, (short)drawing.Points.Count, (short)drawing.Frames, drawing.Damage, (short)drawing.Gate, (byte)drawing.Selector,
                (byte)drawing.Level, (byte)drawing.Allegiance);
        }
    }

    private EffectTrail? _trail;

    private EffectTrail Trail => _trail ??= new EffectTrail(_world, Update.Stepping, new TrailHost(this), _world.QueuedVisuals,
        new EffectObjects(_world, _world.QueuedVisuals), new VisualRecords(_world.Actors, _world.Resolver.Visible));

    // the host's redraw of the view and the interface panels that the trail asks for every few points
    // orig: sub_2F51A (the view's origin, 1, 0x10001L) and sub_29908 (0x10001L)
    private sealed class TrailHost(WorldPresentation owner) : IHoverHost
    {
        public void RestorePanels()
        {
        }

        public int RedrawView(int viewX, int viewY)
        {
            owner.Redraw();
            return 0;
        }

        public void DrawPanels()
        {
        }
    }

    /// <inheritdoc />
    public void FlagVisual(int descriptor, int x1, int y1, int allegiance)
    {
    }

    /// <inheritdoc />
    public void Pump()
    {
    }

    /// <inheritdoc />
    public void AfterDamage(int source, int descriptor)
    {
    }

    /// <inheritdoc />
    // orig: sub_5FCAE (DS:text): the interface's message window shows the text at that offset of the data segment; the offset is logged when the host has no interface
    public void Message(int text)
    {
        if (MessageWindow is { } show)
        {
            show(text);
            return;
        }
        _host.Log?.Invoke($"power message {text}");
    }

    /// <inheritdoc />
    // orig: 42F2:0048, sub_8A13E exe 0x8269E: the number is held 40 ticks
    // DIVERGENCE: the interface (DamageBubble) draws the number and holds the 40 ticks through its own wait; a host without it only holds them
    public void DamageShown(short damage, short target, ushort mask)
    {
        _host.Log?.Invoke($"damage {damage} on {target}");
        if (DamageBubble is { } bubble)
        {
            bubble(damage, target, mask);
            return;
        }
        _host.Hold(40);
    }

    /// <inheritdoc />
    // orig: 42F2:004D, sub_8A603 exe 0x82B63: the message is held 40 ticks
    public void TargetShown(short target)
    {
        if (TargetBubble is { } bubble)
        {
            bubble(target);
            return;
        }
        _host.Hold(40);
    }

    // ---- ITrapHost

    /// <inheritdoc />
    // orig: sub_89FC8(actor, cycles) exe 0x82528
    public void WaitAnimation(int actor, int cycles) => Animate(actor, cycles);

    // sub_89FC8 with the host's yield: the quantum of ticks, then the scene redrawn and shown; a number that is not an actor slot waits for nothing
    // DIVERGENCE: as the playthrough's, an object handle outside the actor table waits for nothing (the original reads past the actor records)
    private void Animate(int actor, int cycles)
    {
        if (actor < 0 || actor >= ActorTable.Capacity)
        {
            return;
        }
        Update.WaitAnimation((short)actor, (short)cycles, () =>
        {
            _host.Hold(AnimationTicks);
            Redraw();
        });
    }

    // orig: sub_292E1 + sub_284FD(1): the scene redrawn and the exchange shown
    private void Redraw()
    {
        _host.DrawScene(_stack.Screen);
        _host.Show();
    }

    // ---- IBurstView

    /// <inheritdoc />
    // orig: sub_2849C, sub_31AB2, sub_24A90 (1, DS:116E): the display held and the page the particles go over saved (the scene on the working page)
    void IBurstView.Begin()
    {
        DisplayHold?.Invoke();
        _screen.SaveScene();
    }

    /// <inheritdoc />
    // orig: 1DF3:2ADC (the scene's record draw of the effect object at the screen position)
    void IBurstView.Particle(int pass, int x, int y, int image, int handle)
    {
        var frame = _world.Actors.BitmapFrame(handle);
        if (_host.Sprite(handle, frame) is { } sprite)
        {
            _stack.Screen.Draw(sprite, x, y, false);
        }
    }

    /// <inheritdoc />
    // orig: sub_1F014 (-1) with the page restore sub_24A90 (0, 1)
    void IBurstView.ShowFrame()
    {
        Frames++;
        _host.Show();
        _screen.RestoreScene();
    }

    /// <inheritdoc />
    void IBurstView.Restore()
    {
        Frames++;
        _host.Show();
        _screen.RestoreScene();
    }

    /// <summary>The flight's screen: the stack's two pages, the scene on the working page, frames put through the windows.</summary>
    // orig: the surface calls of sub_89975 (FlightScreen over GraphicsSurfaces and SurfaceCanvases); sub_284FD(1) is the host's show
    private sealed class SceneFlightScreen(GuiStack stack, WorldPresentationHost host) : IFlightScreen
    {
        private readonly FlightScreen _screen = new(stack.Surfaces, stack.Canvases, host.Sprite, () => { });
        private const ushort WorkingPage = 1;

        /// <summary>The scene is drawn on the visible page and copied to the working page.</summary>
        public void SaveScene()
        {
            host.DrawScene(stack.Screen);
            var working = stack.Canvases.Canvas(WorkingPage);
            Array.Copy(stack.Screen.Pixels, working.Pixels, working.Pixels.Length);
            Array.Copy(stack.Screen.Covered, working.Covered, working.Covered.Length);
        }

        /// <summary>The visible page gets back the saved scene.</summary>
        public void RestoreScene()
        {
            var working = stack.Canvases.Canvas(WorkingPage);
            Array.Copy(working.Pixels, stack.Screen.Pixels, working.Pixels.Length);
            Array.Copy(working.Covered, stack.Screen.Covered, working.Covered.Length);
        }

        // the scene as it is now (the view may have scrolled) on both pages, shown
        public void Present()
        {
            SaveScene();
            host.Show();
        }

        public bool Open() => _screen.Open();

        public void Frame(FlightFrame frame)
        {
            _screen.Frame(frame);
            host.Show();
        }

        public void Close() => _screen.Close();
    }
}
