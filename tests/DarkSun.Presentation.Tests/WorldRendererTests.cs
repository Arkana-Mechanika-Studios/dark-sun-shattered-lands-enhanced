using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.World;
using DarkSun.Core;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Persistence;

namespace DarkSun.Presentation.Tests;

/// <summary>
/// The world drawing (sub_2DBD2): record order against wall rows, sprite origin and anchors, mirroring, clipping and the hide flags
/// on synthetic sprites, and the saved party drawn from a real save.
/// </summary>
// verified_by: no original case for the draw yet (the listing of sub_2DBD2 was ported label for label and is checked here only by
// hand-computed expectations)
public sealed class WorldRendererTests
{
    private const byte Background = 0;

    private sealed class Art : IWorldArt
    {
        public Dictionary<int, IndexedImage> Sprites { get; } = [];
        public Dictionary<int, IndexedImage> Walls { get; } = [];

        public Dictionary<int, ObjectDefinition> Definitions { get; } = [];

        public ObjectDefinition? Definition(int id) => Definitions.TryGetValue(id, out var d) ? d : null;

        public IndexedImage? Tile(int id) => null;

        public IndexedImage? Wall(int index) => Walls.GetValueOrDefault(index);

        public IndexedImage? Sprite(int bitmapId, int frame) => frame == 0 ? Sprites.GetValueOrDefault(bitmapId) : null;
    }

    private static IndexedImage Solid(int width, int height, byte color)
    {
        var image = new IndexedImage(width, height);
        for (var y = 0; y < height; y++)
        {
            image.Draw(new BitmapSpan(y, 0, Enumerable.Repeat(color, width).ToArray()));
        }
        return image;
    }

    private sealed class Scene
    {
        public Art Art { get; } = new();
        public VisibleObjects Visible { get; } = new();
        public ActorTable Actors { get; } = new(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        public byte[] Cells { get; } = new byte[RegionGrid.Cells];

        /// <summary>Adds an actor (handle h, sprite id) with a visible record, keeping the list sorted by appending in order.</summary>
        public void Add(int handle, int bitmapId, int x, int y, byte recordFlags = VisibleObjects.InUse, byte actorFlags = 0,
            int anchorX = 0, int anchorY = 0, sbyte z = 0)
        {
            var record = Actors.RecordBytes(handle);
            record[0] = actorFlags;
            Write(record, 3, (short)x);
            Write(record, 5, (short)y);
            record[7] = (byte)anchorX;
            record[8] = (byte)anchorY;
            Write(record, 24, (short)bitmapId);
            var index = Visible.Count++;
            Visible.Set(index, new VisibleRecord((ushort)x, (ushort)y, z, recordFlags, (short)handle));
            Actors.SetVisibleIndex(handle, (short)index);
        }

        public void Draw(IndexedCanvas canvas, int viewX = 0, int viewY = 0) =>
            new WorldRenderer(Art, null, Palette.Read(new byte[Palette.Size])).Draw(canvas, Visible, Actors, new RegionGrid(Cells), viewX, viewY);

        public int? ObjectAt(int x, int y, int viewX = 0, int viewY = 0) =>
            new WorldRenderer(Art, null, Palette.Read(new byte[Palette.Size])).ObjectAt(Visible, Actors, new RegionGrid(Cells), viewX, viewY, x, y);

        private static void Write(Span<byte> record, int at, short value)
        {
            record[at] = (byte)value;
            record[at + 1] = (byte)(value >> 8);
        }
    }

    private static byte At(IndexedCanvas canvas, int x, int y) => canvas.Covered[y * canvas.Width + x] ? canvas.Pixels[y * canvas.Width + x] : Background;

    [Fact]
    public void ASpriteIsDrawnWithItsTopLeftAtTheActorsOriginInTheView()
    {
        var scene = new Scene();
        scene.Art.Sprites[10] = Solid(4, 3, 7);
        scene.Add(0, 10, 100, 60);
        var canvas = new IndexedCanvas(320, 200);
        scene.Draw(canvas, viewX: 90, viewY: 50);
        Assert.Equal(7, At(canvas, 10, 10));
        Assert.Equal(7, At(canvas, 13, 12));
        Assert.Equal(Background, At(canvas, 14, 10));
        Assert.Equal(Background, At(canvas, 9, 10));
        Assert.Equal(Background, At(canvas, 10, 13));
    }

