using System.Buffers.Binary;
using DarkSun.Content.Gff;
using DarkSun.Core.World;

namespace DarkSun.Content.World;

/// <summary>
/// A region of a RGNxx.GFF archive: the tile layer (RMAP, one TILE id per cell), the cell grid (GMAP) and the object
/// placements (ETAB, 8-byte records). The three chunks share the region's id.
/// </summary>
// orig: sub_31ADB exe 0x26EDB matched (reads RMAP and GMAP); sub_2F86C exe 0x24C6C matched (reads ETAB);
// tests: RegionTests
// UNCERTAIN: the region's palette is GPLDATA.GFF "PAL "/Id (a rendered region looks right with it; not yet traced).
public sealed record RegionMap(int Id, byte[] Tiles, RegionGrid Grid, IReadOnlyList<Placement> Placements)
{
    public static readonly GffTag TileMapType = GffTag.Parse("RMAP");
    public static readonly GffTag GridType = GffTag.Parse("GMAP");
    public static readonly GffTag PlacementType = GffTag.Parse("ETAB");
    public const int PlacementSize = 8;

    /// <summary>The TILE chunk id drawn at a cell.</summary>
    public int Tile(int x, int y) => Tiles[y * RegionGrid.Width + x];

    public static RegionMap Read(GffArchive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        var tileMap = archive.Chunks(TileMapType).SingleOrDefault();
        if (tileMap == default)
        {
            throw new InvalidDataException("The archive has no RMAP chunk.");
        }
        var id = tileMap.Id;
        var tiles = archive.Read(tileMap).ToArray();
        if (tiles.Length != RegionGrid.Cells)
        {
            throw new InvalidDataException($"RMAP/{id} has {tiles.Length} bytes, not {RegionGrid.Cells}.");
        }
        var grid = archive.ReadChunk(GridType, id) ?? throw new InvalidDataException($"The archive has no GMAP/{id}.");
        var placements = archive.ReadChunk(PlacementType, id) ?? throw new InvalidDataException($"The archive has no ETAB/{id}.");
        if (placements.Length % PlacementSize != 0)
        {
            throw new InvalidDataException($"ETAB/{id} is not a whole number of {PlacementSize}-byte records.");
        }
        return new RegionMap(id, tiles, new RegionGrid(grid), ReadPlacements(placements));
    }

    private static Placement[] ReadPlacements(ReadOnlySpan<byte> b)
    {
        var placements = new Placement[b.Length / PlacementSize];
        for (var i = 0; i < placements.Length; i++)
        {
            var r = b[(i * PlacementSize)..];
            placements[i] = new Placement(BinaryPrimitives.ReadInt16LittleEndian(r), BinaryPrimitives.ReadInt16LittleEndian(r[2..]),
                (sbyte)r[4], r[5], BinaryPrimitives.ReadInt16LittleEndian(r[6..]));
        }
        return placements;
    }
}
