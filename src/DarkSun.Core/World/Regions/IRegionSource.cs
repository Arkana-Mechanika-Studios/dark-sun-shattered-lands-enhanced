namespace DarkSun.Core.World.Regions;

/// <summary>
/// The region files of the installed game as the transition reads them: a region's cell grid and its object placements. The simulation never
/// opens a file; the host supplies the bytes or says the game has no such region.
/// </summary>
// orig: vm_resource_read('GMAP', region) by sub_31ADB exe 0x26EDB and save_unpack_visibility_bits exe 0x6A054, vm_resource_read('ETAB', region)
// by sub_2F86C exe 0x24C6C; the region file is RGNxx.GFF (sub_6BDE8 exe 0x621A8, xx the region in hexadecimal)
public interface IRegionSource
{
    /// <summary>The region's cell grid (GMAP, 128 x 98 bytes) as the file holds it, or null when the game has no such region.</summary>
    RegionGrid? Grid(int region);

    /// <summary>The region's placements (ETAB: 8-byte visible records, the owner word the negated object template), or null when there is none.</summary>
    byte[]? Placements(int region);
}

/// <summary>A game with no region files: a region cannot be built.</summary>
// DIVERGENCE: the world starts with this source; a host with the installed game replaces it
public sealed class NoRegionSource : IRegionSource
{
    public static NoRegionSource Instance { get; } = new();

    public RegionGrid? Grid(int region) => null;

    public byte[]? Placements(int region) => null;
}
