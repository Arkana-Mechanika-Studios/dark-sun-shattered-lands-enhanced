namespace DarkSun.Core.World;

/// <summary>
/// What the per-frame world update needs of the host: the sound an animation command plays, the camera following the selected party
/// member, the redraw, and what the world tells it of the awareness list, a hunt's arrival and a greeting (the world runs those itself:
/// WorldUpdate.HostProxy).
/// </summary>
public interface IWorldUpdateHost
{
    /// <summary>An animation command plays a sound.</summary>
    // orig: sub_29C5F exe 0x1F05F (the sound byte of a command record)
    void PlaySound(byte sound);

    /// <summary>An actor finished a step: it and the ones near it notice each other.</summary>
    // orig: sub_7E49E exe 0x75D4E (the awareness list), called through the overlay stub 428F:005C by sub_318B2 exe 0x26CB2
    void Introduced(int actor);

    /// <summary>A hunting actor reached its target's neighbourhood outside combat: the original starts a fight at the actor's tile.</summary>
    // orig: sub_73A4B exe 0x6A6BB (overlay stub 4251:006B), called by the update pass for order kind 18
    void HuntArrived(int tileX, int tileY);

    /// <summary>An actor with an order of kind 10 came next to its target: the original runs the pair's interaction.</summary>
    // orig: sub_7C86D exe 0x73EBD (overlay stub 4281:0057), called by the update pass for order kind 10
    void Greeted(int actor, int target);

    /// <summary>
    /// The camera followed the selected party member that began a step in a direction (0..7): the world moved the view
    /// (<see cref="CameraScroll.Follow"/>) and skips the animation pass of this frame; the host draws the new view.
    /// </summary>
    // orig: the drawing of sub_31F58 exe 0x27358 (the movement is sub_324F3 exe 0x278F3), called by world_update_active_actor sub_273B3 exe 0x1C7B3
    void Scrolled(int direction)
    {
    }

    /// <summary>Something visible changed in this frame's animation pass (the original redraws the changed rectangles).</summary>
    // orig: sub_299CD, sub_2F51A and sub_29908, called by sub_294E4 exe 0x1E8E4 when sub_3060C reports a change
    void Changed(IReadOnlyList<UpdateRect> rectangles);
}

/// <summary>A rectangle the animation pass marks for redraw, in map pixels, with the actor it belongs to.</summary>
// orig: the ten-byte records at DS:57D0 (x, y, width, height, actor)
public readonly record struct UpdateRect(int X, int Y, int Width, int Height, int Actor);

/// <summary>A host that shows nothing and plays nothing.</summary>
// C: the world update starts with this host; the hunt's arrival (Combat.Prepare, sub_73A4B) and the greeting (ItemTrade.Greeted, sub_7C86D) run in WorldUpdate.HostProxy
// before a host is told, and the kind-19 attack at its arrival in ActorUpdatePass
public sealed class NullWorldUpdateHost : IWorldUpdateHost
{
    public static NullWorldUpdateHost Instance { get; } = new();

    public void PlaySound(byte sound)
    {
    }

    public void Introduced(int actor)
    {
    }

    public void HuntArrived(int tileX, int tileY)
    {
    }

    public void Greeted(int actor, int target)
    {
    }

    public void Changed(IReadOnlyList<UpdateRect> rectangles)
    {
    }
}
