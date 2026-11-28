using System.Buffers.Binary;
using System.Text;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Presentation.Tests;

/// <summary>
/// The combat number (sub_8A13E) and the message icon (sub_8A603), worked out by hand from their assembly over a bitmap of five frames of distinct sizes and colours; the
/// original has no captured case for them.
/// </summary>
public sealed class CombatBubblesTests
{
    private const int DataSegment = 297312;
    private const int Actor = 7;

    // the frames: width, height and colour
    private static readonly (int Width, int Height, byte Colour)[] Frames = [(10, 8, 20), (14, 12, 21), (12, 10, 22), (12, 10, 23), (20, 16, 24)];

    private static byte[] Chunk()
    {
        var frames = Frames.Select(frame =>
        {
            var bytes = new List<byte> { (byte)frame.Width, 0, (byte)frame.Height, 0 };
            for (var row = 0; row < frame.Height; row++)
            {
                bytes.AddRange([(byte)row, 0x00, 0x80, (byte)frame.Width, 2, (byte)(((frame.Width - 1) << 1) | 1), frame.Colour]);
            }
            bytes.Add(0xFF);
            return bytes.ToArray();
        }).ToArray();
        var header = 6 + 4 * frames.Length;
        var chunk = new byte[header + frames.Sum(frame => frame.Length)];
        BinaryPrimitives.WriteUInt16LittleEndian(chunk.AsSpan(4), (ushort)frames.Length);
        var at = header;
        for (var i = 0; i < frames.Length; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(chunk.AsSpan(6 + 4 * i), (uint)at);
            frames[i].CopyTo(chunk, at);
            at += frames[i].Length;
        }
        return chunk;
    }

    private sealed class Host(List<string> log) : IRequestHost
    {
        public bool CursorOverrideActive() => false;

        public int CursorOverrideResource() => 0;

        public void ReleaseOverlayBuffer()
        {
        }

        public void SetCursor(int resource, bool service)
        {
        }

        public short LoadAnimation(int resource) => 0;

        public ushort AnimationSelector(int slot, int entry) => 0;

        public int ResolveItemTemplate(int actor) => 0;

        public int CreateView(int template, int x, int y) => -1;

        public void RedrawView()
        {
        }

        public void AnimateView(int actor)
        {
        }

        public void ReleaseView() => log.Add("release");

        public int CreateReplacement(int template, int x, int y, int z, int visibleClass, int flags) => -1;
    }

