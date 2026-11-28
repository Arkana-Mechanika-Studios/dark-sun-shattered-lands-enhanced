using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.World;
using DarkSun.Core.World;

namespace DarkSun.Presentation;

/// <summary>
/// Draws the live world as the original does: the ground tiles of the window, then the wall cells row by row with the visible
/// object records (kept sorted by y) drawn between the rows, each record's actor as a sprite at its position.
/// </summary>
// orig: the draw part of sub_294E4 exe 0x1E8E4: sub_2F51A exe 0x2491A (tiles by sub_31D62 exe 0x27162, then the scene by
// sub_2DBD2 exe 0x22FD2 with flags 3, the blit sub_30A0C exe 0x25E0C over gfx_draw_bitmap_checked exe 0x22620); the range of
// records in view is sub_2E373 exe 0x23773 (VisibleObjects.InView); tests: WorldRendererTests
// Not drawn: the interface frame around the view (sub_299CD exe 0x1EDCD, sub_29908 exe 0x1ED08, sub_2994A: they copy the panel
// bitmaps D_1170/D_1172 to the screen's edges), the cursor (sub_28550/sub_285BB/sub_28701), and the dirty-rectangle bookkeeping of
// sub_3060C (exe 0x2520C) and sub_2F51A, which only chooses which part of the view to redraw; here the whole view is drawn.
public sealed class WorldRenderer
{
    /// <summary>The width of the view, the screen's.</summary>
    public const int ViewWidth = 320;

    /// <summary>The height of the view, the screen's.</summary>
    public const int ViewHeight = 200;

    private const int CellSize = RegionScene.CellSize;
    private const int ExtraCells = 4;
    private const byte RecordHidden = 0x10;
    private const byte RecordMirrored = 0x80;
    private const byte RecordPositioned = 0x20;
    private const byte ActorHidden = 0x80;
    private const byte ActorAlternateBitmap = 0x04;
    private const int ActorFlagsOffset = 0;
    private const int ActorXOffset = 3;          // the sprite origin's x, a word
    private const int ActorYOffset = 5;          // the sprite origin's y, a word
    private const int ActorAnchorXOffset = 7;
    private const int ActorAnchorYOffset = 8;
    private const int ActorBitmapIdOffset = 24;
    private const int ActorFrameOffset = 17;

    private readonly IWorldArt _art;
    private readonly byte[]? _tiles;

    /// <param name="art">the tiles, walls and sprites</param>
    /// <param name="tiles">the region's RMAP layer (one TILE id per cell), or null for no ground</param>
    /// <param name="palette">the region's palette</param>
    public WorldRenderer(IWorldArt art, byte[]? tiles, Palette palette)
    {
        _art = art ?? throw new ArgumentNullException(nameof(art));
        _tiles = tiles;
        Palette = palette ?? throw new ArgumentNullException(nameof(palette));
    }

    /// <summary>The renderer for a region from the game's archives: ground and walls from the first two, sprites from the rest in order.</summary>
    /// <param name="region">a RGNxx.GFF archive (RMAP, TILE)</param>
    /// <param name="shared">GPLDATA.GFF (palette, walls)</param>
    /// <param name="bitmaps">the archives that hold actor sprites (SEGOBJEX.GFF, RESOURCE.GFF), searched in order</param>
    public WorldRenderer(GffArchive region, GffArchive shared, params GffArchive[] bitmaps)
        : this(Open(region, shared, null, bitmaps, out var tiles, out var palette), tiles, palette)
    {
    }

    /// <summary>The renderer for a region whose palette may be missing from GPLDATA.GFF: the palette of <paramref name="kept"/> stays then (the palette registers are not rewritten).</summary>
    // orig: sub_31ADB (matched) reads PAL/region and keeps the palette on a miss; RGNFF (region 255, the sweep's controlled probe only) has no "PAL " chunk in GPLDATA.GFF and its native run
    // enters the region all the same, with the palette the previous region loaded
    public WorldRenderer(GffArchive region, GffArchive shared, Palette? kept, params GffArchive[] bitmaps)
        : this(Open(region, shared, kept, bitmaps, out var tiles, out var palette), tiles, palette)
    {
    }

    public Palette Palette { get; }

    /// <summary>
    /// Presentation only: pixels added to the place an actor is drawn at (the display's interpolation between two world frames); none draws every actor where the world has it. The game's
    /// state is not changed, and the hit test (<see cref="ObjectAt(GameWorld, int, int, int, int)"/>) does not use it unless the caller leaves it set.
    /// </summary>
    public Func<int, (int X, int Y)>? ActorOffset { get; set; }

