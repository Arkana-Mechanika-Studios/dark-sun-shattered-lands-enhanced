using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The object under a screen point, sub_30752 exe 0x25B52, worked out by hand from the original's code: three actors with sprite boxes
/// on the screen, drawn in the order of their visible records, their bitmaps' rows and spans decided by the pixel test.
/// </summary>
public sealed class ObjectAtPointTests
{
    private const int Opaque = 500, HalfOpaque = 501;

    /// <summary>Bitmap 500: every pixel of 20 x 20 (rows 0..19, one span of width 19 from x 0); 501: 10 x 10, only x 5 to 9 (a span of width 4 from x 5).</summary>
    private sealed class Bitmaps : IBitmapSizes, IBitmapData
    {
        private static byte[] Make(int rows, int start, int width)
        {
            var data = new List<byte>(new byte[6]);
            data[4] = 1;
            data.AddRange(BitConverter.GetBytes(10u));
            data.AddRange(new byte[4]);
            for (var row = 0; row < rows; row++)
            {
                data.Add((byte)row);
                data.AddRange(BitConverter.GetBytes((ushort)(start | 0x8000)));
                data.Add((byte)width);
                data.Add(0);
            }
            data.Add(0xFF);
            return [.. data];
        }

        public int? FrameCount(int bitmap) => bitmap is Opaque or HalfOpaque ? 1 : null;

        public (int Width, int Height)? FrameSize(int bitmap, int frame) => bitmap == Opaque ? (20, 20) : bitmap == HalfOpaque ? (10, 10) : null;

        public byte[]? Resource(int bitmap) => bitmap == Opaque ? Make(20, 0, 19) : bitmap == HalfOpaque ? Make(10, 5, 4) : null;
    }

