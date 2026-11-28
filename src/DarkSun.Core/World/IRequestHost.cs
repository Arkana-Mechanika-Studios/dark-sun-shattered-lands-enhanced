namespace DarkSun.Core.World;

/// <summary>
/// What the Request services need from the host that the world does not model: the input device and cursor, the animation
/// resource cache and selector tables, the item template loader, and creating and animating visible objects (the world
/// removes them itself: <see cref="ActorRemoval"/>). Audio and rendering stay behind it. Each member names the original routine it stands for.
/// </summary>
// UNCERTAIN: the routines behind the input members are named by their effect in the maintainers' notes (not published) only
public interface IRequestHost
{
    /// <summary>Whether the control mode 3 cursor override is active.</summary>
    // orig: sub_7BEE0
    bool CursorOverrideActive();

    /// <summary>The resource the control mode 3 cursor override supplies.</summary>
    // orig: sub_7BEF3
    int CursorOverrideResource();

    /// <summary>Frees the overlay buffer at 3931:0037 when it is not null.</summary>
    // orig: sub_39FF8(buffer, 0) behind the null test of input_set_control_mode mode 5
    void ReleaseOverlayBuffer();

    /// <summary>Selects the cursor resource.</summary>
    // orig: sub_6C103(resource, serviceFlag)
    void SetCursor(int resource, bool service);

    /// <summary>Loads the animation resource a deferred (negative) actor animation names and returns its cache slot.</summary>
    // orig: sub_2F930(resource, 0x8000) behind sub_2F8C9 (exe 0x24CC9)
    short LoadAnimation(int resource);

    /// <summary>The animation selector word of a cache slot: entry 0 is the opening, 2 and 3 are portal states, 34 the toggled-off one.</summary>
    // orig: the 72-byte rows of the far table DS:57CC, read at slot * 72 + entry * 2
    ushort AnimationSelector(int slot, int entry);

    /// <summary>Resolves the actor's item template (loading its record when needed) and returns the catalog's answer: 9999 or more for none.</summary>
    // orig: sub_7CA20 exe 0x74070 matched (far 4281:0052)
    int ResolveItemTemplate(int actor);

    /// <summary>
    /// Creates a visible object for a template at a pixel position with no owner request (-1), height 0, class 0 and flags 3,
    /// and returns its actor handle (-1 or less for none).
    /// </summary>
    // orig: sub_2E48A(template, -1, x, y, 0, 0, 3)
    int CreateView(int template, int x, int y);

    /// <summary>Redraws the scene after the viewport moved.</summary>
    // orig: sub_292E1 and sub_71403, called by actor_center_view with redraw 1
    void RedrawView();

    /// <summary>Locks the display and runs the actor's animation for two update passes.</summary>
    // orig: sub_2849C, sub_89FC8(actor, 2) exe 0x82528
    void AnimateView(int actor);

    /// <summary>Unlocks the display after the actor's visible object was removed.</summary>
    // orig: sub_284FD(1), sub_284BD(0)
    void ReleaseView();

    /// <summary>Creates the replacement of a removed visible object; returns its actor handle, or -1 when it could not be created.</summary>
    // orig: sub_2E48A(template, -1, x, y, z, class, flags) exe 0x2388A, when the world has no actor creation of its own
    int CreateReplacement(int template, int x, int y, int z, int visibleClass, int flags);
}

/// <summary>A host with no devices: nothing is shown or loaded, and creating finds no room.</summary>
// DIVERGENCE: the world starts with this host; a deferred animation stays deferred and item templates are never found
public sealed class NullRequestHost : IRequestHost
{
    public static NullRequestHost Instance { get; } = new();

    /// <inheritdoc />
    public bool CursorOverrideActive() => false;

    /// <inheritdoc />
    public int CursorOverrideResource() => 0;

    /// <inheritdoc />
    public void ReleaseOverlayBuffer()
    {
    }

    /// <inheritdoc />
    public void SetCursor(int resource, bool service)
    {
    }

    /// <inheritdoc />
    public short LoadAnimation(int resource) => unchecked((short)-resource);

    /// <inheritdoc />
    public ushort AnimationSelector(int slot, int entry) => 0;

    /// <inheritdoc />
    public int ResolveItemTemplate(int actor) => ushort.MaxValue;

    /// <inheritdoc />
    public int CreateView(int template, int x, int y) => -1;

    /// <inheritdoc />
    public void RedrawView()
    {
    }

    /// <inheritdoc />
    public void AnimateView(int actor)
    {
    }

    /// <inheritdoc />
    public void ReleaseView()
    {
    }

    /// <inheritdoc />
    public int CreateReplacement(int template, int x, int y, int z, int visibleClass, int flags) => -1;
}