    private sealed class Rig
    {
        public Rig(bool withBitmap = true)
        {
            var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
            var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]), new byte[(ObjectStore.ReferenceHandle + 4) * 3],
                [null, new byte[4 * 58], null, new byte[4 * 71], null]);
            World = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(8), new LoggedScriptWorld(_ => { }));
            var exe = new byte[DataSegment + 0x3000];
            Encoding.Latin1.GetBytes("%d").CopyTo(exe, DataSegment + 0x2ECC);
            World.InterfaceData = PartsData.FromExecutable(exe);
            World.Engine.Host = new Host(Log);
            var surfaces = new GraphicsSurfaces(0x100, 0x2000);
            foreach (ushort page in new ushort[] { 0, 1 })
            {
                surfaces.SetLeft(page, 0);
                surfaces.SetTop(page, 0);
                surfaces.SetRight(page, 319);
                surfaces.SetBottom(page, 199);
            }
            Surfaces = surfaces;
            var canvases = new SurfaceCanvases(surfaces);
            canvases.Attach(0, new IndexedCanvas(320, 200));
            canvases.Attach(1, Page);
            for (var k = 0; k < Page.Pixels.Length; k++)
            {
                Page.Pixels[k] = (byte)(1 + k % 17);
                Page.Covered[k] = true;
            }
            var builder = new GffBuilder().Add(Font.FontType, Font.UiFontId, new byte[0x108]);
            if (withBitmap)
            {
                builder.Add(Content.Graphics.Bitmap.BitmapType, CombatBubbles.BitmapResource, Chunk());
            }
            Bubbles = new CombatBubbles(World, surfaces, canvases, new CombatBackground(surfaces, canvases), GuiArt.Load(builder.Build(), new GffBuilder().Build()),
                () => Log.Add($"flip {Page.Pixels[Spot]}"), ticks => Log.Add($"wait {ticks}")) { Window = Canvas };
            // the creature: its sprite at (100, 80), half sizes 16 and 20; the view at (40, 24)
            World.Actors.SetSpriteOrigin(Actor, 100, 80);
            World.Actors.SetBitmapSize(Actor, 16, 20);
            World.Engine.View.X = 40;
            World.Engine.View.Y = 24;
            Original = Page.Pixels.ToArray();
        }

        public GameWorld World { get; }

        public GraphicsSurfaces Surfaces { get; }

        public IndexedCanvas Page { get; } = new(320, 200);

        public CombatBubbles Bubbles { get; }

        public NamePlateTests.Window Canvas { get; } = new();

        public List<string> Log { get; } = [];

        public byte[] Original { get; }

        // the pixel the flips look at: the picture's first when it is drawn at the creature's place
        public int Spot { get; set; } = 62 * 320 + 63;
    }

    [Theory]
    [InlineData(5, 0, 0, 20)]                                       // below 15: the small frame
    [InlineData(15, 0, 1, 21)]                                      // 15 and above: the large one
    [InlineData(5, 0x41, 2, 22)]                                    // the hit look
    [InlineData(5, 0x01, 2, 22)]
    [InlineData(5, 0x40, 2, 22)]
    [InlineData(5, 0x200, 3, 23)]                                   // the miss look
    [InlineData(40, 0x200, 3, 23)]
    [InlineData(5, 0x86, 4, 24)]                                    // the heavy look wins over the others
    [InlineData(5, 0x02, 4, 24)]
    [InlineData(5, 0x286, 4, 24)]
    [InlineData(5, 0x241, 2, 22)]                                   // the hit look wins over the miss look
    public void TheFlagsAndTheSizeOfTheNumberChooseTheFrame(int number, int flags, int frame, int colour)
    {
        var rig = new Rig();
        var (width, height, _) = Frames[frame];
        // the picture's left: the sprite 100 + half of 16 (8) - half of the width - the view 40; the top: 80 + half of 20 (10) - half of the height - 24
        rig.Spot = (80 + 10 - height / 2 - 24) * 320 + (100 + 8 - width / 2 - 40);

        rig.Bubbles.Number((short)number, Actor, (ushort)flags);

        Assert.Equal($"flip {colour}", rig.Log[0]);
    }

    [Fact]
    public void TheNumberIsWrittenCentredInThePictureAtTheOffsetOfItsFrame()
    {
        var rig = new Rig();

        rig.Bubbles.Number(5, Actor, 0);

        // the 10 by 8 picture is at (63, 62); the text "5" is 9 wide: 63 + (10 / 2 - 9 / 2) = 64; the offset of the small frame is 6
        Assert.Equal(["64,68 5 17/18"], rig.Canvas.Log);
    }

    [Fact]
    public void TheBubbleFollowsTheShownPlaceOfTheFigureWhenTheHostSaysWhereItIs()
    {
        var rig = new Rig();
        rig.Bubbles.DrawnShift = actor => actor == Actor ? (3, -2) : (0, 0);

        rig.Bubbles.Number(5, Actor, 0);

        // the same picture and text as at the game's place, moved by the shift: 64,68 becomes 67,66
        Assert.Equal(["67,66 5 17/18"], rig.Canvas.Log);
    }

    [Fact]
    public void TheHeavyFrameShiftsTheNumberTwoRightAndTwelveDown()
    {
        var rig = new Rig();
        var (width, height, _) = Frames[4];
        var left = 100 + 8 - width / 2 - 40;
        var top = 80 + 10 - height / 2 - 24;

        rig.Bubbles.Number(123, Actor, 0x80);

        // "123" is 25 wide
        Assert.Equal([$"{left + 2 + (width / 2 - 25 / 2)},{top + 12} 123 17/18"], rig.Canvas.Log);
    }

    [Fact]
    public void ThePageIsFlippedWaitedFortyTicksAndTheScreenPutBackTwice()
    {
        var rig = new Rig();

        rig.Bubbles.Number(5, Actor, 0);

        Assert.Equal(["flip 20", "wait 40", $"flip {rig.Original[rig.Spot]}", "release"], rig.Log);
        // the screen under the picture is put back on the page before the second flip, and the page ends as it was
        Assert.Equal(rig.Original, rig.Page.Pixels.ToArray());
    }

    [Fact]
    public void ANegativeNumberShowsNothingButStillReleasesTheDisplay()
    {
        var rig = new Rig();

        rig.Bubbles.Number(-1, Actor, 0);

        Assert.Equal(["release"], rig.Log);
        Assert.Empty(rig.Canvas.Log);
    }

    [Fact]
    public void WithoutTheCombatWindowNothingHappensAtAll()
    {
        var rig = new Rig();
        rig.Bubbles.Window = null;

        rig.Bubbles.Number(5, Actor, 0);

        Assert.Empty(rig.Log);
    }

    [Fact]
    public void ABitmapThatCannotBeReadShowsNothing()
    {
        var rig = new Rig(withBitmap: false);

        rig.Bubbles.Number(5, Actor, 0);
        rig.Bubbles.Icon(1);

        Assert.Equal(["release"], rig.Log);
        Assert.Equal(rig.Original, rig.Page.Pixels.ToArray());
    }

    [Theory]
    [InlineData(400, 80)]                                           // the left is 320 or more
    [InlineData(100, 400)]                                          // the top is 200 or more
    [InlineData(-100, 80)]                                          // the far corner is left of the screen
    [InlineData(100, -100)]                                         // the far corner is above the screen
    public void APictureOutsideTheScreenShowsNothing(int x, int y)
    {
        var rig = new Rig();
        rig.World.Actors.SetSpriteOrigin(Actor, (short)x, (short)y);

        rig.Bubbles.Number(5, Actor, 0);

        Assert.Equal(["release"], rig.Log);
        Assert.Equal(rig.Original, rig.Page.Pixels.ToArray());
    }

    [Fact]
    public void APictureAtTheEdgeIsHeldToTheScreenAndItsTextIsLeftOutWhenItDoesNotFit()
    {
        var rig = new Rig();
        // the left would be -3: held to 0; the text starts at 0 + 1 = 1 and fits, but at the top the offset puts it at 0 + 6
        rig.World.Actors.SetSpriteOrigin(Actor, 30, 80);
        rig.Spot = 62 * 320;

        rig.Bubbles.Number(5, Actor, 0);

        Assert.Equal("flip 20", rig.Log[0]);
        Assert.Equal(["1,68 5 17/18"], rig.Canvas.Log);
    }

    [Fact]
    public void ATextThatWouldStartAtTheScreensLeftEdgeOrAboveItsTopIsNotWritten()
    {
        var rig = new Rig();
        // the picture 10 wide at the left 0; the text 9 wide starts at 0 + (5 - 4) = 1; a number whose text is wider starts left of 1
        rig.World.Actors.SetSpriteOrigin(Actor, 30, 80);
        rig.Spot = 62 * 320;

        rig.Bubbles.Number(12345, Actor, 0);

        // "12345" is 41 wide: 5 - 20 = -15 puts the text left of the screen
        Assert.Empty(rig.Canvas.Log);
        Assert.Equal("flip 21", rig.Log[0]);
    }

    [Theory]
    [InlineData(0, 0x4E, 0x36)]
    [InlineData(1, 0x81, 0x36)]
    [InlineData(2, 0x4E, 0x72)]
    [InlineData(3, 0x81, 0x72)]
    public void TheIconIsDrawnAtTheSlotsPlaceOfTheStripWhenTheInventoryIsNotUp(int slot, int centreX, int centreY)
    {
        var rig = new Rig();
        // the frame 4 is 20 by 16: the left is the centre less 10 and 10, the top the centre less 8
        var left = centreX - 10 - 10;
        var top = centreY - 8;
        rig.Spot = top * 320 + left;

        rig.Bubbles.Icon((short)slot);

        Assert.Equal(["flip 24", "wait 40", "flip " + rig.Original[top * 320 + left]], rig.Log);
        Assert.Equal(rig.Original, rig.Page.Pixels.ToArray());
    }

    [Fact]
    public void TheIconOfTheInventoryWindowStandsInAColumnAtTheRowOfItsSlot()
    {
        var rig = new Rig();
        rig.World.Screens.OpenInventory(0);
        // the left is 0x25 (37) less 10 and 10 (17); the top 0x30 * slot + 0x1E less the HALF WIDTH (10) for the slot 2: 0x60 + 0x1E - 10 = 116
        rig.Spot = 116 * 320 + 17;

        rig.Bubbles.Icon(2);

        Assert.Equal("flip 24", rig.Log[0]);
    }

    [Fact]
    public void ASlotAboveFourShowsNothing()
    {
        var rig = new Rig();

        rig.Bubbles.Icon(5);

        Assert.Empty(rig.Log);
    }
}
