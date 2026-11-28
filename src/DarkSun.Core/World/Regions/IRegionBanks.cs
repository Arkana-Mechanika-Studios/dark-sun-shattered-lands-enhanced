namespace DarkSun.Core.World.Regions;

/// <summary>
/// The region banks of the working save: bank N holds region N's first 16 save blocks
/// (actor cache, orders, catalog, paths, the three record pools, the visible records, the visibility bits and the seven list words), written when the
/// party leaves the region and read when it comes back. Implemented over the save by DarkSun.Persistence (part "rbanks").
/// </summary>
public interface IRegionBanks
{
    /// <summary>Writes the world's region state into a bank; false when the archive refuses it.</summary>
    // orig: save_serialize_bank sub_721D4 exe 0x68C64 (bank, caption null)
    bool Serialize(GameWorld world, int bank);

    /// <summary>Reads a bank back into the world; false when the save has no such bank (the region is then built fresh).</summary>
    // orig: save_restore_bank sub_7234E exe 0x68DDE (bank)
    bool Restore(GameWorld world, int bank);
}

/// <summary>No saved banks: nothing is written, every region is built fresh.</summary>
// DIVERGENCE: the world starts with this; a host with a save replaces it
public sealed class NullRegionBanks : IRegionBanks
{
    public static NullRegionBanks Instance { get; } = new();

    public bool Serialize(GameWorld world, int bank) => true;

    public bool Restore(GameWorld world, int bank) => false;
}
