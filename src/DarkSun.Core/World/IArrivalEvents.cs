namespace DarkSun.Core.World;

/// <summary>What the region session does when a creature appears on the map, which the simulation does not model yet.</summary>
public interface IArrivalEvents
{
    /// <summary>Tells the region that a creature stands on a tile (the region's enter-tile callbacks).</summary>
    // orig: sub_13BA1 exe 0x8FA1 (handle, tile x, tile y, placement class: 0 the selected party member, 1 another, 2 not the party)
    void TileEntered(int handle, int tileX, int tileY, int partyClass);

    /// <summary>Lets the creature and the ones near it notice each other.</summary>
    // orig: sub_7E49E exe 0x75D4E (handle, 0): the awareness list at DS:000A
    void Introduced(int handle);

    /// <summary>Moves an item's position to where items rest (the item case of creation).</summary>
    // orig: sub_4281:005C (far), given the x and y of the new item
    (int X, int Y) ItemPosition(int x, int y);
}

/// <summary>Arrival events nobody listens to.</summary>
// DIVERGENCE: the region callbacks and the awareness list are not ported, so a created creature is not announced
public sealed class NoArrivalEvents : IArrivalEvents
{
    public static NoArrivalEvents Instance { get; } = new();

    public void TileEntered(int handle, int tileX, int tileY, int partyClass)
    {
    }

    public void Introduced(int handle)
    {
    }

    public (int X, int Y) ItemPosition(int x, int y) => (x, y);
}
