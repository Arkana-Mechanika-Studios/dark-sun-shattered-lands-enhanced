using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>The actor orders: the order table and its active list, the catalog free lists, the relocation of actors into
/// order slots, and the opcodes ClearVisibility, NoOrdersList, VisibleTrigger and HiddenTrigger. Expectations are worked out
/// by hand from the original's code.</summary>
public sealed class OrderTests
{
    private const int Occupied = 70;

    private sealed class Library(params byte[][] chunks) : IScriptLibrary
    {
        public byte[]? Load(int chunk, int type) => type == ScriptMachine.Gpl && chunk >= 1 && chunk <= chunks.Length ? chunks[chunk - 1] : null;
    }

    private sealed class NoText : IScriptText
    {
        public void Print(ReadOnlySpan<byte> text, int mode) { }
        public void PrintValue(int value, int mode) { }
        public void NewLine() { }
        public void Continue() { }
        public int YesNo() => 0;
        public void ShowPicture(int picture) { }
        public void ClearPicture() { }
        public void MenuLine(int line, ReadOnlySpan<byte> text) { }
        public int MenuChoice() => 1;
    }

    /// <summary>Combatants at handles 0..69, handle h with external id -(100 + h); handles 20..22 are free (head 20).</summary>
    private static (ScriptMachine Machine, ScriptEvents Events, GameWorld World, byte[] ActorRecords) Game(LineObstruction? obstruction = null, params byte[][] chunks)
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 72] = 0;
        var types = new byte[ObjectLayout.FieldCount];
        types[72] = 0x12;
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var combat = new byte[Occupied * 2];
        for (var h = 0; h < Occupied; h++)
        {
            catalog[h * 3] = (byte)ObjectKind.Combatant;
            BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(h * 3 + 1), (short)h);
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(h * 2), (short)(-100 - h));
        }
        var store = new ObjectStore(new ObjectLayout(offsets, types, [1, 2, 1, 1, 1]), catalog, [null, combat, null, null, null]);
        var actorRecords = new byte[ActorTable.Capacity * ActorTable.RecordSize];
        var actors = new ActorTable(actorRecords);
        var registers = new WorldRegisters();
        var freeLists = new CatalogFreeLists(store);
        foreach (var free in new[] { 22, 21, 20 })
        {
            freeLists.Push(free, CatalogList.OrderSlots);
        }
        var resolver = new OrderSlotResolver(store, actors, new OrderTable(), freeLists, new VisibleObjects(), registers,
            NoEffectReferences.Instance);
        var world = new GameWorld(store, actors, registers, new TriggerTable(8), new LoggedScriptWorld(_ => { }), resolver);
        var machine = new ScriptMachine(new Library(chunks), new ScriptHost(registers, store, new NoText(), world, () => 0));
        return (machine, new ScriptEvents(machine, world, obstruction), world, actorRecords);
    }

    [Fact]
    public void PrependLinksANewRecordAtTheHeadAndIgnoresALinkedOne()
    {
        var orders = new OrderTable();
        Assert.Equal(-1, orders.Head);
        orders.Prepend(3);
        orders.Prepend(5);
        Assert.Equal(5, orders.Head);
        Assert.Equal((OrderTable.Unlinked, (byte)3), (orders.Previous(5), orders.Next(5)));
        Assert.Equal((5, OrderTable.Unlinked), (orders.Previous(3), orders.Next(3)));
        orders.Prepend(5);                                              // the head already
        orders.Prepend(3);                                              // linked already: it has a previous
        Assert.Equal(5, orders.Head);
        Assert.Equal((5, OrderTable.Unlinked), (orders.Previous(3), orders.Next(3)));
    }

    [Fact]
    public void RemoveReconnectsTheNeighboursRepairsTheHeadAndClearsTheRecord()
    {
        var orders = new OrderTable();
        foreach (var slot in new[] { 3, 5, 7 })
        {
            orders.Prepend(slot);                                       // the list is 7, 5, 3
        }
        orders.SetOrder(5, 9, 8, 4);
        orders.Remove(5);
        Assert.Equal(7, orders.Head);
        Assert.Equal(3, orders.Next(7));
        Assert.Equal(7, orders.Previous(3));
        Assert.All(orders.Record(5)[..17].ToArray(), b => Assert.Equal(0, b));
        Assert.Equal((OrderTable.Unlinked, OrderTable.Unlinked), (orders.Previous(5), orders.Next(5)));
        orders.Remove(7);                                               // the head passes to its next
        Assert.Equal(3, orders.Head);
        Assert.Equal(OrderTable.Unlinked, orders.Previous(3));
        orders.Remove(3);
        Assert.Equal(-1, orders.Head);                                  // the last one: next FF sign-extends to -1
    }

    [Fact]
    public void ScriptsGoToTheirModesCellsAndOnlyTheVisibilityScriptKeepsTheMarkBit()
    {
        var orders = new OrderTable();
        orders.WriteScript(4, OrderScriptMode.Visibility, 0x1234, 55, 1, 0x85);
        orders.WriteScript(4, OrderScriptMode.Idle, 0x0A0B, 12, 2, 0x01);   // idle ignores the mode word and the flags
        Assert.Equal((0x0A0B, 12), (orders.Entry(4, false), orders.Chunk(4, false)));
        Assert.Equal((0x1234, 55), (orders.Entry(4, true), orders.Chunk(4, true)));
        Assert.Equal((1, 0x85), (orders.VisibilityMode(4), orders.Flags(4)));
        orders.WriteScript(4, OrderScriptMode.Visibility, 1, 1, 2, 0x0A);   // bit 7 stays, the radius is replaced
        Assert.Equal((2, 0x8A), (orders.VisibilityMode(4), orders.Flags(4)));
        orders.WriteScript(4, OrderScriptMode.Visibility, 1, 1, 2, 0x0A);   // the old flags are not ORed in
        Assert.Equal(0x8A, orders.Flags(4));
    }

    [Fact]
    public void TargetRewriteSparesOnlyKind15AndReleaseClearsKindsOfSlotsFiveUp()
    {
        var orders = new OrderTable();
        orders.SetOrder(2, 60, 0, 13);
        orders.SetOrder(6, 60, 0, 17);                                  // kind 17 keeps coordinates but is not exempt
        orders.SetOrder(7, 60, 4, 15);
        orders.SetOrder(8, 61, 0, 13);
        orders.RewriteTargets(60, 20);
        Assert.Equal(new short[] { 20, 20, 60, 61 }, new[] { orders.Target(2), orders.Target(6), orders.Target(7), orders.Target(8) });
        orders.SetOrder(3, 30, 0, 13);
        orders.SetOrder(9, 30, 0, 13);
        orders.SetOrder(10, 30, 0, 15);
        orders.ClearOrdersAimedAt(30);
        Assert.Equal(new short[] { 13, 0, 15 }, new[] { orders.Kind(3), orders.Kind(9), orders.Kind(10) });   // slot 3 is a party slot
    }

    [Fact]
    public void FreeListsPopFromTheHeadAndPushOnceEach()
    {
        var (_, _, world, _) = Game();
        var lists = world.Resolver.FreeLists;
        Assert.Equal(20, lists.Head(CatalogList.OrderSlots));
        Assert.Equal(20, lists.Pop(CatalogList.OrderSlots));
        Assert.Equal(21, lists.Head(CatalogList.OrderSlots));
        Assert.Equal(0, world.Objects.Entry(20).Index);                 // a popped cell's link is cleared
        Assert.Equal(ObjectStore.NoObject, lists.Pop(CatalogList.Actors));   // empty
        lists.Push(60, CatalogList.Actors);
        lists.Push(60, CatalogList.Actors);                             // listed already: nothing
        lists.Push(61, CatalogList.Actors);
        Assert.Equal((61, -2), (lists.Head(CatalogList.Actors), lists.Count(CatalogList.Actors)));   // the count falls with each push
        Assert.Equal((ObjectKind.None, 60), world.Objects.Entry(61));   // 61 links to the old head
        Assert.Equal(61, lists.Pop(CatalogList.Actors));
        Assert.Equal((60, -1), (lists.Head(CatalogList.Actors), lists.Count(CatalogList.Actors)));   // a pop counts up
        lists.Push(3, CatalogList.Actors);                              // party handles are never listed (and keep their kind)
        Assert.Equal(ObjectKind.Combatant, world.Objects.Entry(3).Kind);
        Assert.Equal(60, lists.Head(CatalogList.Actors));
    }

    [Fact]
    public void ResolvingAnActorAboveFortyEightMovesItToTheFirstFreeSlot()
    {
        var (_, _, world, records) = Game();
        var (actors, registers, orders, resolver) = (world.Actors, world.Registers, world.Orders, world.Resolver);
        actors.SetCachedPosition(60, 0x123, 0x456);
        actors.SetCachedPosition(20, 0x7, 0x8);
        records[60 * ActorTable.RecordSize] = 0x11;
        resolver.Visible.SetOwner(9, 60);
        BinaryPrimitives.WriteInt16LittleEndian(records.AsSpan(60 * ActorTable.RecordSize + 1), 9);
        registers.EventActor = 60;
        registers.SecondTarget = 60;
        registers.Target = 61;                                          // another handle: stays
        registers.SelectedActor = 60;
        orders.SetOrder(2, 60, 0, 13);
        orders.SetOrder(7, 60, 0, 13);
        orders.SetOrder(8, 60, 5, 15);                                  // coordinates stay
        var before = records.AsSpan(60 * ActorTable.RecordSize, ActorTable.RecordSize).ToArray();

        Assert.Equal(20, resolver.Resolve(60));

        Assert.Equal(before, records.AsSpan(20 * ActorTable.RecordSize, ActorTable.RecordSize).ToArray());
        Assert.All(records.AsSpan(60 * ActorTable.RecordSize, ActorTable.RecordSize).ToArray(), b => Assert.Equal(0xFF, b));
        Assert.Equal(ObjectKind.Combatant, world.Objects.Entry(20).Kind);
        Assert.Equal(60, world.Objects.Entry(20).Index);                // the pool record does not move: only its handle does
        Assert.Equal((ObjectKind.None, ObjectStore.NoObject), world.Objects.Entry(60));   // it links to the empty list's end
        Assert.Equal(60, resolver.FreeLists.Head(CatalogList.Actors));
        Assert.Equal(21, resolver.FreeLists.Head(CatalogList.OrderSlots));
        Assert.Equal(20, resolver.Visible.Owner(9));
        Assert.Equal((20, 61, 20, 20), (registers.EventActor, registers.Target, registers.SecondTarget, registers.SelectedActor));
        Assert.Equal(new short[] { 20, 20, 60 }, new[] { orders.Target(2), orders.Target(7), orders.Target(8) });
        Assert.Equal((13, 13, 15), (orders.Kind(2), orders.Kind(7), orders.Kind(8)));   // repointed in time: the release clears none
    }

    [Fact]
    public void ResolvingLeavesLowActorsAloneAndKeepsAnActorWhenNoSlotIsFree()
    {
        var (_, _, world, _) = Game();
        var resolver = world.Resolver;
        Assert.Equal(7, resolver.Resolve(7));
        Assert.Equal(-5, resolver.Resolve(-5));                         // a negative handle is below 48 as well
        Assert.Equal(20, resolver.FreeLists.Head(CatalogList.OrderSlots));
        resolver.FreeLists.SetHead(CatalogList.OrderSlots, ObjectStore.NoObject);
        Assert.Equal(60, resolver.Resolve(60));                         // not 9999
        Assert.Equal(ObjectKind.Combatant, world.Objects.Entry(60).Kind);
    }

    [Fact]
    public void ReleasingAnOrderSlotClearsItsRecordAndLeavesTheActiveList()
    {
        var (_, _, world, _) = Game();
        var (orders, resolver) = (world.Orders, world.Resolver);
        orders.WriteScript(12, OrderScriptMode.Idle, 5, 6, 0, 0);
        orders.Prepend(12);
        orders.Prepend(13);
        resolver.Release(12);
        Assert.Equal(13, orders.Head);
        Assert.Equal(OrderTable.Unlinked, orders.Next(13));
        Assert.Equal(0, orders.Chunk(12, false));
        Assert.Equal(12, resolver.FreeLists.Head(CatalogList.OrderSlots));   // handle 12 was occupied: now free
        Assert.Equal(ObjectKind.None, world.Objects.Entry(12).Kind);
    }

    [Fact]
    public void NoorderstriggerRegistersTheIdleScriptOfEachSelectedActorAndListsIt()
    {
        var (machine, _, world, _) = Game(null,
            [0x6F, 0x00, 0x04, 0x00, 0x02, 0x00, 0x08]);                    // entry 4, chunk 2, actor handle 8
        world.Registers.EventActor = 99;
        machine.Run(1, 0, ScriptMachine.Gpl);
        var orders = world.Orders;
        Assert.Equal((4, 2), (orders.Entry(8, false), orders.Chunk(8, false)));
        Assert.Equal((0, 0), (orders.Entry(8, true), orders.Chunk(8, true)));
        Assert.Equal(8, orders.Head);
        Assert.Equal(8, world.Registers.EventActor);                    // a handle selector names the actor
    }

    [Fact]
    public void NoorderstriggerByExternalIdRegistersEveryMatchWithoutNamingAnActor()
    {
        var (machine, _, world, _) = Game(null,
            [0x6F, 0x00, 0x04, 0x00, 0x02, 0x91, 0x00, 109]);               // NAME(-109): handle 9 only
        world.Registers.EventActor = 99;
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.Equal(2, world.Orders.Chunk(9, false));
        Assert.Equal(99, world.Registers.EventActor);                   // a negative selector leaves name 0x26 alone
    }

    [Fact]
    public void NoorderstriggerOnAnActorAboveFortyEightMovesItToAnOrderSlot()
    {
        var (machine, _, world, _) = Game(null,
            [0x6F, 0x00, 0x04, 0x00, 0x02, 0x00, 0x3C]);                    // actor handle 60
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.Equal((4, 2), (world.Orders.Entry(20, false), world.Orders.Chunk(20, false)));
        Assert.Equal(20, world.Registers.EventActor);
        Assert.Equal(20, world.Orders.Head);
        Assert.Equal(ObjectKind.None, world.Objects.Entry(60).Kind);
    }

    [Theory]
    [InlineData(0x1B, 1)]
    [InlineData(0x1C, 2)]
    public void TheLineOfSightTriggersRegisterTheVisibilityScript(byte opcode, int expectedMode)
    {
        var (machine, _, world, _) = Game(null,
            [opcode, 0x00, 0x09, 0x00, 0x03, 0x00, 0x08, 0x00, 0x0A]);      // entry 9, chunk 3, actor 8, radius 10
        world.Orders.WriteScript(8, OrderScriptMode.Visibility, 0, 0, 0, 0x80);
        machine.Run(1, 0, ScriptMachine.Gpl);
        var orders = world.Orders;
        Assert.Equal((9, 3), (orders.Entry(8, true), orders.Chunk(8, true)));
        Assert.Equal((0, 0), (orders.Entry(8, false), orders.Chunk(8, false)));
        Assert.Equal((expectedMode, 0x8A), (orders.VisibilityMode(8), orders.Flags(8)));
        Assert.Equal(8, orders.Head);
    }

    [Fact]
    public void ClearLosZeroesTheVisibilityModeAndNothingElse()
    {
        var (machine, _, world, _) = Game(null, [0x1D, 0x00, 0x08]);
        var orders = world.Orders;
        orders.WriteScript(8, OrderScriptMode.Visibility, 9, 3, 1, 12);
        orders.SetOrder(8, 4, 5, 13);
        orders.Prepend(8);
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.Equal(0, orders.VisibilityMode(8));
        Assert.Equal((9, 3, 12, 13, 8), (orders.Entry(8, true), orders.Chunk(8, true), orders.Flags(8), orders.Kind(8), orders.Head));
    }

    [Fact]
    public void ClearLosOnAnActorAboveFortyEightRelocatesIt()
    {
        var (machine, _, world, _) = Game(null, [0x1D, 0x00, 0x3C]);
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.Equal(ObjectKind.None, world.Objects.Entry(60).Kind);
        Assert.Equal(ObjectKind.Combatant, world.Objects.Entry(20).Kind);
    }

    [Fact]
    public void TheIdleCallbackRunsTheScriptOfAnActorWithoutOrdersAndRepeats()
    {
        var (machine, events, world, _) = Game(null,
            [0x06, 0x87, 0x01]);                                              // chunk 1: IncrementWord word 1
        var orders = world.Orders;
        orders.WriteScript(8, OrderScriptMode.Idle, 0, 1, 0, 0);
        orders.Prepend(8);
        events.Idle(8);
        events.Idle(8);
        Assert.Equal(2, machine.Variables.GlobalWords[1]);                  // the registration stays: it ran twice
        Assert.Equal(8, world.Registers.EventActor);
        Assert.Equal(8, orders.Head);
        orders.SetOrder(8, 0, 0, 13);                                       // an actor with an order does not idle
        events.Idle(8);
        Assert.Equal(2, machine.Variables.GlobalWords[1]);
        orders.WriteScript(2, OrderScriptMode.Idle, 0, 1, 0, 0);            // party slots are skipped
        events.Idle(2);
        Assert.Equal(2, machine.Variables.GlobalWords[1]);
    }

    [Fact]
    public void TheIdleCallbackDropsAnActorWithNoScriptsFromTheActiveList()
    {
        var (_, events, world, _) = Game();
        var orders = world.Orders;
        orders.Prepend(8);
        orders.Prepend(9);
        events.Idle(9);                                                     // nothing registered and no visibility: removed
        Assert.Equal(8, orders.Head);
        orders.WriteScript(8, OrderScriptMode.Visibility, 1, 1, 1, 5);
        events.Idle(8);                                                     // a visibility script keeps it listed
        Assert.Equal(8, orders.Head);
    }

    [Theory]
    [InlineData(1, 5, false, true)]      // in range, clear: mode 1 fires
    [InlineData(1, 5, true, false)]
    [InlineData(1, 1, false, false)]     // the radius is 1, the actor is 5 tiles away
    [InlineData(2, 5, false, false)]
    [InlineData(2, 5, true, true)]
    [InlineData(2, 1, false, true)]
    [InlineData(0, 1, true, false)]
    public void TheVisibilityCallbackFiresOnRangeAndObstructionByMode(int mode, int radius, bool blocked, bool fires)
    {
        var (machine, events, world, _) = Game((_, _, _, _) => blocked,
            [0x06, 0x87, 0x01]);                                              // IncrementWord word 1
        world.Actors.SetCachedPosition(10, 16 * 3 + 4, 16 * 4 + 9);            // tile (3,4)
        world.Actors.SetCachedPosition(0, 0, 0);                              // the selected actor on tile (0,0): distance 5
        world.Registers.SelectedActor = 0;
        world.Orders.WriteScript(10, OrderScriptMode.Visibility, 0, 1, (short)mode, (byte)(radius | 0x80));
        events.Visibility(10);
        Assert.Equal(fires ? 1 : 0, machine.Variables.GlobalWords[1]);
        Assert.Equal(fires ? 10 : 0, world.Registers.EventActor);
    }

    [Fact]
    public void TheVisibilityCallbackNeedsTheLiveMapOnlyWhenTheModeIsOn()
    {
        var (_, events, world, _) = Game();
        events.Visibility(10);                                              // mode 0: returns first
        world.Actors.SetCachedPosition(10, 16 * 3 + 4, 16 * 4 + 9);          // tile (3,4), the selected actor on (0,0)
        world.Orders.WriteScript(10, OrderScriptMode.Visibility, 0, 1, 1, 3);
        Assert.Throws<ScriptUnsupportedException>(() => events.Visibility(10));
    }
}
