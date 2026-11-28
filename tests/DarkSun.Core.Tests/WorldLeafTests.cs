using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// Small leaves of the world, worked out by hand from the original's code: the bitmap cache's slot search (sub_30BA6 exe 0x25FA6), the
/// party tile reset (sub_24638 exe 0x19A38) and the update rectangle of one actor (sub_3176C exe 0x26B6C).
/// </summary>
public sealed class WorldLeafTests
{
    private sealed class Sizes(params (int Id, int Frames, int Bytes)[] bitmaps) : IBitmapSizes
    {
        public int? FrameCount(int bitmap) => bitmaps.Where(b => b.Id == bitmap).Select(b => (int?)b.Frames).FirstOrDefault();

        public (int Width, int Height)? FrameSize(int bitmap, int frame) => FrameCount(bitmap) is null ? null : (12, 34);

        public int? ResourceSize(int bitmap) => bitmaps.Where(b => b.Id == bitmap).Select(b => (int?)b.Bytes).FirstOrDefault();

        /// <summary>The wall resources: the ids 4200 to 4204 exist (the region 42's first five walls).</summary>
        public int? WallSize(int wall) => wall is >= 4200 and <= 4204 ? 300 : null;
    }

    private static void SetBitmapId(ActorTable actors, int actor, int id) =>
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(actors.RecordBytes(actor)[24..], (ushort)id);

    [Fact]
    public void ABitmapGetsASlotAndIsSharedAfterwards()
    {
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        var bitmaps = new ActorBitmaps(actors, () => new Sizes((100, 1, 500), (101, 3, 500)), () => 0u);
        SetBitmapId(actors, 0, 100);
        SetBitmapId(actors, 1, 100);
        SetBitmapId(actors, 2, 101);
        foreach (var actor in new[] { 0, 1, 2 })
        {
            bitmaps.Prepare(actor, false, 0);
        }
        Assert.Equal([0, 0, 1], new[] { 0, 1, 2 }.Select(a => (int)actors.BitmapSlot(a)));
        Assert.Equal((12, 34), (actors.BitmapSize(0).Width, actors.BitmapSize(0).Height));
    }

    [Fact]
    public void WithTheResourcesOffNoBitmapGetsASlot()
    {
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        var enabled = false;
        var bitmaps = new ActorBitmaps(actors, () => new Sizes((100, 1, 500)), () => 0u, () => enabled);
        SetBitmapId(actors, 0, 100);
        bitmaps.Prepare(0, false, 0);
        Assert.Equal(-1, actors.BitmapSlot(0));
        enabled = true;
        bitmaps.Prepare(0, false, 0);
        Assert.Equal(0, actors.BitmapSlot(0));
        // a bitmap that is already in a slot is shared only while the resources are on: the gate is the first test
        enabled = false;
        bitmaps.Prepare(0, false, 0);
        Assert.Equal(-1, actors.BitmapSlot(0));
    }

    [Fact]
    public void NoBitmapAMissingOneAndABigOneGetNoSlot()
    {
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        var bitmaps = new ActorBitmaps(actors, () => new Sizes((100, 1, 60000), (101, 1, 60001), (65535, 1, 10)), () => 0u);
        foreach (var (actor, id) in new[] { (0, 100), (1, 101), (2, 102), (3, 65535) })
        {
            SetBitmapId(actors, actor, id);
            bitmaps.Prepare(actor, false, 0);
        }
        // 60,000 bytes still fit, 60,001 do not; resource 102 does not exist; the word FFFF is "no bitmap" whatever the resources hold
        Assert.Equal([0, -1, -1, -1], new[] { 0, 1, 2, 3 }.Select(a => (int)actors.BitmapSlot(a)));
    }

    [Fact]
    public void TheRegionsWallsTakeTheFirstSlotsThenTheVisibleRecordsInOrderAndClearGivesThemUp()
    {
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        var bitmaps = new ActorBitmaps(actors, () => new Sizes((100, 1, 500), (101, 1, 500), (102, 1, 500)), () => 0u);
        var visible = new VisibleObjects();
        // three in-use records: a built actor with bitmap 101, one that shares 101, and a template whose definition names 100; a fourth record not in use
        SetBitmapId(actors, 7, 101);
        SetBitmapId(actors, 8, 101);
        visible.Set(0, new VisibleRecord(0, 0, 0, VisibleObjects.InUse, 7));
        visible.Set(1, new VisibleRecord(0, 0, 0, VisibleObjects.InUse, 8));
        visible.Set(2, new VisibleRecord(0, 0, 0, VisibleObjects.InUse, -55));
        visible.Count = 3;
        bitmaps.LoadRegionWalls(42);
        bitmaps.LoadVisible(visible, template => template == 55 ? 100 : null);
        // the walls 4200..4204 fill slots 0..4 (4205 is missing and ends the pass), then 101 and 100 in record order; 101 is shared
        Assert.Equal([4200, 4201, 4202, 4203, 4204, 101, 100, -1], Enumerable.Range(0, 8).Select(bitmaps.BitmapOf));
        bitmaps.Prepare(8, false, 0);
        Assert.Equal(5, actors.BitmapSlot(8));
        bitmaps.Clear();
        Assert.All(Enumerable.Range(0, 8), slot => Assert.Equal(-1, bitmaps.BitmapOf(slot)));
    }

