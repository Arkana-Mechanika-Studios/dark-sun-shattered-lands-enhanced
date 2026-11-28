using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.World;
using DarkSun.Core.World.Regions;

namespace DarkSun.Content.World;

/// <summary>The region files of the installed game (RGNxx.GFF) as the region transition reads them.</summary>
// orig: vm_resource_read('GMAP', region) and ('ETAB', region) on the region file sub_6BDE8 exe 0x621A8 opens
// orig: sub_6BDE8 exe 0x62298 (mapped by the gap audit: this reproduces it)
public sealed class RegionFiles(Func<int, GffArchive?> archives) : IRegionSource
{
    /// <summary>The source over a game folder.</summary>
    public static RegionFiles In(string folder) => new(region =>
    {
        var path = Path.Combine(folder, GameFiles.RegionFileName(region));
        return File.Exists(path) ? GffArchive.Parse(File.ReadAllBytes(path)) : null;
    });

    public RegionGrid? Grid(int region) => archives(region) is { } archive && archive.ReadChunk(RegionMap.GridType, region) is { } grid
        && grid.Length == RegionGrid.Cells ? new RegionGrid(grid.ToArray()) : null;

    public byte[]? Placements(int region) => archives(region) is { } archive ? archive.ReadChunk(RegionMap.PlacementType, region)?.ToArray() : null;
}
