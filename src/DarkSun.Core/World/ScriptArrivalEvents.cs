namespace DarkSun.Core.World;

/// <summary>
/// Arrival events whose tile announcement runs the region's move-tile event (the actor takes the event registers and the first
/// trigger that matches its tile and class runs); the rest is left to another set of arrival events.
/// </summary>
// orig: sub_13BA1 exe 0x8FA1 (ScriptEvents.MoveTile) as called by actor_create exe 0x2388A; tests: ActorCreationReplayTests
// DIVERGENCE: the awareness list of sub_7E49E and the item resting position are those of <paramref name="rest"/>
public sealed class ScriptArrivalEvents(ScriptEvents events, IArrivalEvents rest) : IArrivalEvents
{
    public void TileEntered(int handle, int tileX, int tileY, int partyClass) =>
        events.MoveTile(handle, (short)tileX, (short)tileY, (short)partyClass);

    public void Introduced(int handle) => rest.Introduced(handle);

    public (int X, int Y) ItemPosition(int x, int y) => rest.ItemPosition(x, y);
}
