using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.World;

namespace DarkSun.Presentation;

/// <summary>The images the world's drawing needs: ground tiles, wall sprites and actor sprite frames.</summary>
public interface IWorldArt
{
    /// <summary>A ground tile by its TILE id, or null when the region has none.</summary>
    IndexedImage? Tile(int id);

    /// <summary>The sprite of a wall index (1..31) in the current region, or null when it has none.</summary>
    IndexedImage? Wall(int index);

    /// <summary>One frame of an actor's bitmap resource, or null when the resource or the frame does not exist.</summary>
    IndexedImage? Sprite(int bitmapId, int frame);

    /// <summary>An object definition (OJFF) by id, or null: what a static object's actor is made from.</summary>
    ObjectDefinition? Definition(int id);
}

/// <summary>
/// The images read from the game's archives and decoded once: tiles from the region archive, walls from GPLDATA.GFF,
/// actor sprites from the first archive that has the BMP chunk.
/// </summary>
// orig: the tile blit of sub_31D62 (exe 0x27162), the wall table loader sub_2F243 exe 0x24643 (id region * 100 + n) and the actor
// bitmap pixels the preparation sub_30AFF exe 0x25EFF (ActorBitmaps.Prepare) names, through the bitmap cache DS:3E60
// DIVERGENCE: the original keeps decoded bitmaps in a 64-slot cache (an actor's +15 slot, loaded on first draw, released by the
// update); this is a plain dictionary that never evicts, keyed by resource id
public sealed class GameArt(GffArchive region, GffArchive shared, int regionId, params GffArchive[] bitmapArchives) : IWorldArt
{
    private readonly Dictionary<int, IndexedImage?> _tiles = [];
    private readonly Dictionary<int, IndexedImage?> _walls = [];
    private readonly Dictionary<int, Bitmap?> _bitmaps = [];
    private readonly Dictionary<(int, int), IndexedImage?> _sprites = [];
    private readonly Dictionary<int, ObjectDefinition?> _definitions = [];

    public IndexedImage? Tile(int id)
    {
        if (!_tiles.TryGetValue(id, out var image))
        {
            _tiles[id] = image = FirstFrame(region.ReadChunk(Bitmap.TileType, id));
        }
        return image;
    }

    public IndexedImage? Wall(int index)
    {
        if (!_walls.TryGetValue(index, out var image))
        {
            // orig: the loader reads wall resource region * 100 + n for table entry n (0..30); the grid names entry index - 1
            _walls[index] = image = Walls.WallId(regionId, index) is { } id ? FirstFrame(shared.ReadChunk(Walls.WallType, id)) : null;
        }
        return image;
    }

    public IndexedImage? Sprite(int bitmapId, int frame)
    {
        if (_sprites.TryGetValue((bitmapId, frame), out var image))
        {
            return image;
        }
        if (!_bitmaps.TryGetValue(bitmapId, out var bitmap))
        {
            var bytes = bitmapArchives.Select(a => a.ReadChunk(Bitmap.BitmapType, bitmapId)).FirstOrDefault(b => b is not null);
            _bitmaps[bitmapId] = bitmap = bytes is null ? null : Bitmap.Read(bytes);
        }
        return _sprites[(bitmapId, frame)] = bitmap?.Frame(frame)?.ToImage();
    }

    public ObjectDefinition? Definition(int id)
    {
        if (!_definitions.TryGetValue(id, out var definition))
        {
            var bytes = bitmapArchives.Select(a => a.ReadChunk(ObjectDefinition.DefinitionType, id)).FirstOrDefault(b => b is { Length: ObjectDefinition.Size });
            _definitions[id] = definition = bytes is null ? null : ObjectDefinition.Read(bytes);
        }
        return definition;
    }

    private static IndexedImage? FirstFrame(byte[]? bytes) => bytes is null ? null : Bitmap.Read(bytes).Frame(0)?.ToImage();
}
