namespace DarkSun.Core.World;

/// <summary>
/// The engine services behind the Request kinds that act on music, input, animation, portals and the view, with the state
/// each keeps, over one host for the devices they reach.
/// </summary>
// orig: the maintainers' notes (not published); Request kinds 2, 5, 9, 15, 16, 17 and the Music opcode
public sealed class EngineServices
{
    private readonly HostSlot _slot;

    public EngineServices(Objects.ObjectStore objects, ActorTable actors, IRequestHost? host = null)
    {
        _slot = new HostSlot { Target = host ?? NullRequestHost.Instance };
        Music = new MusicState();
        Input = new InputControl(_slot);
        Animations = new ActorAnimations(actors, _slot);
        Portals = new Portals(objects, actors, Animations, _slot);
        View = new Viewport(actors, _slot);
    }

    /// <summary>The host's devices; a host may install its own after the load (every service reaches it through one slot).</summary>
    public IRequestHost Host { get => _slot.Target; set => _slot.Target = value ?? NullRequestHost.Instance; }
    /// <summary>The music state.</summary>
    public MusicState Music { get; }

    /// <summary>The input mode and cursor control.</summary>
    public InputControl Input { get; }

    /// <summary>The actors' animation commands.</summary>
    public ActorAnimations Animations { get; }

    /// <summary>The portals (doors and gates).</summary>
    public Portals Portals { get; }

    /// <summary>The view window onto the map.</summary>
    public Viewport View { get; }
}

/// <summary>The one place the engine services reach the host through, so that a host installed after the load is the one every service calls.</summary>
internal sealed class HostSlot : IRequestHost
{
    public IRequestHost Target { get; set; } = NullRequestHost.Instance;

    /// <inheritdoc />
    public bool CursorOverrideActive() => Target.CursorOverrideActive();

    /// <inheritdoc />
    public int CursorOverrideResource() => Target.CursorOverrideResource();

    /// <inheritdoc />
    public void ReleaseOverlayBuffer() => Target.ReleaseOverlayBuffer();

    /// <inheritdoc />
    public void SetCursor(int resource, bool service) => Target.SetCursor(resource, service);

    /// <inheritdoc />
    public short LoadAnimation(int resource) => Target.LoadAnimation(resource);

    /// <inheritdoc />
    public ushort AnimationSelector(int slot, int entry) => Target.AnimationSelector(slot, entry);

    /// <inheritdoc />
    public int ResolveItemTemplate(int actor) => Target.ResolveItemTemplate(actor);

    /// <inheritdoc />
    public int CreateView(int template, int x, int y) => Target.CreateView(template, x, y);

    /// <inheritdoc />
    public void RedrawView() => Target.RedrawView();

    /// <inheritdoc />
    public void AnimateView(int actor) => Target.AnimateView(actor);

    /// <inheritdoc />
    public void ReleaseView() => Target.ReleaseView();

    /// <inheritdoc />
    public int CreateReplacement(int template, int x, int y, int z, int visibleClass, int flags) =>
        Target.CreateReplacement(template, x, y, z, visibleClass, flags);
}
