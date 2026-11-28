namespace DarkSun.Core.World;

/// <summary>
/// What moving actors needs of the host that the world does not model: the move-onto-tile event, the screen refresh, the
/// preparation and the post-placement service of a teleport, and the region transitions. Each member names the original
/// routine it stands for.
/// </summary>
// UNCERTAIN: the routines behind the preparation, post-placement and refresh members are named by their place in
// actor_teleport only; the original's effect on the video state is the host's
public interface IMovementHost
{
    /// <summary>
    /// The move-onto-tile event for an actor: the move triggers (tile, then box) run when the actor reaches a tile. The tile is
    /// in tiles from the path service and in pixels from a teleport (the original passes the placement's pixel centre).
    /// </summary>
    // orig: sub_13BA1 exe 0x8FA1 (ScriptEvents.MoveTile); mode 0 for the selected party member, 1 for another one, 2 else
    void Moved(int actor, int x, int y, int mode);

    /// <summary>The service every teleport starts with (it releases the previous scene's buffers).</summary>
    // orig: sub_856F5 (far 05C8:0039)
    void PrepareTeleport();

    /// <summary>The refresh a teleport ends with, unless it centred the view on the selected party member.</summary>
    // orig: sub_292E1 then sub_284FD(1)
    void Refresh();

    /// <summary>The service a successful same-region placement ends with; Teleport passes 0.</summary>
    // orig: sub_res_1a2f1 (far 00A0:0251) with the post-placement byte
    void PostPlacement(byte service);

    /// <summary>Moves an actor into another region at a pixel centre; whether it worked.</summary>
    // orig: sub_72C33 (far 0560:009D), the region-session transfer
    bool TransferToRegion(int actor, int region, int pixelX, int pixelY);

    /// <summary>Changes the party's region.</summary>
    // orig: gpl_disk_change_region (the party variant of sub_73F97)
    void ChangeRegion(int region, int tileX, int tileY);
}

/// <summary>A host with no screen or region loader: events do not run, transfers fail.</summary>
// DIVERGENCE: the world starts with this host; the lockstep host replaces it
public sealed class NullMovementHost : IMovementHost
{
    public static NullMovementHost Instance { get; } = new();

    public void Moved(int actor, int x, int y, int mode)
    {
    }

    public void PrepareTeleport()
    {
    }

    public void Refresh()
    {
    }

    public void PostPlacement(byte service)
    {
    }

    public bool TransferToRegion(int actor, int region, int pixelX, int pixelY) => false;

    public void ChangeRegion(int region, int tileX, int tileY)
    {
    }
}
