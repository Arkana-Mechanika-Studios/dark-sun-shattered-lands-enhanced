namespace DarkSun.Core.World;

/// <summary>
/// The request host of a game's world: the parts of <see cref="IRequestHost"/> the world can answer itself (the item template an actor stands for
/// and the animation cache's selector table) come from the world, and the devices (cursor, display, creating visible objects) from the host it is given.
/// </summary>
/// <param name="world">the world whose item trade and animation cache answer</param>
/// <param name="devices">the display and input devices (none by default: <see cref="NullRequestHost"/>)</param>
// orig: sub_7CA20 exe 0x74070 (ItemTrade.ResolveItemTemplate); the 72-byte rows of the far table DS:57CC (AnimationCache.Selector); sub_2F930 (AnimationCache.Acquire)
// DIVERGENCE: the devices are those of the host that wraps this (the display, the cursor, creating and animating view objects); without them doors, gates and
// beds change their state and animation command, and nothing is shown
public sealed class WorldRequestHost(GameWorld world, IRequestHost? devices = null) : IRequestHost
{
    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly IRequestHost _devices = devices ?? NullRequestHost.Instance;

    /// <inheritdoc />
    // orig: sub_7BEE0 (ItemTrade.HasHeldItem): the held-item word DS:17A0 is not -1, so the input mode 3 an exit with an item held sets stays 3 (native
    // sweeps/screens/cr16-screen-inventory-exit-held-s1: the mode is 3 after the inventory's EXIT and through the frames)
    public bool CursorOverrideActive() => _world.ItemTrade.HasHeldItem;

    /// <inheritdoc />
    // orig: sub_7BEF3 (ContainerInventory.HeldIcon): the held item's icon word
    public int CursorOverrideResource() => _world.Containers.HeldIcon();

    /// <inheritdoc />
    public void ReleaseOverlayBuffer() => _devices.ReleaseOverlayBuffer();

    /// <inheritdoc />
    public void SetCursor(int resource, bool service) => _devices.SetCursor(resource, service);

    /// <inheritdoc />
    public short LoadAnimation(int resource) =>
        _world.Engine.Animations.Cache is { } cache ? cache.Acquire((ushort)resource) : _devices.LoadAnimation(resource);

    /// <inheritdoc />
    public ushort AnimationSelector(int slot, int entry) =>
        _world.Engine.Animations.Cache is { } cache && (uint)slot < AnimationCache.Slots ? cache.Selector(slot, entry) : _devices.AnimationSelector(slot, entry);

    // orig: sub_7CA20 exe 0x74070
    /// <inheritdoc />
    public int ResolveItemTemplate(int actor) => _world.ItemTrade.ResolveItemTemplate(actor);

    /// <inheritdoc />
    public int CreateView(int template, int x, int y) => _devices.CreateView(template, x, y);

    /// <inheritdoc />
    public void RedrawView() => _devices.RedrawView();

    /// <inheritdoc />
    public void AnimateView(int actor) => _devices.AnimateView(actor);

    /// <inheritdoc />
    public void ReleaseView() => _devices.ReleaseView();

    /// <inheritdoc />
    public int CreateReplacement(int template, int x, int y, int z, int visibleClass, int flags) =>
        _devices.CreateReplacement(template, x, y, z, visibleClass, flags);
}
