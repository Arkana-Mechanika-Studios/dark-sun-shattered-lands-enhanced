using DarkSun.Core.Objects;

namespace DarkSun.Core.World;

/// <summary>Marks the map tiles a creature stands on, by its footprint, and tells where the party members are.</summary>
// orig: sub_2CA68 exe 0x21E68 (matched), the footprint reader sub_2CB3E/sub_2CB54 exe 0x21F3E (matched), the map flag setter
// sub_24342 exe 0x19742 and the party tile store sub_24613 exe 0x19A13; tests: ActorCreationReplayTests
public sealed class TileOccupancy(ObjectStore store, ActorTable actors, Func<RegionGrid?> map)
{
    private const byte OccupiedFlags = 0x60;
    private const byte ExemptFlag = 0x80;

    /// <summary>The half width of the last footprint read, in tiles.</summary>
    // orig: DS:1650
    public int FootprintWidth { get; set; }

    /// <summary>The depth of the last footprint read, in tiles (upward from the creature's tile).</summary>
    // orig: DS:1652
    public int FootprintDepth { get; set; }

    /// <summary>The tile each party member stands on; (0x81, 99) for none.</summary>
    // orig: DS:0546 + member * 4 (x, y)
    public (int X, int Y)[] PartyTiles { get; } = new (int, int)[PartyRoster.Size];

    /// <summary>Marks the footprint of a creature around a tile; creatures flagged 0x80 and things that are not creatures are left alone.</summary>
    // orig: sub_2CA68 exe 0x21E68: the width is the footprint's low three bits, the depth the rest divided by 8 (signed)
    public void Occupy(int handle, int tileX, int tileY)
    {
        if (store.Entry(handle).Kind != ObjectKind.Combatant || (actors.Flags(handle) & ExemptFlag) != 0)
        {
            return;
        }
        (FootprintWidth, FootprintDepth) = ActorFootprint.Of(store, handle);
        for (var across = -FootprintWidth; across <= FootprintWidth; across++)
        {
            for (var up = 0; up <= FootprintDepth; up++)
            {
                RegionGrid.SetFlag(map(), (ushort)(tileX + across), (ushort)(tileY - up), OccupiedFlags);
            }
        }
        if ((short)handle < PartyRoster.Size)
        {
            PartyTiles[handle] = (tileX, tileY);
        }
    }
}