    [Fact]
    public void ATemplateWhoseDefinitionCannotBeReadEndsTheVisiblePass()
    {
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        var bitmaps = new ActorBitmaps(actors, () => new Sizes((100, 1, 500), (101, 1, 500)), () => 0u);
        var visible = new VisibleObjects();
        SetBitmapId(actors, 7, 101);
        visible.Set(0, new VisibleRecord(0, 0, 0, VisibleObjects.InUse, -55));
        visible.Set(1, new VisibleRecord(0, 0, 0, VisibleObjects.InUse, 7));
        visible.Count = 2;
        bitmaps.LoadVisible(visible, _ => null);
        Assert.Equal(-1, bitmaps.BitmapOf(0));            // sub_31735 failed on the first record: the loop ends, 101 is not loaded
        bitmaps.LoadVisible(visible, _ => 0xFFFF);        // the word FFFF is the same failure
        Assert.Equal(-1, bitmaps.BitmapOf(0));
    }

    [Fact]
    public void ThreeHundredSlotsAreAllThereIs()
    {
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        var all = Enumerable.Range(1, 301).Select(i => (i, 1, 10)).ToArray();
        var bitmaps = new ActorBitmaps(actors, () => new Sizes(all), () => 0u);
        for (var actor = 0; actor < 301; actor++)
        {
            SetBitmapId(actors, actor, actor + 1);
            bitmaps.Prepare(actor, false, 0);
        }
        Assert.Equal(299, actors.BitmapSlot(299));
        Assert.Equal(-1, actors.BitmapSlot(300));
    }

    [Fact]
    public void APartyMemberSlotGoesBackToNoTile()
    {
        var world = new GameWorld(new ObjectStore(new ObjectLayout(Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray(),
            new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]), new byte[(ObjectStore.ReferenceHandle + 4) * 3], [null, null, null, null, null]),
            new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0), new LoggedScriptWorld(_ => { }));
        var tiles = world.Placer.PartyTiles;
        for (var slot = 0; slot < 4; slot++)
        {
            tiles[slot] = ((short)slot, (short)(slot + 10));
        }
        world.Placer.ResetPartyTile(3);
        world.Placer.ResetPartyTile(4);
        world.Placer.ResetPartyTile(-1);
        world.Placer.ResetPartyTile(65535);
        Assert.Equal([(0, 10), (1, 11), (2, 12), (129, 99)], tiles.Select(t => ((int)t.X, (int)t.Y)));
    }

    private static (GameWorld World, AnimationStepping Stepping) Stepping()
    {
        var world = new GameWorld(new ObjectStore(new ObjectLayout(Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray(),
            new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]), new byte[(ObjectStore.ReferenceHandle + 4) * 3], [null, null, null, null, null]),
            new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0), new LoggedScriptWorld(_ => { }));
        var actors = world.Actors;
        actors.SetVisibleIndex(7, 3);
        var record = actors.RecordBytes(7);
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(record[3..], 40);
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(record[5..], -6);
        actors.SetBitmapSize(7, 30, 0xFE);
        return (world, new AnimationStepping(world, NullWorldUpdateHost.Instance, () => 0, _ => { }) { TickPending = true });
    }

    [Fact]
    public void AnActorsRectangleIsMarkedInASlot()
    {
        var (_, stepping) = Stepping();
        stepping.MarkRectangle(7, 5);
        // the sprite origin, the size as signed bytes (0xFE is -2) and the actor
        Assert.Equal(new UpdateRect(40, -6, 30, -2, 7), stepping.Rectangles[5]);
        Assert.Equal(default, stepping.Rectangles[4]);
    }

    [Fact]
    public void NothingIsMarkedBeforeATickWithoutCommandsOrForAnActorWithoutARecord()
    {
        var (world, stepping) = Stepping();
        stepping.TickPending = false;
        stepping.MarkRectangle(7, 5);
        stepping.TickPending = true;
        world.Engine.Animations.CommandsEnabled = false;
        stepping.MarkRectangle(7, 5);
        world.Engine.Animations.CommandsEnabled = true;
        world.Actors.SetVisibleIndex(7, -1);
        stepping.MarkRectangle(7, 5);
        stepping.MarkRectangle(320, 5);
        stepping.MarkRectangle(-1, 5);
        Assert.Equal(default, stepping.Rectangles[5]);
    }

    [Fact]
    public void ASlotBeyondTheListIsFatal()
    {
        var (_, stepping) = Stepping();
        Assert.Throws<ScriptFatalException>(() => stepping.MarkRectangle(7, 400));
    }
}