    private static IWorldArt Open(GffArchive region, GffArchive shared, Palette? kept, GffArchive[] bitmaps, out byte[] tiles, out Palette palette)
    {
        ArgumentNullException.ThrowIfNull(region);
        ArgumentNullException.ThrowIfNull(shared);
        var map = RegionMap.Read(region);
        tiles = map.Tiles;
        palette = shared.ReadChunk(Palette.PaletteType, map.Id) is { } chunk
            ? Palette.Read(chunk)
            : kept ?? throw new InvalidDataException($"GPLDATA.GFF has no palette for region {map.Id}.");
        return new GameArt(region, shared, map.Id, bitmaps);
    }

    /// <summary>Draws the world's view with its top-left corner at (viewX, viewY) in map pixels into the target (320 x 200).</summary>
    public void Draw(IndexedCanvas target, GameWorld world, int viewX, int viewY)
    {
        ArgumentNullException.ThrowIfNull(world);
        Draw(target, world.Resolver.Visible, world.Actors, world.Map, viewX, viewY);
    }

    /// <summary>Draws a view of a map, its visible object records and their actors.</summary>
    public void Draw(IndexedCanvas target, VisibleObjects visible, ActorTable actors, RegionGrid? map, int viewX, int viewY) =>
        Compose(target, null, visible, actors, map, viewX, viewY);

    /// <summary>
    /// The actor drawn at a screen point of the view, or null. This is the topmost sprite with a covered pixel there; walls do not
    /// hide a sprite for it.
    /// </summary>
    // C: the SDL host picks with ObjectAtPoint (sub_30752, GameSession.FindObject); this answers with what the player sees, for the hosts and tests that ask the renderer
    public int? ObjectAt(GameWorld world, int viewX, int viewY, int screenX, int screenY)
    {
        ArgumentNullException.ThrowIfNull(world);
        return ObjectAt(world.Resolver.Visible, world.Actors, world.Map, viewX, viewY, screenX, screenY);
    }

    /// <summary>The actor drawn at a screen point of a view of a map.</summary>
    public int? ObjectAt(VisibleObjects visible, ActorTable actors, RegionGrid? map, int viewX, int viewY, int screenX, int screenY)
    {
        if ((uint)screenX >= ViewWidth || (uint)screenY >= ViewHeight)
        {
            return null;
        }
        var scratch = new IndexedCanvas(ViewWidth, ViewHeight);
        var owners = new int[scratch.Pixels.Length];
        Array.Fill(owners, -1);
        Compose(scratch, owners, visible, actors, map, viewX, viewY);
        var owner = owners[screenY * scratch.Width + screenX];
        return owner < 0 ? null : owner;
    }

