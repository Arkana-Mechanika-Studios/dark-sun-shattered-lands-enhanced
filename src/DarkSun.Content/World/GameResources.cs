using DarkSun.Content.Gff;
using DarkSun.Core.World;

namespace DarkSun.Content.World;

/// <summary>
/// The resources creating an actor reads, taken from the game's archives: the records of a creature (RDFF), its object
/// definition (OJFF) and its animation (SCMD) all live in SEGOBJEX.GFF. Archives are searched in the order given.
/// </summary>
// orig: the resource loader's size and read services behind vm_resource_size / vm_resource_read (exe 0x68000, 0x24487, 0x24D30),
// which search the archives the game opened; tests: GameResourcesTests
// orig: sub_34A33 exe 0x29E33 (mapped by the gap audit: this reproduces it)
// orig: sub_34AA4 exe 0x29EA4 (mapped by the gap audit: this reproduces it)
// orig: sub_34BAB exe 0x29FAB (mapped by the gap audit: this reproduces it)
public sealed class GameResources(params GffArchive[] archives) : IResourceSource
{
    private static readonly GffTag Records = GffTag.Parse("RDFF");
    private static readonly GffTag Definition = GffTag.Parse("OJFF");
    private static readonly GffTag Animation = GffTag.Parse("SCMD");
    private static readonly GffTag Encounters = GffTag.Parse("MONR");

    /// <summary>The bytes of a resource of a kind, or null when no archive has it.</summary>
    public byte[]? Read(ResourceKind kind, int resource)
    {
        var tag = kind switch
        {
            ResourceKind.Records => Records,
            ResourceKind.Definition => Definition,
            ResourceKind.Encounters => Encounters,
            _ => Animation,
        };
        return archives.Select(a => a.ReadChunk(tag, resource)).FirstOrDefault(bytes => bytes is not null);
    }
}