    /// <summary>
    /// Actors 0 and 1: 20 x 20 sprites with the origins (10, 10) and (20, 15), the second drawn after (on top of) the first. Actor 2:
    /// 10 x 10 at (60, 100), drawn last, only its right half opaque. The view is at (0, 0).
    /// </summary>
    private static (GameWorld World, ObjectAtPoint Finder, ActorTable Actors) Game(int shiftX = 0, int shiftY = 0)
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]), catalog, [null, new byte[58], null, new byte[71], null]);
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        var world = new GameWorld(store, actors, new WorldRegisters(), new TriggerTable(0), new LoggedScriptWorld(_ => { })) { BitmapSizes = new Bitmaps() };
        var visible = world.Resolver.Visible;
        (int Handle, int Bitmap, int X, int Y, int Order)[] sprites = [(0, Opaque, 10, 10, 0), (1, Opaque, 20, 15, 1), (2, HalfOpaque, 60, 100, 2)];
        foreach (var (handle, bitmap, x, y, order) in sprites)
        {
            var record = actors.RecordBytes(handle);
            record[0] = 0x10;
            BinaryPrimitives.WriteUInt16LittleEndian(record[24..], (ushort)bitmap);
            BinaryPrimitives.WriteInt16LittleEndian(record[3..], (short)(x + shiftX));
            BinaryPrimitives.WriteInt16LittleEndian(record[5..], (short)(y + shiftY));
            world.Bitmaps.Prepare(handle, false, 0);
            actors.SetVisibleIndex(handle, (short)order);
            visible.Set(order, new VisibleRecord((ushort)(x + shiftX + 10), (ushort)(y + shiftY + 20 + order), 0, VisibleObjects.InUse, (short)handle));
        }
        visible.Count = 3;
        return (world, new ObjectAtPoint(world, new Bitmaps()), actors);
    }

    [Theory]
    [InlineData(12, 12, 0)]          // only the first box
    [InlineData(30, 30, 1)]          // only the second box
    [InlineData(25, 25, 1)]          // in both: the later record is on top
    [InlineData(10, 10, 0)]          // the box edge counts
    [InlineData(30, 10, -1)]         // on the first box's right edge (10 + 20), where the bitmap's row (0 to 19) has no pixel
    [InlineData(41, 20, -1)]         // right of the second box (20 + 20 = 40)
    [InlineData(100, 100, -1)]       // nothing there
    [InlineData(65, 105, 2)]         // in the opaque half
    [InlineData(61, 105, -1)]        // in the transparent half of the box: the pixel test rejects it
    public void ThePointGivesTheTopmostSpriteWithAnOpaquePixel(int x, int y, int expected)
    {
        var (_, finder, _) = Game();
        Assert.Equal(expected, finder.Find(0, 0, x, y));
    }

    [Fact]
    public void TheViewOriginIsSubtractedFromTheSpriteOrigin()
    {
        var (_, finder, _) = Game(100, 200);
        Assert.Equal(1, finder.Find(100, 200, 30, 30));
        Assert.Equal(-1, finder.Find(0, 0, 30, 30));
    }

    [Fact]
    public void TheViewWrapperAsksAboutTheViewsOriginWithThePointAsOneDword()
    {
        var (world, finder, _) = Game(100, 200);
        world.Engine.View.X = 100;
        world.Engine.View.Y = 200;
        Assert.Equal(1, finder.FindInView(30 | 30 << 16));          // x in the low word, y in the high
        Assert.Equal(-1, finder.FindInView(30 << 16 | 100));         // swapped: nothing there
        world.Engine.View.X = 0;
        Assert.Equal(-1, finder.FindInView(30 | 30 << 16));
    }

    [Fact]
    public void AnActorNeedsTheDrawnFlagAndABitmap()
    {
        var (_, finder, actors) = Game();
        actors.SetFlags(1, 0);
        Assert.Equal(0, finder.Find(0, 0, 25, 25));
        actors.SetFlags(1, 0x10);
        actors.SetBitmapSlot(1, -1);
        Assert.Equal(0, finder.Find(0, 0, 25, 25));
    }

    [Fact]
    public void ARecordWithoutAnOwnerIsSkipped()
    {
        var (world, finder, _) = Game();
        var visible = world.Resolver.Visible;
        visible.Set(1, visible.Get(1) with { Owner = -1 });
        Assert.Equal(0, finder.Find(0, 0, 25, 25));
    }

    [Fact]
    public void AHeightLowersTheTopOfTheBox()
    {
        var (_, finder, actors) = Game();
        actors.RecordBytes(1)[13] = 10;                // the box of actor 1 moves 10 up: 5 to 25
        Assert.Equal(1, finder.Find(0, 0, 30, 6));
        Assert.Equal(-1, finder.Find(0, 0, 30, 36));
    }

    [Fact]
    public void WithoutAnimationResourcesOrInModeThreeTheBoxIsEnough()
    {
        var (world, finder, _) = Game();
        Assert.Equal(-1, finder.Find(0, 0, 61, 105));
        world.Engine.Input.UpdateMode = 3;
        Assert.Equal(2, finder.Find(0, 0, 61, 105));
        world.Engine.Input.UpdateMode = 1;
        world.Engine.Animations.ResourcesEnabled = false;
        Assert.Equal(2, finder.Find(0, 0, 61, 105));
    }

    [Fact]
    public void AMirroredRecordIsTestedAtTheMirroredPoint()
    {
        var (world, finder, _) = Game();
        var visible = world.Resolver.Visible;
        visible.Set(2, visible.Get(2) with { Flags = (byte)(VisibleObjects.InUse | 0x80) });
        // the box starts at 60 and is 10 wide: the middle is 65, and a point p is tested as 2 * 65 - p - 1 = 129 - p
        Assert.Equal(2, finder.Find(0, 0, 62, 105));       // 67: opaque
        Assert.Equal(-1, finder.Find(0, 0, 67, 105));      // 62: transparent
    }

    [Fact]
    public void ABitmapTheHostCannotSupplyEndsTheWalkWithNone()
    {
        var (world, _, _) = Game();
        var none = new ObjectAtPoint(world, new NoData());
        Assert.Equal(-1, none.Find(0, 0, 25, 25));
    }

    [Fact]
    public void WithoutAnimationCommandsNothingIsFound()
    {
        var (world, finder, _) = Game();
        world.Engine.Animations.CommandsEnabled = false;
        Assert.Equal(-1, finder.Find(0, 0, 12, 12));
    }

    [Fact]
    public void TheScanRangeIsLeftForTheDrawPass()
    {
        var (world, finder, _) = Game();
        finder.Find(0, 0, 12, 12);
        Assert.Equal(3, world.Resolver.Visible.ScanCursor);
    }

    private sealed class NoData : IBitmapData
    {
        public byte[]? Resource(int bitmap) => null;
    }
}
