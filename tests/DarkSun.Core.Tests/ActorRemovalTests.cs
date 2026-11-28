using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The visible object removal (exe 0x23C39) with its actor release (0x23AD4). Expectations are worked out by hand from the
/// disassembly; the one original case (Teleport to region 255, actors/world/0b67e) is replayed in ActorReplayTests.
/// </summary>
public sealed class ActorRemovalTests
{
    private const int Creature = 10;
    private const int Party = 2;
    private const int Door = 11;

    private sealed class Services : IRemovalServices
    {
        public List<string> Calls { get; } = [];

        public void FlushBackBuffer() => Calls.Add("flush");

        public void Repaint(int viewX, int viewY, int mode, int left, int top, int right, int bottom) =>
            Calls.Add($"repaint {viewX} {viewY} {mode} {left} {top} {right} {bottom}");

        public void CancelTimedEvents(int owner) => Calls.Add($"cancel {owner}");

        public void ClearPartyMark(int source, int parameter) => Calls.Add($"mark {source} {parameter}");

        public byte EffectTypeFlags(int type) => type == 4 ? (byte)0x30 : (byte)0;
    }

    private static (GameWorld World, Services Services, VisibleObjects Visible) Build()
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        foreach (var (handle, kind, record) in new[] { (Party, ObjectKind.Combatant, 0), (Creature, ObjectKind.Combatant, 1), (Door, ObjectKind.Item, 0) })
        {
            catalog[handle * 3] = (byte)kind;
            BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(handle * 3 + 1), (short)record);
        }
        var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [21, 58, 1, 71, 1]), catalog,
            [new byte[21], new byte[2 * 58], null, new byte[71], null]);
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        var visible = new VisibleObjects();
        var registers = new WorldRegisters();
        var resolver = new OrderSlotResolver(store, actors, new OrderTable(), new CatalogFreeLists(store), visible, registers, NoEffectReferences.Instance);
        var services = new Services();
        var world = new GameWorld(store, actors, registers, new TriggerTable(0), new LoggedScriptWorld(_ => { }), resolver)
        {
            Map = new RegionGrid(new byte[RegionGrid.Cells]),
            RemovalServices = services,
        };
        return (world, services, visible);
    }

    private static void Show(GameWorld world, VisibleObjects visible, int index, int actor, byte flags = VisibleObjects.InUse, ushort x = 0, ushort y = 0)
    {
        visible.Set(index, new VisibleRecord(x, y, 0, flags, (short)actor));
        world.Actors.SetVisibleIndex(actor, (short)index);
        visible.Count = Math.Max(visible.Count, index + 1);
    }

    [Fact]
    public void ARemovalClosesTheGapRepairsTheIndicesAndClearsTheNewSentinel()
    {
        var (world, _, visible) = Build();
        foreach (var (index, actor) in new[] { (0, 20), (1, Creature), (2, 30) })
        {
            Show(world, visible, index, actor, x: (ushort)(index * 16));
        }
        visible.ScanCursor = 3;
        world.Removal.Remove(1, 1, 0);
        Assert.Equal(2, visible.Count);
        Assert.Equal([20, 30], [visible.Owner(0), visible.Owner(1)]);
        Assert.Equal([0, 1], [(int)world.Actors.VisibleIndex(20), world.Actors.VisibleIndex(30)]);   // 30 moved down
        Assert.Equal(0, visible.Get(2).Flags);
        Assert.Equal(2, visible.ScanCursor);                                    // held down to the count
        Assert.All(world.Actors.RecordBytes(Creature).ToArray(), b => Assert.Equal(0xFF, b));
    }

    [Fact]
    public void AnIndexOutsideTheListDoesNothing()
    {
        var (world, _, visible) = Build();
        Show(world, visible, 0, Creature);
        world.Removal.Remove(-1, 1, 0);
        world.Removal.Remove(1, 1, 0);
        Assert.Equal(1, visible.Count);
    }

    [Fact]
    public void ACreatureLosesItsFootprintAndAPartyMemberItsRecordedTile()
    {
        var (world, _, visible) = Build();
        world.Actors.SetCachedPosition(Party, 5 * 16 + 8, 6 * 16 + 8);
        RegionGrid.SetFlag(world.Map, 5, 6, ActorPlacer.OccupiedMask);
        RegionGrid.SetFlag(world.Map, 5, 6, RegionGrid.Flag80);
        world.Placer.PartyTiles[Party] = (5, 6);
        Show(world, visible, 0, Party);
        world.Removal.Remove(0, 1, 0);
        Assert.Equal(RegionGrid.Flag80, world.Map![5, 6]);                      // only the occupied bits go
        Assert.Equal(((short)0x81, (short)0x63), world.Placer.PartyTiles[Party]);
    }

    [Fact]
    public void AModeCancelsTheCreaturesEventsAndAFlagRepaintsItsSprite()
    {
        var (world, services, visible) = Build();
        var actors = world.Actors;
        actors.SetSpriteOrigin(Creature, 100, 50);
        actors.SetBitmapSize(Creature, 30, 40);
        world.Engine.View.X = 20;
        world.Engine.View.Y = 10;
        Show(world, visible, 0, Creature);
        world.Removal.Remove(0, 0, 0x00020001);                                 // mode 0: no event cancel; repaint with mode 2
        Assert.Equal(["repaint 20 10 2 80 40 110 80"], services.Calls);

        var (second, secondServices, secondVisible) = Build();
        Show(second, secondVisible, 0, Creature);
        second.Removal.Remove(0, 1, 0);
        Assert.Equal(["cancel 10"], secondServices.Calls);
    }

    [Fact]
    public void AnOverlayRecordIsRepaintedOnlyWithAFlagOfExactlyOneAndKeepsItsActor()
    {
        var (world, services, visible) = Build();
        world.Actors.SetAnchor(Creature, 4, 6);
        world.Actors.SetBitmapSize(Creature, 16, 16);
        Show(world, visible, 0, Creature, x: 100, y: 200);
        Show(world, visible, 1, Creature, VisibleObjects.InUse | 0x20, 100, 200);
        world.Engine.View.Pending = 1;
        world.Removal.Remove(1, 1, 2);
        Assert.DoesNotContain(services.Calls, c => c.StartsWith("repaint", StringComparison.Ordinal));
        Assert.Equal(0, world.Engine.View.Pending);                             // flushed on the way
        Assert.Equal(1, visible.Count);
        Assert.NotEqual(0xFF, world.Actors.Flags(Creature));                    // the actor stays

        Show(world, visible, 1, Creature, VisibleObjects.InUse | 0x20, 100, 200);
        services.Calls.Clear();
        world.Removal.Remove(1, 1, 0x00030001);
        Assert.Equal(["repaint 0 0 3 96 194 112 210"], services.Calls);
    }

    [Fact]
    public void AnActorWithFlagTwoTakesItsOverlayRecordsWithIt()
    {
        var (world, _, visible) = Build();
        world.Actors.SetFlags(Creature, 0x02);
        Show(world, visible, 0, Creature);
        Show(world, visible, 1, 30, VisibleObjects.InUse);
        Show(world, visible, 2, Creature, VisibleObjects.InUse | 0x20);
        Show(world, visible, 3, Creature, VisibleObjects.InUse | 0x20);
        world.Removal.Remove(0, 1, 0);
        Assert.Equal(1, visible.Count);
        Assert.Equal(30, visible.Owner(0));
        Assert.Equal(0, world.Actors.VisibleIndex(30));
    }

    [Fact]
    public void ADoorLosesItsMapFootprint()
    {
        var (world, _, visible) = Build();
        world.Actors.SetTemplate(Door, 1130);                                   // a door icon
        world.Actors.SetCachedPosition(Door, 3 * 16, 4 * 16);
        RegionGrid.SetFlag(world.Map, 3, 4, 0xC0);
        RegionGrid.SetFlag(world.Map, 2, 4, RegionGrid.Flag40);                 // an impassable left neighbour: the origin is not marked again
        Show(world, visible, 0, Door);
        world.Removal.Remove(0, 1, 0);
        Assert.Equal(0, world.Map![3, 4] & 0xC0);

        var (open, _, openVisible) = Build();                                   // with a passable neighbour sub_6CB78 marks the origin again
        open.Actors.SetTemplate(Door, 1130);
        open.Actors.SetCachedPosition(Door, 3 * 16, 4 * 16);
        Show(open, openVisible, 0, Door);
        open.Removal.Remove(0, 1, 0);
        Assert.Equal(0xC0, open.Map![3, 4]);
    }

    [Fact]
    public void AnEffectTypeOfTheActorClearsTheMapFlagsOfItsRecord()
    {
        var (world, _, visible) = Build();
        world.Actors.RecordBytes(Creature)[14] = 5;                             // type 4: flags 0x30 clear map flags 80 and 40
        RegionGrid.SetFlag(world.Map, 2, 3, 0xC0);
        Show(world, visible, 0, 20, x: 2 * 16 + 3, y: 3 * 16 + 1);
        visible.Set(0, visible.Get(0) with { Owner = Creature });
        world.Actors.SetVisibleIndex(Creature, 0);
        world.Removal.Remove(0, 1, 0);
        Assert.Equal(0, world.Map![2, 3]);
    }

    [Fact]
    public void ARequestNineReplacementRemovesTheOldObjectAndCreatesTheNewOne()
    {
        var (world, _, visible) = Build();
        var created = new List<string>();
        world.Engine = new EngineServices(world.Objects, world.Actors, new CreatingHost(created));
        world.Actors.SetCachedPosition(Creature, 0x123, 0x2A7);
        Show(world, visible, 0, Creature);
        world.Request(9, Creature, 77, 0);
        Assert.Equal(0, visible.Count);
        Assert.Equal(["77 296 680 0 0 7"], created);
        Assert.Equal(40, world.Registers.SecondTarget);
    }

    private sealed class CreatingHost(List<string> created) : IRequestHost
    {
        public bool CursorOverrideActive() => false;
        public int CursorOverrideResource() => 0;
        public void ReleaseOverlayBuffer() { }
        public void SetCursor(int resource, bool service) { }
        public short LoadAnimation(int resource) => (short)-resource;
        public ushort AnimationSelector(int slot, int entry) => 0;
        public int ResolveItemTemplate(int actor) => 0;
        public int CreateView(int template, int x, int y) => -1;
        public void RedrawView() { }
        public void AnimateView(int actor) { }
        public void ReleaseView() { }

        public int CreateReplacement(int template, int x, int y, int z, int visibleClass, int flags)
        {
            created.Add($"{template} {x} {y} {z} {visibleClass} {flags}");
            return 40;
        }
    }
}