    [Fact]
    public void TheRecordsAreDrawnInTheListsOrderSoALaterOneCoversAnEarlierOne()
    {
        var scene = new Scene();
        scene.Art.Sprites[1] = Solid(8, 8, 3);
        scene.Art.Sprites[2] = Solid(8, 8, 4);
        scene.Add(0, 1, 20, 20);
        scene.Add(1, 2, 24, 24);                        // sorts after (y 24 > 20) and overlaps by 4 x 4
        var canvas = new IndexedCanvas(320, 200);
        scene.Draw(canvas);
        Assert.Equal(3, At(canvas, 22, 22));
        Assert.Equal(4, At(canvas, 26, 26));
        Assert.Equal(4, At(canvas, 24, 24));
        Assert.Equal(1, scene.ObjectAt(25, 25));        // the topmost sprite
        Assert.Equal(0, scene.ObjectAt(21, 21));
        Assert.Null(scene.ObjectAt(100, 100));
    }

    [Fact]
    public void ARecordWithFlag20IsDrawnAtItsOwnPositionLessTheActorsAnchorsAndHeight()
    {
        var scene = new Scene();
        scene.Art.Sprites[1] = Solid(2, 2, 9);
        scene.Add(0, 1, 500, 500, VisibleObjects.InUse | 0x20, anchorX: 3, anchorY: 4, z: 5);
        var canvas = new IndexedCanvas(320, 200);
        scene.Draw(canvas, viewX: 480, viewY: 480);
        // x = 500 - 3 - 480 = 17, y = 500 - 4 - 5 - 480 = 11
        Assert.Equal(9, At(canvas, 17, 11));
        Assert.Equal(9, At(canvas, 18, 12));
        Assert.Equal(Background, At(canvas, 20, 15));
    }

    [Fact]
    public void AMirroredRecordFlipsTheSpriteWithinItsWidth()
    {
        var scene = new Scene();
        var image = new IndexedImage(4, 1);
        image.Draw(new BitmapSpan(0, 0, [5]));          // only the leftmost pixel is covered
        scene.Art.Sprites[1] = image;
        scene.Add(0, 1, 10, 10, VisibleObjects.InUse | 0x80);
        scene.Add(1, 1, 10, 20);
        var canvas = new IndexedCanvas(320, 200);
        scene.Draw(canvas);
        Assert.Equal(5, At(canvas, 13, 10));
        Assert.Equal(Background, At(canvas, 10, 10));
        Assert.Equal(5, At(canvas, 10, 20));
    }

    [Fact]
    public void ASpriteIsClippedToTheView()
    {
        var scene = new Scene();
        scene.Art.Sprites[1] = Solid(6, 6, 2);
        scene.Add(0, 1, 100, 100);
        scene.Add(1, 1, 500, 400);
        var canvas = new IndexedCanvas(320, 200);
        scene.Draw(canvas, viewX: 103, viewY: 102);     // the first sprite shows its lower right 3 x 4 pixels
        Assert.Equal(2, At(canvas, 0, 0));
        Assert.Equal(2, At(canvas, 2, 3));
        Assert.Equal(Background, At(canvas, 3, 0));
        Assert.Equal(Background, At(canvas, 0, 4));
        Assert.Equal(12, canvas.Covered.Count(c => c));
        var corner = new IndexedCanvas(320, 200);
        scene.Draw(corner, viewX: 100, viewY: 100 + 195);   // nothing near: no failure, nothing drawn
        Assert.DoesNotContain(true, corner.Covered);
    }

    [Fact]
    public void AHiddenRecordOrActorIsNotDrawn()
    {
        var scene = new Scene();
        scene.Art.Sprites[1] = Solid(4, 4, 6);
        scene.Add(0, 1, 10, 10, VisibleObjects.InUse | 0x10);
        scene.Add(1, 1, 30, 30, actorFlags: 0x80);
        scene.Add(2, 99, 50, 50);                       // a bitmap the art does not have
        var canvas = new IndexedCanvas(320, 200);
        scene.Draw(canvas);
        Assert.DoesNotContain(true, canvas.Covered);
        Assert.Null(scene.ObjectAt(11, 11));
    }

