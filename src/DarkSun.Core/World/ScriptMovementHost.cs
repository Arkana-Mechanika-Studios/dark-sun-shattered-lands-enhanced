namespace DarkSun.Core.World;

/// <summary>
/// A movement host whose move-onto-tile event runs the region's move triggers through <see cref="ScriptEvents"/>; the rest of the
/// movement services do nothing here and can be overridden by a host that has a screen and a region loader.
/// </summary>
// orig: sub_13BA1 exe 0x8FA1 (ScriptEvents.MoveTile), called by actor_run_order_path exe 0x1FFAF with the priority 0 (selected party
// member), 1 (another one) or 2; tests: WorldUpdateTests
public class ScriptMovementHost(Func<ScriptEvents> events) : IMovementHost
{
    public ScriptMovementHost(ScriptEvents events)
        : this(() => events)
    {
    }

    public virtual void Moved(int actor, int x, int y, int mode) => events().MoveTile(actor, (short)x, (short)y, (short)mode);

    public virtual void PrepareTeleport()
    {
    }

    public virtual void Refresh()
    {
    }

    public virtual void PostPlacement(byte service)
    {
    }

    public virtual bool TransferToRegion(int actor, int region, int pixelX, int pixelY) => false;

    public virtual void ChangeRegion(int region, int tileX, int tileY)
    {
    }
}
