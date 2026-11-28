using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>Clone and the services under it: the sorted visible objects, the placement search, the per-actor attempts and the
/// loop that counts them, the story spawn, and the monster table of Request 8. Expectations are worked out by hand from the
/// original's code (the captured cases are replayed in DarkSun.Replay.Tests).</summary>
public sealed class CloneTests
{
    private sealed class Factory(Func<int> create, int checkResult = 0, int? footprint = 0) : IActorFactory
    {
        public List<string> Calls { get; } = [];

        public (int Result, int? Footprint) CheckTemplate(int handle, int template, int placementClass)
        {
            Calls.Add($"check {handle} {template} {placementClass}");
            return (checkResult, footprint);
        }

        public int Create(int template, int pixelX, int pixelY, int placementClass)
        {
            Calls.Add($"create {template} {pixelX} {pixelY} {placementClass}");
            return create();
        }

        public void Reclaim(int level) => Calls.Add($"reclaim {level}");
    }

    private static ActorTable NewActors() => new(new byte[ActorTable.Capacity * ActorTable.RecordSize]);

    private static ObjectLayout Layout(int allegianceOffset = -1)
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 74] = (short)allegianceOffset;
        var types = new byte[ObjectLayout.FieldCount];
        types[74] = 0x10;
        return new ObjectLayout(offsets, types, [21, 58, 1, 71, 1]);
    }

    private static (ActorCloning Cloning, WorldRegisters Registers, CatalogFreeLists Free, ObjectStore Store) Cloning(Factory factory, RegionGrid? map)
    {
        var store = new ObjectStore(Layout(0), new byte[(ObjectStore.ReferenceHandle + 4) * 3], [null, new byte[58 * 20], null, null, null]);
        var actors = NewActors();
        var registers = new WorldRegisters();
        var free = new CatalogFreeLists(store);
        foreach (var handle in new[] { 150, 151, 152 })
        {
            free.Push(handle, CatalogList.Actors);
        }
        var resolver = new OrderSlotResolver(store, actors, new OrderTable(), free, new VisibleObjects(), registers, NoEffectReferences.Instance);
        var placement = new PlacementSearch(() => map, new Viewport(actors, null!));
        return (new ActorCloning(free, resolver, registers, placement, factory), registers, free, store);
    }

    private static RegionGrid Map(params (int X, int Y, byte Flags)[] cells)
    {
        var bytes = new byte[RegionGrid.Cells];
        foreach (var (x, y, flags) in cells)
        {
            bytes[y * RegionGrid.Width + x] = flags;
        }
        return new RegionGrid(bytes);
    }

    private static PlacementSearch Placement(RegionGrid? map) => new(() => map, new Viewport(NewActors(), null!));

    [Fact]
    public void AnActorWithoutAVisibleObjectMovesToAnOrderSlotAndNoVisibleRecordIsWritten()
    {
        // GPL 51:4471 / 51:5487: the original writes the owner word for visible index -1 before its allocation, in no record (2026-11-22)
        var store = new ObjectStore(Layout(0), new byte[(ObjectStore.ReferenceHandle + 4) * 3], [null, new byte[58 * 20], null, null, null]);
        var actors = NewActors();
        var visible = new VisibleObjects();
        var free = new CatalogFreeLists(store);
        free.Push(47, CatalogList.OrderSlots);
        actors.SetVisibleIndex(150, -1);
        var resolver = new OrderSlotResolver(store, actors, new OrderTable(), free, visible, new WorldRegisters(), NoEffectReferences.Instance);

        Assert.Equal(47, resolver.Resolve(150));
        Assert.Equal(-1, actors.VisibleIndex(47));
        Assert.All(visible.Records.ToArray(), b => Assert.Equal(0, b));
    }

    [Fact]
    public void ANewRecordIsSortedByYThenXThenHeightAndTheActorsFollow()
    {
        var list = new VisibleObjects();
        var actors = NewActors();
        VisibleRecord[] records = [new(10, 5, 0, 0x48, 1), new(20, 5, 0, 0x48, 2), new(5, 9, 0, 0x48, 3)];
        for (var i = 0; i < records.Length; i++)
        {
            list.Set(i, records[i]);
            actors.SetVisibleIndex(i + 1, (short)i);
        }
        list.Count = 3;
        actors.SetVisibleIndex(4, 3);
        list.Count++;
        var place = list.Place(3, new VisibleRecord(15, 5, 0, 0x4E, 4), 4, actors);
        Assert.Equal(1, place);
        actors.SetVisibleIndex(4, (short)place);           // the creator stores the index it is given
        Assert.Equal([1, 4, 2, 3], Enumerable.Range(0, 4).Select(i => (int)list.Get(i).Owner));
        Assert.Equal([0, 2, 3, 1], new[] { 1, 2, 3, 4 }.Select(a => (int)actors.VisibleIndex(a)));
    }

    [Fact]
    public void AnEqualRecordIsPlacedBeforeItsTwin()
    {
        var list = new VisibleObjects();
        var actors = NewActors();
        list.Set(0, new VisibleRecord(8, 8, 0, 0x48, 1));
        actors.SetVisibleIndex(1, 0);
        Assert.Equal(0, list.Place(1, new VisibleRecord(8, 8, 0, 0x48, 2), 2, actors));
        Assert.Equal([2, 1], Enumerable.Range(0, 2).Select(i => (int)list.Get(i).Owner));
        Assert.Equal(1, actors.VisibleIndex(1));
    }

    [Fact]
    public void PlacementTakesTheTileFirstThenTheNearestFreeSquareXBeforeY()
    {
        var placement = Placement(Map((10, 10, RegionGrid.Flag40)));
        Assert.True(placement.Find(11, 11, 0, true, 0, out var x, out var y));
        Assert.Equal((11 * 16 + 8, 11 * 16 + 8), (x, y));
        Assert.True(placement.Find(10, 10, 0, false, 0, out x, out y));
        Assert.Equal((9 * 16 + 8, 9 * 16 + 8), (x, y));
    }

    [Fact]
    public void AFootprintNeedsEveryOneOfItsTilesFree()
    {
        // size 8: no width, one tile of depth upward, so a blocked tile above rules a tile out
        Assert.True(Placement(Map((10, 9, RegionGrid.Flag40))).Find(10, 10, 0, false, 8, out var x, out var y));
        Assert.NotEqual((10 * 16 + 8, 10 * 16 + 8), (x, y));
        Assert.False(Placement(null).Find(10, 10, 0, false, 0, out _, out _));
    }

    [Fact]
    public void CloningCountsTheSuccessesAndNamesTheLastActor()
    {
        var made = 0;
        var factory = new Factory(() => 100 + made++);
        var (cloning, registers, free, _) = Cloning(factory, Map());
        Assert.Equal(2, cloning.Many(-18, 2, 10, 10, 6, 0));
        Assert.Equal(101, registers.SecondTarget);
        Assert.Equal(["check 152 18 6", "create 18 168 168 6", "check 152 18 6", "create 18 168 168 6"], factory.Calls);
        // each probe's handle went back, so the list is as it was
        Assert.Equal(152, free.Head(CatalogList.Actors));
    }

    [Fact]
    public void ACountOfZeroOrLessCreatesNothing()
    {
        var factory = new Factory(() => 100);
        var (cloning, _, _, _) = Cloning(factory, Map());
        Assert.Equal(0, cloning.Many(-18, 0, 10, 10, 6, 0));
        Assert.Equal(0, cloning.Many(-18, -5, 10, 10, 6, 0));
        Assert.Empty(factory.Calls);
    }

    [Fact]
    public void TheSumWrapsAsAByte()
    {
        var (cloning, _, _, _) = Cloning(new Factory(() => 7), Map());
        Assert.Equal(1, cloning.Many(-18, 257, 10, 10, 6, 0));
    }

    [Fact]
    // orig: sub_74184's round counter starts at -1 and goes on while its old value is below 1: three rounds
    public void AFailedTemplateCheckReclaimsAndTriesTwiceMore()
    {
        var factory = new Factory(() => 100, checkResult: -1);
        var (cloning, _, _, _) = Cloning(factory, Map());
        Assert.False(cloning.One(-18, 10, 10, 6, 0));
        Assert.Equal(["check 152 18 6", "reclaim 5", "check 152 18 6", "reclaim 5", "check 152 18 6", "reclaim 5"], factory.Calls);
    }

    [Fact]
    public void ACreationThatFailsIsTriedAgain()
    {
        var attempts = 0;
        var (cloning, registers, _, _) = Cloning(new Factory(() => attempts++ == 0 ? -1 : 100), Map());
        Assert.True(cloning.One(-18, 10, 10, 6, 0));
        Assert.Equal(100, registers.SecondTarget);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public void TheStorySpawnSetsTheAllegianceOfTheNewActor()
    {
        var factory = new Factory(() => 7);
        var (cloning, registers, _, store) = Cloning(factory, Map());
        store.SetEntry(7, ObjectKind.Combatant, 7);
        Assert.Equal(7, new StoryActors(cloning, store, registers).Spawn(-296, 58, 58, 2));
        Assert.Equal(2, store.Pool(ObjectKind.Combatant)![7 * 58]);
        Assert.Equal("check 152 296 6", factory.Calls[0]);
        var (failing, _, _, _) = Cloning(new Factory(() => -1), Map());
        Assert.Equal(ObjectStore.NoObject, new StoryActors(failing, store, registers).Spawn(-296, 1, 1, 1));
    }

    private static ObjectStore Party()
    {
        var combat = new byte[42 * 58];
        var characters = new byte[17 * 71];
        for (var member = 0; member < 4; member++)
        {
            combat[member * 58 + 6] = 1;
            characters[member * 71 + 0x24] = 3;       // a class at level 3
            characters[member * 71 + 0x25] = 2;       // and a second at level 2
        }
        return new ObjectStore(Layout(), new byte[(ObjectStore.ReferenceHandle + 4) * 3], [new byte[21], combat, null, characters, null]);
    }

    private static MonsterEncounters Encounters(byte[] table, params int[] draws)
    {
        var queue = new Queue<int>(draws);
        return new MonsterEncounters(Party(), table, queue.Dequeue) { Region = 2 };
    }

    private static byte[] Row(short region, params (short Id, short Weight)[] pairs)
    {
        var row = new byte[42];
        BinaryPrimitives.WriteInt16LittleEndian(row, region);
        for (var i = 0; i < pairs.Length; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(row.AsSpan(2 + 4 * i), pairs[i].Id);
            BinaryPrimitives.WriteInt16LittleEndian(row.AsSpan(4 + 4 * i), pairs[i].Weight);
        }
        return row;
    }

    [Fact]
    public void TheBudgetIsTheGreatestLevelPlusTheClassesLessOnePerMember()
    {
        // each member: greatest 3, two classes -> 3 + 2 - 1 = 4; four members -> 16
        Assert.Equal(16, Encounters([]).PartyBudget());
    }

    [Fact]
    public void TheClosestWeightToTheBudgetWinsAndIsRemembered()
    {
        // three draws pick pairs 0, 1, 2 (rand * 10 / 32768); budget 16: differences 24, 1, 13
        var encounters = Encounters(Row(2, (10, 40), (20, 17), (30, 3)), 0, 3300, 6600);
        Assert.Equal(20, encounters.Select(0, 0));
        Assert.Equal(20, encounters.LastId);
    }

    [Fact]
    public void ADrawOnAnEmptyPairIsRepeated()
    {
        Assert.Equal(10, Encounters(Row(2, (10, 16)), 9000, 0, 0, 0).Select(0, 0));
    }

    [Fact]
    public void TheCountIsTwiceTheBudgetOverTheNextPairsWeightClamped()
    {
        var encounters = Encounters(Row(2, (10, 99), (20, 8), (30, 1)));
        encounters.LastId = 10;
        Assert.Equal(4, encounters.Select(1, 0));          // 32 / 8
        encounters.LastId = 20;
        Assert.Equal(6, encounters.Select(1, 0));          // 32 / 1 clamps to 6
        encounters.LastId = 77;
        Assert.Equal(0, encounters.Select(1, 0));
    }

    [Fact]
    public void TheSecondArgumentChoosesTheWorldRegion()
    {
        var encounters = Encounters(Row(255, (10, 16)), 0, 0, 0);
        Assert.Equal(0, encounters.Select(0, 0));
        Assert.Equal(10, encounters.Select(0, 1));
    }
}
