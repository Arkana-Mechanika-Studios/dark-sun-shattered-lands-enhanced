using DarkSun.Content.Gff;
using DarkSun.Content.World;
using DarkSun.Core.World;

namespace DarkSun.Content.Tests;

public sealed class RegionTests
{
    [Fact]
    public void FlagGettersAnswerTheOriginalDefaultsOutsideTheGrid()
    {
        Assert.Equal(1, RegionGrid.GetFlag40(null, 0, 0));
        Assert.Equal(0, RegionGrid.GetFlag80(null, 0, 0));
        Assert.Equal(0, RegionGrid.GetFlag20(null, 0, 0));
        var grid = new RegionGrid(new byte[RegionGrid.Cells]);
        Assert.Equal(1, RegionGrid.GetFlag40(grid, 128, 0));
        Assert.Equal(1, RegionGrid.GetFlag40(grid, -1, 0));     // compared unsigned
        Assert.Equal(0, RegionGrid.GetFlag40(grid, 5, 7));
        Assert.Equal(0, RegionGrid.GetFlag80(grid, 0, 98));
    }

    [Fact]
    public void FlagsAreSetAndClearedInPlace()
    {
        var grid = new RegionGrid(new byte[RegionGrid.Cells]);
        RegionGrid.SetFlag(grid, 5, 7, RegionGrid.Flag40);
        RegionGrid.SetFlag(grid, 5, 7, RegionGrid.Flag80);
        Assert.Equal(RegionGrid.Flag40, RegionGrid.GetFlag40(grid, 5, 7));
        Assert.Equal(RegionGrid.Flag80, RegionGrid.GetFlag80(grid, 5, 7));
        RegionGrid.ClearFlag(grid, 5, 7, RegionGrid.Flag40);
        Assert.Equal(0, RegionGrid.GetFlag40(grid, 5, 7));
        Assert.Equal(RegionGrid.Flag80, grid[5, 7]);
        RegionGrid.SetFlag(grid, 200, 7, RegionGrid.Flag20);    // outside: nothing happens
        RegionGrid.SetFlag(null, 5, 7, RegionGrid.Flag20);
        Assert.Equal(0, RegionGrid.GetFlag20(grid, 5, 7));
    }

    [Fact]
    public void PlacementsDecodeMirroringAndObjectIds()
    {
        var p = new Placement(10, 20, 3, 0x80, -39);
        Assert.True(p.Mirrored);
        Assert.Equal(39, p.ObjectId);
        Assert.Null(new Placement(0, 0, 0, 0, 5).ObjectId);
    }

    /// <summary>
    /// Every installed region (RGNxx.GFF, only read): the three layers share the region id, every tile cell names a
    /// TILE of the same archive.
    /// </summary>
    [Fact]
    public void EveryInstalledRegionReads()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var regions = 0;
        foreach (var path in Directory.EnumerateFiles(folder, "RGN*.GFF"))
        {
            var archive = GffArchive.Parse(File.ReadAllBytes(path));
            var region = RegionMap.Read(archive);
            var tiles = archive.Chunks(Graphics.Bitmap.TileType).Select(c => c.Id).ToHashSet();
            for (var y = 0; y < RegionGrid.Height; y++)
            {
                for (var x = 0; x < RegionGrid.Width; x++)
                {
                    Assert.Contains(region.Tile(x, y), tiles);
                }
            }
            regions++;
        }
        Assert.True(regions > 0, "no region archive installed");
    }
}