    private void Compose(IndexedCanvas target, int[]? owners, VisibleObjects visible, ActorTable actors, RegionGrid? map, int viewX, int viewY)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(visible);
        ArgumentNullException.ThrowIfNull(actors);
        DrawTiles(target, viewX, viewY);
        DrawScene(new Surface(target, owners), visible, actors, map, viewX, viewY);
    }

    // orig: sub_31D62: every cell of the window gets its tile, the first and last cells clipped to the window
    // orig: sub_31C0E exe 0x2700E (mapped by the gap audit: this reproduces it)
    // BUG (changed): a tile's transparent pixel (tiles 88, 102, 116 and 121 of region 41 and one tile each of regions 26, 34 and 42 have one) shows what the original's page held there
    // before, since the tiles are drawn over the last frame; the page here is cleared first, so it shows colour 0
    private void DrawTiles(IndexedCanvas target, int viewX, int viewY)
    {
        if (_tiles is null)
        {
            return;
        }
        for (var cy = viewY >> 4; cy * CellSize < viewY + target.Height; cy++)
        {
            for (var cx = viewX >> 4; cx * CellSize < viewX + target.Width; cx++)
            {
                if ((uint)cx < RegionGrid.Width && (uint)cy < RegionGrid.Height && _art.Tile(_tiles[cy * RegionGrid.Width + cx]) is { } tile)
                {
                    target.Draw(tile, cx * CellSize - viewX, cy * CellSize - viewY, mirrored: false);
                }
            }
        }
    }

    /// <summary>
    /// The scene over the ground. The cells are visited row by row from the window's first to its last, four more to the right and
    /// below (tall walls and wide sprites reach into the window from there); a record whose cell row is not below the row being
    /// drawn is drawn first, so sprites stand behind the walls of the rows below them and in front of the walls of their own and the
    /// rows above.
    /// </summary>
    // orig: sub_2DBD2 exe 0x22FD2 (named mechanical assembly), ported label for label: the labels in the comments are the listing's
    // C: all cell and row compares are unsigned words; the record's x compares are signed, as in the listing
    // DIVERGENCE: the listing reads the record at the range's first index before testing the range, which for an empty range reads
    // one past it (a record that sorts below the window, or past the list's end when the window is at the very end); here an empty
    // range has no record
    // DIVERGENCE: a record whose owner is negative is a static object the original turns into an actor when it first comes into view
    // (sub_2F087, which fills the actor by sub_2EFA3); the draw must not change the world, so the actor is made the same way from the
    // object definition but only for this draw (see DrawRecord)
    private void DrawScene(Surface surface, VisibleObjects visible, ActorTable actors, RegionGrid? map, int viewX, int viewY)
    {
        var right = surface.Canvas.Width - 1;
        var bottom = surface.Canvas.Height - 1;
        var startCol = (ushort)viewX >> 4;
        var endCol = Math.Min((right >> 4) + startCol + ExtraCells, RegionGrid.Width - 1);
        var row = (ushort)viewY >> 4;
        var endRow = Math.Min((bottom >> 4) + row + ExtraCells, RegionGrid.Height - 1);
        var col = startCol;
        var (rangeStart, rangeEnd, left, limit) = visible.InView(viewX, viewY, right + viewX, bottom + viewY);
        var nextRow = 0;
        var lastCol = 0;
        var i = rangeStart;

    L009B:
        if (i >= rangeEnd)
        {
            goto L00F0;
        }
        var record = visible.Get(i);
        if ((short)record.X < left || (short)record.X >= limit)
        {
            goto L00B6;
        }
        var recordRow = record.Y >> 4;
        if (recordRow <= row)
        {
            goto L01F0;
        }
        nextRow = recordRow;
        if (endCol > col)
        {
            lastCol = endCol;
            goto L0113;
        }
        goto L01F0;

    L00B6:
        i++;
        if (i < rangeEnd)
        {
            goto L009B;
        }

    L00F0:
        if (col > endCol)
        {
            if (row >= endRow)
            {
                return;
            }
            row++;
            col = startCol;
        }
        else if (row > endRow)
        {
            return;
        }

    L0113:
        DrawWallCell(surface, map, col, row, viewX, viewY);

        // L019E
        col++;
        if (col > endCol)
        {
            goto L01BE;
        }
        if (row < nextRow)
        {
            goto L01B3;
        }
        goto L01D7;

    L01B3:
        if (col > lastCol)
        {
            goto L01D7;
        }
        goto L0113;

    L01BE:
        row++;
        col = startCol;
        if (row > endRow)
        {
            goto L01D7;
        }
        if (row < nextRow)
        {
            goto L01B3;
        }
        goto L0113;

    L01D7:
        if (rangeEnd > i)
        {
            goto L01F0;
        }
        if (endRow < row)
        {
            return;
        }
        nextRow = endRow;
        goto L00F0;

    L01F0:
        DrawRecord(surface, visible.Get(i), actors, viewX, viewY);
        // L0341
        i++;
        if (i < rangeEnd)
        {
            goto L009B;
        }
        nextRow = endRow + 1;
        goto L00F0;
    }

    // orig: sub_2DBD2's wall step (label 0113): the cell's wall index is the low five bits of its GMAP byte; the sprite stands on the
    // cell's bottom edge, centered on the cell (x = 16 col + 8 - width / 2, y = 16 row + 16 - height), frame 0
    // DIVERGENCE: the listing reads the cell byte at 128 row + col with no bound. A record that sorts below the window (its cell row past endRow)
    // makes the walk draw the cells of row 98, one past the grid (the native rgn02 sweep reaches it with the view at the bottom edge, viewY 1344);
    // the original then reads whatever the allocator left after the GMAP block, which no packet or static listing fixes. Here those cells have no wall.
    private void DrawWallCell(Surface surface, RegionGrid? map, int col, int row, int viewX, int viewY)
    {
        if ((uint)row >= RegionGrid.Height)
        {
            return;
        }
        if (map is null || map.Wall(col, row) is 0 || _art.Wall(map.Wall(col, row)) is not { } image)
        {
            return;
        }
        // C: the table keeps half the width and the height as bytes (gfx_bitmap_width and _height narrowed to al)
        var x = col * CellSize + 8 - (byte)(image.Width >> 1) - viewX;
        var y = row * CellSize + CellSize - (byte)image.Height - viewY;
        surface.Draw(image, x, y, mirrored: false, owner: -1);
    }

    // orig: sub_2DBD2 labels 01F0..0341: a hidden record (flag 0x10) or actor (0x80) is not drawn; a record that carries its own
    // position (flag 0x20) is drawn at x - anchor x, y - anchor y - height, otherwise the actor's sprite origin is used; the
    // frame is the actor's +17, mirroring is the record's flag 0x80
    // C: the anchors and the height are unsigned bytes here (the listing zeroes the high byte before subtracting them)
    private void DrawRecord(Surface surface, VisibleRecord record, ActorTable actors, int viewX, int viewY)
    {
        if ((record.Flags & RecordHidden) != 0 || record.Owner >= ActorTable.Capacity)
        {
            return;
        }
        ReadOnlySpan<byte> actor;
        if (record.Owner >= 0)
        {
            actor = actors.RecordBytes(record.Owner);
        }
        else if (_art.Definition(-record.Owner) is { } definition)
        {
            actor = StaticActor(definition, record);
        }
        else
        {
            return;
        }
        if ((actor[ActorFlagsOffset] & ActorHidden) != 0)
        {
            return;
        }
        // orig: sub_2DBD2's flags word chooses which actors it draws: bit 0 those whose flags have bit 0 or 5, bit 1 the others;
        // sub_2F51A passes 3, so every actor not hidden is drawn
        int x, y;
        if ((record.Flags & RecordPositioned) != 0)
        {
            x = record.X - actor[ActorAnchorXOffset] - viewX;
            y = record.Y - actor[ActorAnchorYOffset] - (byte)record.Z - viewY;
        }
        else
        {
            x = (short)(actor[ActorXOffset] | actor[ActorXOffset + 1] << 8) - viewX;
            y = (short)(actor[ActorYOffset] | actor[ActorYOffset + 1] << 8) - viewY;
            if (ActorOffset is not null && record.Owner >= 0)
            {
                var offset = ActorOffset(record.Owner);
                (x, y) = (x + offset.X, y + offset.Y);
            }
        }
        if (SpriteOf(actor, actor[ActorFrameOffset]) is { } sprite)
        {
            surface.Draw(sprite, x, y, (record.Flags & RecordMirrored) != 0, record.Owner >= 0 ? record.Owner : -1);
        }
    }

    /// <summary>The picture an actor is drawn with at a frame.</summary>
    /// <param name="actors">the actor table</param>
    /// <param name="actor">the actor</param>
    /// <param name="frame">the frame of its bitmap (the byte +17 of its record)</param>
    public IndexedImage? Sprite(ActorTable actors, int actor, int frame)
    {
        ArgumentNullException.ThrowIfNull(actors);
        return SpriteOf(actors.RecordBytes(actor), frame);
    }

    // orig: sub_30AFF loads the actor's bitmap id (+24), or the next one when its flag 4 is set, when its cache slot is -1
    private IndexedImage? SpriteOf(ReadOnlySpan<byte> actor, int frame)
    {
        var id = (ushort)(actor[ActorBitmapIdOffset] | actor[ActorBitmapIdOffset + 1] << 8) + ((actor[ActorFlagsOffset] & ActorAlternateBitmap) != 0 ? 1 : 0);
        return _art.Sprite(id, frame);
    }

    /// <summary>The actor the original would make for a static object's record: only the fields drawing reads.</summary>
    // orig: sub_2EFA3 exe 0x243A3 (ActorBuilder.Initialize): flags and bitmap id from the definition, sprite origin (x - x offset,
    // y - y offset - height), anchors the low bytes of the offsets, frame 0
    private static byte[] StaticActor(ObjectDefinition definition, VisibleRecord record)
    {
        var actor = new byte[ActorTable.RecordSize];
        actor[ActorFlagsOffset] = (byte)definition.Flags;
        BitConverter.TryWriteBytes(actor.AsSpan(ActorBitmapIdOffset), definition.BitmapId);
        BitConverter.TryWriteBytes(actor.AsSpan(ActorXOffset), unchecked((short)(record.X - definition.XOffset)));
        BitConverter.TryWriteBytes(actor.AsSpan(ActorYOffset), unchecked((short)(record.Y - definition.YOffset - definition.Z)));
        actor[ActorAnchorXOffset] = (byte)definition.XOffset;
        actor[ActorAnchorYOffset] = (byte)definition.YOffset;
        return actor;
    }

    /// <summary>A canvas with, optionally, the actor that drew each pixel.</summary>
    private sealed class Surface(IndexedCanvas canvas, int[]? owners)
    {
        public IndexedCanvas Canvas { get; } = canvas;

        /// <summary>Draws like <see cref="IndexedCanvas.Draw"/> and records the owner of the covered pixels (walls record none).</summary>
        public void Draw(IndexedImage image, int left, int top, bool mirrored, int owner)
        {
            Canvas.Draw(image, left, top, mirrored);
            if (owners is null || owner < 0)
            {
                return;
            }
            for (var y = Math.Max(0, top); y < Math.Min(Canvas.Height, top + image.Height); y++)
            {
                for (var x = Math.Max(0, left); x < Math.Min(Canvas.Width, left + image.Width); x++)
                {
                    var sx = x - left;
                    if (image.Covered[(y - top) * image.Width + (mirrored ? image.Width - 1 - sx : sx)])
                    {
                        owners[y * Canvas.Width + x] = owner;
                    }
                }
            }
        }
    }
}
