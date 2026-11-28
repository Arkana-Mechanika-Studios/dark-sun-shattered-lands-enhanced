namespace DarkSun.Core.World;

/// <summary>
/// Arrival events whose introduction is the awareness pass of the created creature (<see cref="QueuedEffectVisuals.Contact"/>); the tile announcement and the item
/// resting position are those of <paramref name="rest"/>.
/// </summary>
/// <param name="world">the world whose queued-effect visuals run</param>
/// <param name="rest">what answers the other arrival events (nothing by default)</param>
// orig: sub_7E49E exe 0x75D4E (handle, 0), called by actor_create sub_2E48A exe 0x2388A after the tile announcement
public sealed class AwarenessArrivalEvents(GameWorld world, IArrivalEvents rest) : IArrivalEvents
{
    public void TileEntered(int handle, int tileX, int tileY, int partyClass) => rest.TileEntered(handle, tileX, tileY, partyClass);

    public void Introduced(int handle)
    {
        world.QueuedVisuals.Contact((short)handle, 0);
        rest.Introduced(handle);
    }

    public (int X, int Y) ItemPosition(int x, int y) => rest.ItemPosition(x, y);
}