    [Fact]
    public void ARecordWithANegativeOwnerIsDrawnAsTheActorItsDefinitionMakes()
    {
        var scene = new Scene();
        scene.Art.Sprites[10] = Solid(2, 2, 6);
        scene.Art.Definitions[5] = new ObjectDefinition(0, 2, 3, 0, 0, 1, 0, 10, 0);
        var index = scene.Visible.Count++;
        scene.Visible.Set(index, new VisibleRecord(40, 60, 0, VisibleObjects.InUse, -5));
        var canvas = new IndexedCanvas(320, 200);
        scene.Draw(canvas);
        // origin (40 - 2, 60 - 3 - 1)
        Assert.Equal(6, At(canvas, 38, 56));
        Assert.Equal(6, At(canvas, 39, 57));
        Assert.Equal(Background, At(canvas, 40, 57));
        Assert.Null(scene.ObjectAt(38, 56));            // it is not an actor
    }

    [Fact]
    public void AnActorWithFlag4UsesTheNextBitmap()
    {
        var scene = new Scene();
        scene.Art.Sprites[10] = Solid(2, 2, 1);
        scene.Art.Sprites[11] = Solid(2, 2, 8);
        scene.Add(0, 10, 10, 10, actorFlags: 0x04);
        var canvas = new IndexedCanvas(320, 200);
        scene.Draw(canvas);
        Assert.Equal(8, At(canvas, 10, 10));
    }

    [Fact]
    public void WallsOfTheRowsBelowAreDrawnOverASpriteAndTheRowsAboveUnderIt()
    {
        var scene = new Scene();
        scene.Art.Walls[1] = Solid(16, 16, 11);
        scene.Art.Sprites[1] = Solid(8, 8, 3);
        // a wall on the cell at column 2, row 0 and another at column 2, row 2; the sprite's record is in row 1 (y 16..31)
        scene.Cells[0 * RegionGrid.Width + 2] = 1;
        scene.Cells[2 * RegionGrid.Width + 2] = 1;
        scene.Add(0, 1, 36, 28);                        // y 28: row 1; the sprite overlaps both walls' columns (x 36..43)
        var canvas = new IndexedCanvas(320, 200);
        scene.Draw(canvas);
        // the wall of row 0 stands at x 32..47, y 0..15: it does not reach the sprite (y 28..35); the wall of row 2 is at
        // y 32..47 and covers the sprite's lower rows 32..35
        Assert.Equal(3, At(canvas, 38, 30));
        Assert.Equal(11, At(canvas, 38, 33));
        Assert.Equal(11, At(canvas, 38, 5));
    }

    [Fact]
    public void ASpriteIsDrawnOverTheWallOfAnEarlierRowAndUnderTheWallOfItsOwnRow()
    {
        // the record is in row 1 (y 20) but its sprite is drawn higher by the anchor, so it overlaps the walls of rows 0 and 1
        var scene = new Scene();
        scene.Art.Walls[1] = Solid(16, 16, 11);
        scene.Art.Sprites[1] = Solid(8, 12, 3);
        scene.Cells[0 * RegionGrid.Width + 2] = 1;       // x 32..47, y 0..15: row 0, drawn before the record
        scene.Cells[1 * RegionGrid.Width + 2] = 1;       // x 32..47, y 16..31: row 1, drawn after it (not the row's first cell)
        scene.Add(0, 1, 36, 20, VisibleObjects.InUse | 0x20, anchorY: 12);      // the sprite covers x 36..43, y 8..19
        var canvas = new IndexedCanvas(320, 200);
        scene.Draw(canvas);
        Assert.Equal(3, At(canvas, 38, 10));             // in front of the row-0 wall
        Assert.Equal(11, At(canvas, 38, 2));             // the wall above the sprite
        Assert.Equal(11, At(canvas, 38, 18));            // the row-1 wall covers the sprite's lower rows
    }

    // ---- the saved party

