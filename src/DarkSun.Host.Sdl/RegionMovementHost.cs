using DarkSun.Core.World;

namespace DarkSun.Host.Sdl;

/// <summary>What the host does when the party leaves its region.</summary>
internal interface IRegionSwitch
{
    /// <summary>Puts the party in another region at a tile; whether the region could be shown.</summary>
    bool Enter(int region, int tileX, int tileY);
}

/// <summary>
/// The host's movement services: the move-onto-tile event reaches the scripts (<see cref="ScriptMovementHost"/>), the screen redraws
/// every frame (so refresh and the teleport services need nothing), and a region change goes to the session.
/// </summary>
// orig: the members' routines are named on IMovementHost
internal sealed class RegionMovementHost(Func<ScriptEvents> events, Func<IRegionSwitch?> regions, Action<string> log) : ScriptMovementHost(events)
{
    public override bool TransferToRegion(int actor, int region, int pixelX, int pixelY)
    {
        // orig: sub_72C33 moves one actor between region sessions (the outgoing bank and the incoming one)
        log($"Transfer of actor {actor} to region {region} ({pixelX}, {pixelY}): moving a single actor between region sessions is not modelled");
        return false;
    }


    public override void ChangeRegion(int region, int tileX, int tileY)
    {
        if (regions() is not { } switcher || !switcher.Enter(region, tileX, tileY))
        {
            log($"Change of region to {region} at tile ({tileX}, {tileY}) did not happen");
        }
    }
}
