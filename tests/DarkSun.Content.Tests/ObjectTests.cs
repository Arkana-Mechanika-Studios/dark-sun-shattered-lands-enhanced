using DarkSun.Content.Gff;
using DarkSun.Content.World;
using DarkSun.Core.World;

namespace DarkSun.Content.Tests;

public sealed class ObjectTests
{
    [Fact]
    public void DefinitionsReadTheirSixteenBytes()
    {
        byte[] b = [0x10, 0, 3, 0, 4, 0, 0x34, 0x12, 0x78, 0x56, 0xFE, 0, 0x2C, 0x01, 7, 0];
        var d = ObjectDefinition.Read(b);
        Assert.Equal(new ObjectDefinition(0x10, 3, 4, 0x1234, 0x5678, -2, 0, 300, 7), d);
        Assert.Throws<InvalidDataException>(() => ObjectDefinition.Read(new byte[15]));
    }

    [Fact]
    public void WallIndicesNameRegionWalls()
    {
        Assert.Null(Walls.WallId(2, 0));
        Assert.Equal(200, Walls.WallId(2, 1));
        Assert.Equal(224, Walls.WallId(2, 25));
    }

    /// <summary>
    /// The player's objects and regions (only read): every definition names an existing sprite, every placement names
    /// an existing definition, and wall cells name existing walls (except four cells of region 30).
    /// </summary>
    [Fact]
    public void InstalledPlacementsAndWallsResolve()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var objects = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "SEGOBJEX.GFF")));
        var definitions = ObjectDefinition.ReadAll(objects);
        var sprites = objects.Chunks(Graphics.Bitmap.BitmapType).Select(c => c.Id).ToHashSet();
        Assert.All(definitions.Values, d => Assert.True(d.BitmapId == 0 || sprites.Contains(d.BitmapId)));
        var walls = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF"))).Chunks(Walls.WallType)
            .Select(c => c.Id).ToHashSet();
        var unresolved = 0;
        foreach (var path in Directory.EnumerateFiles(folder, "RGN*.GFF"))
        {
            var region = RegionMap.Read(GffArchive.Parse(File.ReadAllBytes(path)));
            Assert.All(region.Placements, p => Assert.True(p.ObjectId is { } id && definitions.ContainsKey(id)));
            for (var y = 0; y < RegionGrid.Height; y++)
            {
                for (var x = 0; x < RegionGrid.Width; x++)
                {
                    if (Walls.WallId(region.Id, region.Grid.Wall(x, y)) is { } wall && !walls.Contains(wall))
                    {
                        unresolved++;
                    }
                }
            }
        }
        Assert.Equal(4, unresolved);
    }
}