    [Fact]
    public void TheSavedPartyIsDrawnAtItsPositionsInAViewCenteredOnMemberZero()
    {
        if (Locate() is not { } setup)
        {
            return;
        }
        var game = setup.Game;
        GffArchive Open(string name) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, name)));
        var bank = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(setup.Save))).Banks[0];
        var region = Open($"RGN{SavedWorld.RegionNumber(bank):X2}.GFF");
        var shared = Open("GPLDATA.GFF");
        var world = SavedWorld.Read(bank, shared, region, new WorldRegisters(), new LoggedScriptWorld(_ => { }));
        var renderer = new WorldRenderer(region, shared, Open("SEGOBJEX.GFF"), Open("RESOURCE.GFF"));
        world.Engine.View.CenterOn(0, 0);
        var (viewX, viewY) = (world.Engine.View.X, world.Engine.View.Y);
        var canvas = new IndexedCanvas(320, 200);
        renderer.Draw(canvas, world, viewX, viewY);
        var background = new IndexedCanvas(320, 200);
        renderer.Draw(background, new VisibleObjects(), world.Actors, world.Map, viewX, viewY);

        var checkedMembers = 0;
        for (var member = 0; member < 4; member++)
        {
            var record = world.Actors.RecordBytes(member);
            if (record[0] == 0xFF && record[1] == 0xFF)
            {
                continue;                                // a released record
            }
            var (x, y) = world.Actors.SpriteOrigin(member);
            var sx = x - viewX;
            var sy = y - viewY;
            if (sx < 0 || sy < 0 || sx >= 320 || sy >= 200)
            {
                continue;
            }
            // some pixel of the sprite's area differs from the world drawn without any object
            var differs = false;
            for (var dy = 0; dy < 40 && !differs; dy++)
            {
                for (var dx = 0; dx < 40 && !differs; dx++)
                {
                    var (px, py) = (sx + dx, sy + dy);
                    differs = px < 320 && py < 200 && canvas.Pixels[py * 320 + px] != background.Pixels[py * 320 + px];
                }
            }
            Assert.True(differs, $"party member {member} at ({sx}, {sy}) left no sprite pixel");
            checkedMembers++;
            WritePng(setup, canvas, renderer, $"world-view.png");
        }
        Assert.True(checkedMembers > 0, "no party member lies in the view");
        var records = Enumerable.Range(0, world.Resolver.Visible.Count).Select(world.Resolver.Visible.Get).ToList();
        if (records.FirstOrDefault(r => r.Owner < 0 && r.X > 200) is { } staticRecord)
        {
            var other = new IndexedCanvas(320, 200);
            renderer.Draw(other, world, Math.Clamp(staticRecord.X - 160, 0, 2048 - 320) & ~7, Math.Clamp(staticRecord.Y - 100, 0, 1568 - 200) & ~7);
            WritePng(setup, other, renderer, "world-view-static.png");
        }
        File.WriteAllText(Path.Combine(setup.Out, "world-view.txt"), $"view ({viewX}, {viewY}); {records.Count} visible records, "
            + $"{records.Count(r => r.Owner < 0)} with a negative owner; {checkedMembers} party members in view");
    }

    private sealed record Setup(string Game, string Save, string Out);

    private static Setup? Locate()
    {
        var game = GameDirectory.Locate();
        string? root = null;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null && root is null; dir = dir.Parent)
        {
            root = File.Exists(Path.Combine(dir.FullName, "DarkSun.slnx")) ? dir.FullName : null;
        }
        if (game is null || root is null)
        {
            return null;
        }
        var save = Environment.GetEnvironmentVariable("DSUN_LOCKSTEP_SAVE") is { Length: > 0 } fromEnvironment ? fromEnvironment
            : TestInputs.Save("SAVE01.SAV") ?? Path.Combine(root, "build", "saves", "SAVE01.SAV");
        return File.Exists(save) && File.Exists(Path.Combine(game, "GPLDATA.GFF"))
            ? new Setup(game, save, Directory.CreateDirectory(Path.Combine(root, "build", "tmp", "render-tests")).FullName) : null;
    }

    private static void WritePng(Setup setup, IndexedCanvas canvas, WorldRenderer renderer, string name) =>
        PngWriter.WriteArgb(Path.Combine(setup.Out, name), canvas.Width, canvas.Height, canvas.ToArgb(renderer.Palette));
}
