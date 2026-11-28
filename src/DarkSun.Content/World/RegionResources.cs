using DarkSun.Content.Gff;
using DarkSun.Core.World;

namespace DarkSun.Content.World;

/// <summary>
/// The game's resources plus the open region file: the creatures, objects and animations of the current region live in its RGNxx.GFF, next to its
/// map, and are found while the region is the party's. The base archives are searched first.
/// </summary>
// orig: vm_resource_read / vm_resource_size search the archives the game has open; the region file is opened for the scene by sub_6BDE8 exe 0x621A8
// UNCERTAIN: the order of the search (the base archives first) is not traced; the ids of the region's own objects (9000 and up) are in no other archive
public sealed class RegionResources(IResourceSource baseSource, Func<int> region, Func<int, GffArchive?> archives) : IResourceSource
{
    private static readonly GffTag Records = GffTag.Parse("RDFF");
    private static readonly GffTag Definition = GffTag.Parse("OJFF");
    private static readonly GffTag Animation = GffTag.Parse("SCMD");

    private int _loaded = -1;
    private GffArchive? _archive;

    public byte[]? Read(ResourceKind kind, int resource)
    {
        if (baseSource.Read(kind, resource) is { } bytes)
        {
            return bytes;
        }
        var current = region();
        if (current != _loaded)
        {
            (_loaded, _archive) = (current, archives(current));
        }
        var tag = kind switch
        {
            ResourceKind.Records => Records,
            ResourceKind.Definition => Definition,
            ResourceKind.Animation => Animation,
            _ => default,
        };
        return tag == default ? null : _archive?.ReadChunk(tag, resource);
    }
}
