namespace DarkSun.Core.World;

/// <summary>
/// The scrolling view onto the 2048 x 1568 pixel map: its 320 x 200 window's origin, and the services that move it and
/// show an object in it. These are transient engine globals; the save has no block for them.
/// </summary>
// orig: DS:1178/117A
// orig: sub_31F4D exe 0x2734D (mapped by the gap audit: this reproduces it)
public sealed class Viewport(ActorTable actors, IRequestHost host)
{
    public const int Width = 320;
    public const int Height = 200;
    public const int MapWidth = 2048;
    public const int MapHeight = 1568;
    private const int LastOriginX = MapWidth - Width;
    private const int LastOriginY = MapHeight - Height;

    /// <summary>The window's origin in map pixels.</summary>
    // orig: words DS:1178 and DS:117A
    public short X { get; set; }

    public short Y { get; set; }

    /// <summary>Set to 8 whenever the view is centered.</summary>
    // orig: word DS:2F46
    public short ScrollStep { get; set; }

    /// <summary>Cleared whenever the view is centered.</summary>
    // orig: word DS:11B6
    public short Pending { get; set; }

    /// <summary>Creates the visible object of a template at a pixel position for the view's create-animate-remove; without one the host does.</summary>
    // orig: sub_2E48A(template, -1, x, y, 0, 0, 3) exe 0x2388A; the world supplies its actor creation
    public Func<int, int, int, int>? Creator { get; set; }

    /// <summary>Removes the visible object at an index the way the view's create-animate-remove ends; the world supplies its actor removal.</summary>
    // orig: sub_2E839(visible, 1, 0x00010001) exe 0x23C39
    public Action<int>? Remover { get; set; }

    /// <summary>Whether a pixel lies strictly inside the window, with the original's signed words.</summary>
    // orig: the visibility test of view_create_animate_remove (exe 0x82ABE)
    public bool ContainsStrictly(int x, int y) =>
        (short)x > X && (short)(X + Width) > (short)x && (short)y > Y && (short)(Y + Height) > (short)y;

    /// <summary>
    /// Centers the window on an actor's cached position, snapped to 8 pixels and held inside the map, and redraws when asked
    /// to with 1.
    /// </summary>
    // orig: actor_center_view sub_293EF exe 0x1E7EF matched
    // C: word arithmetic; a negative origin becomes 0, and an origin whose window passes the map's edge becomes the last one
    public void CenterOn(int actor, int redraw)
    {
        var (cachedX, cachedY) = actors.CachedPosition(actor);
        X = Clamp((short)(cachedX - Width / 2) & ~7, LastOriginX);
        Y = Clamp((short)(cachedY - Height / 2) & ~7, LastOriginY);
        ScrollStep = 8;
        if ((short)redraw == 1)
        {
            Redraw();
        }
        Pending = 0;
    }

    /// <summary>
    /// The camera service: puts the window's origin near a map pixel (the pixel less half the window, snapped down to 8 and held inside
    /// the map), and redraws when asked to with 1. A redraw builds the actors of the static objects the new window shows.
    /// </summary>
    // orig: sub_29471 exe 0x1E871 (matched; seg_191f, 4 args of a 16 bit word each, the third is the redraw flag): the same arithmetic
    // as actor_center_view with the pixel given directly; DS:2F46 = 8 (sub ds_set_word_2f46_to_8), DS:11B6 = 0
    public void SetCamera(int x, int y, int redraw)
    {
        X = Clamp((short)(x - Width / 2) & ~7, LastOriginX);
        Y = Clamp((short)(y - Height / 2) & ~7, LastOriginY);
        ScrollStep = 8;
        if ((short)redraw == 1)
        {
            Redraw();
        }
        Pending = 0;
    }

    /// <summary>The static objects a redraw builds the actors of; none until the world's actor creation is attached.</summary>
    public ViewportCaches? Caches { get; set; }

    // orig: sub_292E1 exe 0x1E6E1: sub_31C0E and sub_2DBD2 (draw the window: the deferred static objects it shows get their actors),
    // the interface sub_2994A / sub_29908, DS:11B6 = 0; then sub_71403 (the screen update)
    // orig: sub_292E1 exe 0x1E6E1 (mapped by the gap audit: this reproduces it)
    /// <summary>Draws the scene for the window's present origin (the object flight, sub_89975, calls it on its own).</summary>
    public void Redraw()
    {
        Caches?.Acquire(X, Y);
        host.RedrawView();
    }

    /// <summary>
    /// Creates an object for a template at a pixel position when that position is inside the window or the creation is forced,
    /// plays its animation and removes it. An object created outside the window first brings the window to it, and the window stays there.
    /// </summary>
    // orig: view_create_animate_remove sub_8A55E exe 0x82ABE (typed assembly); Request 17 passes force 1
    public void CreateAnimateRemove(int template, int x, int y, int force)
    {
        var inside = ContainsStrictly(x, y);
        if (!inside && (short)force == 0)
        {
            return;
        }
        var actor = Creator is { } create ? create((short)template, (short)x, (short)y) : host.CreateView((short)template, (short)x, (short)y);
        // orig: only a result greater than -1 continues
        if (actor <= -1)
        {
            return;
        }
        if (!inside)
        {
            CenterOn(actor, 1);
        }
        // orig: sub_2849C and the animation passes (sub_89FC8(actor, 2)), then the removal of the actor's visible object, then
        // sub_284FD(1) and sub_284BD(0)
        host.AnimateView(actor);
        Remover?.Invoke(actors.VisibleIndex(actor));
        host.ReleaseView();
    }

    private static short Clamp(int origin, int last) => (short)(origin < 0 ? 0 : origin > last ? last : origin);
}
