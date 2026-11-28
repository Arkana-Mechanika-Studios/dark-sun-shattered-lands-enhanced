using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.World;
using DarkSun.Core.World;

namespace DarkSun.Presentation;

/// <summary>
/// A whole region drawn into one indexed canvas (128 x 98 cells of 16 x 16): the tile layer, the walls standing on
/// their cells, then the placed objects in screen order. Not yet the game's own drawing (no view, animation or scripts).
/// </summary>
// UNCERTAIN: the region palette (GPLDATA.GFF PAL/region), walls standing on the bottom of their cell and objects at
// (x, y - y offset) render the installed regions plausibly but are not traced to the game's drawing code yet.
public sealed class RegionScene
{
    public const int CellSize = 16;

    private RegionScene(RegionMap region, IndexedCanvas canvas, Palette palette)
    {
        Region = region;
        Canvas = canvas;
        Palette = palette;
    }

    public RegionMap Region { get; }
    public IndexedCanvas Canvas { get; }
    public Palette Palette { get; }

    /// <param name="regionArchive">a RGNxx.GFF archive</param>
    /// <param name="shared">GPLDATA.GFF (palettes, walls)</param>
    /// <param name="objects">SEGOBJEX.GFF (object definitions and sprites)</param>
    public static RegionScene Compose(GffArchive regionArchive, GffArchive shared, GffArchive objects)
    {
        ArgumentNullException.ThrowIfNull(regionArchive);
        ArgumentNullException.ThrowIfNull(shared);
        ArgumentNullException.ThrowIfNull(objects);
        var region = RegionMap.Read(regionArchive);
        var palette = Palette.Read(shared.ReadChunk(Palette.PaletteType, region.Id)
            ?? throw new InvalidDataException($"GPLDATA.GFF has no palette for region {region.Id}."));
        var canvas = new IndexedCanvas(RegionGrid.Width * CellSize, RegionGrid.Height * CellSize);
        DrawTiles(canvas, region, regionArchive);
        DrawWalls(canvas, region, shared);
        DrawObjects(canvas, region, objects);
        return new RegionScene(region, canvas, palette);
    }

    private static void DrawTiles(IndexedCanvas canvas, RegionMap region, GffArchive archive)
    {
        var tiles = archive.Chunks(Bitmap.TileType).ToDictionary(c => c.Id, c => Bitmap.Read(archive.Read(c)).Frames[0].ToImage());
        for (var y = 0; y < RegionGrid.Height; y++)
        {
            for (var x = 0; x < RegionGrid.Width; x++)
            {
                canvas.Draw(tiles[region.Tile(x, y)], x * CellSize, y * CellSize, mirrored: false);
            }
        }
    }

    private static void DrawWalls(IndexedCanvas canvas, RegionMap region, GffArchive shared)
    {
        var walls = new Dictionary<int, IndexedImage?>();
        for (var y = 0; y < RegionGrid.Height; y++)
        {
            for (var x = 0; x < RegionGrid.Width; x++)
            {
                if (Walls.WallId(region.Id, region.Grid.Wall(x, y)) is not { } id)
                {
                    continue;
                }
                if (!walls.TryGetValue(id, out var wall))
                {
                    var bytes = shared.ReadChunk(Walls.WallType, id);
                    walls[id] = wall = bytes is null ? null : Bitmap.Read(bytes).Frames[0].ToImage();
                }
                if (wall is not null)
                {
                    canvas.Draw(wall, x * CellSize, (y + 1) * CellSize - wall.Height, mirrored: false);
                }
            }
        }
    }

    private static void DrawObjects(IndexedCanvas canvas, RegionMap region, GffArchive objects)
    {
        var definitions = ObjectDefinition.ReadAll(objects);
        var sprites = new Dictionary<int, IndexedImage>();
        foreach (var p in region.Placements.OrderBy(p => p.Y))
        {
            if (p.ObjectId is not { } id || !definitions.TryGetValue(id, out var definition) || definition.BitmapId == 0)
            {
                continue;
            }
            if (!sprites.TryGetValue(definition.BitmapId, out var sprite))
            {
                sprites[definition.BitmapId] = sprite =
                    Bitmap.Read(objects.ReadChunk(Bitmap.BitmapType, definition.BitmapId)!).Frames[0].ToImage();
            }
            canvas.Draw(sprite, p.X, p.Y - p.YOffset, p.Mirrored);
        }
    }
}
