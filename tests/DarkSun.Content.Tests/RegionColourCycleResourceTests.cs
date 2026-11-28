using DarkSun.Content.Gff;
using DarkSun.Core.World.Regions;

namespace DarkSun.Content.Tests;

/// <summary>The RDAT resources of the player's RESOURCE.GFF (only read) fit the 49-byte block the region's colour cycles are read into (exe 0x62A71).</summary>
public sealed class RegionColourCycleResourceTests
{
    private static readonly GffTag Rdat = GffTag.Parse("RDAT");

    [Fact]
    public void EveryRegionResourceFitsTheBlock()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var archive = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "RESOURCE.GFF")));
        var cycles = new RegionColourCycles();
        var seen = 0;
        foreach (var chunk in archive.Chunks(Rdat))
        {
            Assert.True(chunk.Length <= RegionColourCycles.BlockSize, $"RDAT {chunk.Id} is {chunk.Length} bytes");
            cycles.Read(archive.ReadChunk(Rdat, chunk.Id));
            seen++;
        }
        Assert.True(seen > 0);
    }
}
