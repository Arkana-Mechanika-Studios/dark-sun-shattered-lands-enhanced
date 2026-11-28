using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The contents of objects, Give and NextHeldItem, from the original's code (no oracle capture holds them), over a small world with
/// the real field layout: a giver (combatant, handle 6) with a pack of two items, and an empty receiver (handle 7).
/// </summary>
public sealed class ObjectContentsTests
{
    private const int Giver = 6, Receiver = 7, PackHead = 330;
    private const int ExternalId = 72, Quantity = 82, NextItem = 1, Pack = 79, Template = 4, Slot = 85, Name = 2, CharacterRef = 71, Flags = 16;

    private static readonly int[] Links = [77, 78, 79, 80, 81];

    private static (GameWorld World, ObjectStore Store) Game()
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        void At(ObjectKind kind, int field, int offset) => offsets[((int)kind - 1) * ObjectLayout.FieldCount + field] = (short)offset;
        At(ObjectKind.Item, ExternalId, 0);
        At(ObjectKind.Item, Quantity, 2);
        At(ObjectKind.Item, NextItem, 4);
        At(ObjectKind.Item, Pack, 8);
        At(ObjectKind.Item, Template, 10);
        At(ObjectKind.Item, Slot, 17);
        At(ObjectKind.Item, Name, 18);
        At(ObjectKind.Combatant, CharacterRef, 4);
        At(ObjectKind.Combatant, ExternalId, 6);
        At(ObjectKind.Combatant, 77, 8);
        At(ObjectKind.Combatant, 78, 10);
        At(ObjectKind.Combatant, 79, 12);
        At(ObjectKind.Combatant, 80, 14);
        At(ObjectKind.Combatant, 81, 16);
        At(ObjectKind.Character, ExternalId, 16);
        At(ObjectKind.ItemTemplate, Flags, 15);
        var types = new byte[ObjectLayout.FieldCount];
        types[NextItem] = 0x16;
        types[Name] = (byte)ObjectKind.Name;
        types[Template] = (byte)ObjectKind.ItemTemplate;
        types[CharacterRef] = (byte)ObjectKind.Character;
        types[ExternalId] = 0x12;
        types[Quantity] = 0x13;
        types[Slot] = types[Flags] = 0x10;
        foreach (var link in Links)
        {
            types[link] = 0x15;
        }
        var edges = new short[ObjectLayout.Kinds * ObjectLayout.EdgeWords];
        short[] item = [Name, NextItem, Pack];
        item.CopyTo(edges, 0);
        edges[16] = 2;
        short[] combatant = [CharacterRef, 0, 77, 78, 79, 80, 81];
        combatant.CopyTo(edges, ObjectLayout.EdgeWords);
        edges[ObjectLayout.EdgeWords + 16] = 6;
        var layout = new ObjectLayout(offsets, types, [21, 58, 25, 71, 20], edges);

        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        void Handle(int handle, ObjectKind kind, int index)
        {
            catalog[handle * 3] = (byte)kind;
            BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(handle * 3 + 1), (short)index);
        }
        Handle(Giver, ObjectKind.Combatant, 1);
        Handle(Receiver, ObjectKind.Combatant, 2);
        Handle(PackHead, ObjectKind.Item, 0);

        var items = new byte[6 * 21];
        void Item(int index, int id, int quantity, int next, int template, int slot)
        {
            var record = items.AsSpan(index * 21);
            BinaryPrimitives.WriteInt16LittleEndian(record, (short)id);
            BinaryPrimitives.WriteInt16LittleEndian(record[2..], (short)quantity);
            BinaryPrimitives.WriteInt16LittleEndian(record[4..], (short)next);
            BinaryPrimitives.WriteInt16LittleEndian(record[8..], 9999);
            BinaryPrimitives.WriteInt16LittleEndian(record[10..], (short)template);
            record[17] = (byte)slot;
        }
        Item(0, 100, 3, 1, 0, 14);
        Item(1, 200, 1, 9999, 1, 15);
        for (var free = 2; free < 6; free++)
        {
            Item(free, 0, 0, free < 5 ? free + 1 : 9999, 0, 255);
        }
        var combat = new byte[42 * 58];
        for (var c = 1; c <= 2; c++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(c * 58 + 4), (short)c);
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(c * 58 + 6), (short)(-49 - c));
            foreach (var (link, at) in new[] { (77, 8), (78, 10), (79, 12), (80, 14), (81, 16) })
            {
                BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(c * 58 + at), 9999);
            }
        }
        BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(58 + 12), PackHead);
        var templates = new byte[2 * 20];
        templates[20 + 15] = 2;                                                          // template 1 stacks
        var store = new ObjectStore(layout, catalog, [items, combat, new byte[25], new byte[3 * 71], templates]) { FreeItemRecord = 2 };
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(),
            new TriggerTable(0), new LoggedScriptWorld(_ => { }));
        world.Resolver.FreeLists.Push(401, CatalogList.Reserved);
        world.Resolver.FreeLists.Push(400, CatalogList.Reserved);
        return (world, store);
    }

    private static IEnumerable<int> Handles(GameWorld world, ContentList list)
    {
        var handles = new short[ObjectGraphs.Entries];
        world.Contents.Graphs.ResolveHandles(list.Graph, list.Count, list.Root, handles);
        return handles.Select(h => (int)h);
    }

    /// <summary>The slot ItemSlots finds for a holder's list (-1 for the item's "no slot"), or null when none is free.</summary>
    private static int? FreeSlot(GameWorld world, ObjectStore store, ContentList holder, int request)
    {
        var found = new ItemSlots(new RecordPools(store), world.Contents.Graphs).FreeSlot(holder.Graph, request);
        return found is { } slot ? (short)slot : null;
    }

    private static int Value(ObjectStore store, ObjectKind kind, int index, int field) => store.RecordValue(kind, index, field);

    /// <summary>The ids of the chain hanging from a holder's pack.</summary>
    private static List<(int Id, int Quantity, int Slot)> Pack_(ObjectStore store, int holder)
    {
        var chain = new List<(int, int, int)>();
        var (kind, index) = store.Entry(holder);
        var handle = Value(store, kind, index, Pack);
        if (handle == ObjectStore.NoObject)
        {
            return chain;
        }
        var record = store.Entry(handle).Index;
        for (var guard = 0; record != ObjectStore.NoObject && guard < 10; guard++)
        {
            chain.Add((Value(store, ObjectKind.Item, record, ExternalId), Value(store, ObjectKind.Item, record, Quantity),
                (byte)Value(store, ObjectKind.Item, record, Slot)));
            record = Value(store, ObjectKind.Item, record, NextItem);
        }
        return chain;
    }

    private sealed class Factory(ObjectStore store) : IItemFactory
    {
        public List<(int Handle, int Template)> Made { get; } = [];

        public int Instantiate(int handle, int template)
        {
            var record = store.FreeItemRecord;
            if (record == ObjectStore.NoObject)
            {
                return 1;
            }
            store.FreeItemRecord = Value(store, ObjectKind.Item, record, NextItem);
            store.SetRecordValue(ObjectKind.Item, record, ExternalId, template);
            store.SetRecordValue(ObjectKind.Item, record, Quantity, 1);
            store.SetRecordValue(ObjectKind.Item, record, NextItem, 9999);
            store.SetRecordValue(ObjectKind.Item, record, Pack, 9999);
            store.SetRecordValue(ObjectKind.Item, record, Template, template == 300 ? 1 : 0);
            store.SetRecordValue(ObjectKind.Item, record, Slot, -1);
            store.SetEntry(handle, ObjectKind.Item, record);
            Made.Add((handle, template));
            return 0;
        }
    }

    [Fact]
    public void GatherListsAnObjectsCharacterPackAndChain()
    {
        var (world, _) = Game();
        var list = world.Contents.Gather(Giver);
        Assert.Equal(Giver, list.Root);
        Assert.Equal([ContentRole.Root, ContentRole.Referenced, ContentRole.Held, ContentRole.Next], list.Entries.Select(e => e.Role));
        Assert.Equal([ObjectKind.Combatant, ObjectKind.Character, ObjectKind.Item, ObjectKind.Item], list.Entries.Select(e => e.Kind));
        Assert.Equal([1, 1, 0, 1], list.Entries.Select(e => e.Index));
        Assert.Equal([0, 0, 2], list.Entries.Skip(1).Select(e => e.Parent));          // the character and the pack head hang from 0, the chain from the head
        Assert.Equal([Giver, CharacterRef, Pack, NextItem], list.Entries.Select(e => e.Field));
        Assert.Equal([Giver, 0x208, PackHead, 0x208], Handles(world, list).Take(4));
    }

    [Fact]
    public void GatherOfAnEmptyOrFreeObjectIsEmpty()
    {
        var (world, _) = Game();
        Assert.Equal(2, world.Contents.Gather(Receiver).Count);                         // the combatant and its character
        var none = world.Contents.Gather(11);                                          // a free handle
        Assert.Equal((11, 0), (none.Root, none.Count));
        Assert.Equal(0, world.Contents.Gather(9999).Count);
    }

    [Theory]
    [InlineData(-2, true, 16)]          // slots 14 and 15 are taken
    [InlineData(14, false, -1)]
    [InlineData(3, true, 3)]
    [InlineData(-1, true, -1)]
    public void ASlotIsFoundFromTheItemsOfACombatant(int request, bool expected, int slot)
    {
        var (world, store) = Game();
        var found = FreeSlot(world, store, world.Contents.Gather(Giver), request);
        Assert.Equal(expected, found is not null);
        Assert.Equal(slot, found ?? -1);
    }

    [Fact]
    public void OnlyACombatantHasSlotsToFill()
    {
        var (world, store) = Game();
        var chain = world.Contents.Gather(PackHead);                                    // an item holding its successor
        Assert.Equal(-1, FreeSlot(world, store, chain, -2));
        Assert.Null(FreeSlot(world, store, chain, 3));
    }

    [Fact]
    public void MovingTheHeadOfAChainPutsItFirstInTheOtherPackAndHealsTheOldChain()
    {
        var (world, store) = Game();
        var source = world.Contents.Gather(Giver);
        Assert.True(world.Contents.Move(source, 2, ObjectContents.AnyPackSlot, world.Contents.Gather(Receiver), ObjectContents.PackField));
        Assert.Equal([(100, 3, 14)], Pack_(store, Receiver));                           // the first free pack slot of the receiver
        Assert.Equal([(200, 1, 15)], Pack_(store, Giver));                              // the giver's pack handle now names the item after it
        Assert.Equal(PackHead, Value(store, ObjectKind.Combatant, 1, Pack));
        Assert.Equal(ObjectStore.NoObject, Value(store, ObjectKind.Item, 0, NextItem)); // linked in front of nothing
    }

    [Fact]
    public void MovingTheLastOfAChainClearsTheLinkThatPointedToIt()
    {
        var (world, store) = Game();
        Assert.True(world.Contents.Move(world.Contents.Gather(Giver), 3, ObjectContents.AnyPackSlot, world.Contents.Gather(Receiver), 79));
        Assert.Equal([(200, 1, 14)], Pack_(store, Receiver));
        Assert.Equal([(100, 3, 14)], Pack_(store, Giver));                              // item 0 no longer links on
    }

    [Fact]
    public void AMoveIsRefusedWithoutASlotOrAPlace()
    {
        var (world, store) = Game();
        var source = world.Contents.Gather(Giver);
        Assert.False(world.Contents.Move(source, 2, 14, world.Contents.Gather(Giver), 79));           // slot 14 is taken
        Assert.True(world.Contents.Move(source, 3, ObjectContents.AnyPackSlot, world.Contents.Gather(Receiver), 79));    // now it has a pack
        Assert.False(world.Contents.Move(source, 1, ObjectContents.AnyPackSlot, world.Contents.Gather(Receiver), 79));   // a character
        Assert.Single(Pack_(store, Giver));
        Assert.False(world.Contents.Move(source, 2, -2, world.Contents.Gather(Receiver), -1));                       // a negative link needs a holder of one entry at most
    }

    [Fact]
    public void RemovingTheLastItemFreesItsRecordAndClearsTheLink()
    {
        var (world, store) = Game();
        world.Contents.Graphs.Release(world.Contents.Gather(Giver).Graph, 3);
        Assert.Equal([(100, 3, 14)], Pack_(store, Giver));
        Assert.Equal((1, 0), (store.FreeItemRecord, Value(store, ObjectKind.Item, 1, ExternalId)));    // record 1 heads the free chain
        Assert.Equal(2, Value(store, ObjectKind.Item, 1, NextItem));
    }

    [Fact]
    public void RemovingTheHeadHandsTheChainToANewHandle()
    {
        var (world, store) = Game();
        world.Contents.Graphs.Release(world.Contents.Gather(Giver).Graph, 2);
        Assert.Equal([(200, 1, 15)], Pack_(store, Giver));
        Assert.Equal(PackHead, Value(store, ObjectKind.Combatant, 1, Pack));            // the head's handle was freed, and is the first the successor gets
        Assert.Equal((ObjectKind.Item, 1), store.Entry(PackHead));
        Assert.Equal(400, world.Resolver.FreeLists.Head(CatalogList.Reserved));
        Assert.Equal(0, Value(store, ObjectKind.Item, 0, ExternalId));
    }

    [Fact]
    public void RemovingAnObjectRemovesWhatItHolds()
    {
        var (world, store) = Game();
        world.Contents.Graphs.Free(Giver);
        Assert.Equal(0, Value(store, ObjectKind.Combatant, 1, ExternalId));            // a combatant loses its id
        Assert.Equal(0, Value(store, ObjectKind.Character, 1, ExternalId));            // so does a character nobody else uses
        Assert.Equal((0, 0), (Value(store, ObjectKind.Item, 0, ExternalId), Value(store, ObjectKind.Item, 1, ExternalId)));
        world.Contents.Graphs.Free(11);                                              // free handles and 9999 do nothing
        world.Contents.Graphs.Free(9999);
    }

    [Fact]
    public void GiveMovesAWholeStackAndStopsWhenTheGiverHasNoMore()
    {
        var (world, store) = Game();
        Assert.Equal(1, world.Give(5, 200, Receiver, Giver));
        Assert.Equal([(200, 1, 14)], Pack_(store, Receiver));
        Assert.Equal([(100, 3, 14)], Pack_(store, Giver));
        Assert.Equal(0, world.Give(5, 200, Receiver, Giver));                            // none left
    }

    [Fact]
    public void TakeAnswersTheSecondGiveToo()
    {
        var (world, store) = Game();
        // the giver is no party member, so only the second give is made, and the answer is its count (sub_7445D adds it to the guest's, here 0)
        Assert.Equal(2, world.Take(2, 100, Giver, 9999));
        Assert.Equal(1, Value(store, ObjectKind.Item, 0, Quantity));
        Assert.Equal(1, world.Take(5, 100, Giver, 9999));
    }

    [Fact]
    public void GiveWithAnyItemTakesTheFirstOfTheGiversChain()
    {
        var (world, store) = Game();
        Assert.Equal(3, world.Give(3, 0x7FFF, Receiver, Giver));
        Assert.Equal([(100, 3, 14)], Pack_(store, Receiver));
    }

    [Fact]
    public void GiveDestroysOneUnitAtATimeWithoutAReceiver()
    {
        var (world, store) = Game();
        Assert.Equal(2, world.Give(2, 100, 9999, Giver));
        Assert.Equal(1, Value(store, ObjectKind.Item, 0, Quantity));
        Assert.Equal(1, world.Give(5, 100, 9999, Giver));                                // the last unit takes the record
        Assert.Equal([(200, 1, 15)], Pack_(store, Giver));
        Assert.Equal(0, Value(store, ObjectKind.Item, 0, ExternalId));
    }

    [Fact]
    public void GiveMakesAPartOfAStackAgainForTheReceiver()
    {
        var (world, store) = Game();
        var factory = new Factory(store);
        world.ItemFactory = factory;
        Assert.Equal(1, world.Give(1, 100, Receiver, Giver));                           // 1 of the 3 units
        Assert.Equal(2, Value(store, ObjectKind.Item, 0, Quantity));
        Assert.Equal([(100, 1, 14)], Pack_(store, Receiver));
        Assert.Equal(400, factory.Made.Single().Handle);                                // taken from the reserved list, then released
        Assert.Equal(ObjectKind.None, store.Entry(400).Kind);
    }

    [Fact]
    public void GiveWithoutAGiverMakesTheItemsAStackableOneAsASingleStack()
    {
        var (world, store) = Game();
        world.ItemFactory = new Factory(store);
        Assert.Equal(4, world.Give(4, -300, Receiver, 9999));                           // template 300 stacks: 4 in one stack
        Assert.Equal([(300, 4, 14)], Pack_(store, Receiver));
        Assert.Equal(2, world.Give(2, -301, Receiver, 9999));                           // template 301 does not: two items
        Assert.Equal([(301, 1, 16), (301, 1, 15), (300, 4, 14)], Pack_(store, Receiver));
    }

    [Fact]
    public void GiveWithoutAGiverToAHandlePastTheCatalogMakesNothing()
    {
        // GPL 62:5749 gives to 32766 with no giver; the original reads a kind past its catalog that is no holder's and answers 0 (2026-11-22)
        var (world, store) = Game();
        world.ItemFactory = new Factory(store);
        Assert.Equal(0, world.Give(9999, 32766, store.Count + 100, 9999));
    }

    [Fact]
    public void GiveWithoutAFactoryOrAHolderStops()
    {
        var (world, _) = Game();
        Assert.Throws<ScriptUnsupportedException>(() => world.Give(1, -300, Receiver, 9999));
        Assert.Equal(0, world.Give(1, -300, 9999, 9999));
        Assert.Equal(0, world.Give(1, 100, Receiver, 99));                              // a giver that is no object holds nothing
        Assert.Throws<ScriptFatalException>(() => world.Give(1, 100, 99, Giver));   // a receiver that holds no items
    }

    [Fact]
    public void SetthingWalksTheItemsAnObjectHolds()
    {
        var (world, store) = Game();
        Assert.Equal(0x209, world.NextThing(Giver, 9999));                              // the reference register's handle (521)
        Assert.Equal((ObjectKind.Item, 0), store.Entry(0x209));
        Assert.Equal(0x209, world.NextThing(Giver, 0x209));
        Assert.Equal((ObjectKind.Item, 1), store.Entry(0x209));
        Assert.Equal(9999, world.NextThing(Giver, 0x209));                              // no more
        Assert.Equal(0x209, world.NextThing(Giver, 9999));                              // 9999 starts again
        Assert.Equal((ObjectKind.Item, 0), store.Entry(0x209));
        Assert.Equal(9999, world.NextThing(Receiver, 9999));                            // nothing held
    }

    [Fact]
    public void SetthingStartsAgainForAnotherObjectAndDoesNotEnterTheFirstTwoEntries()
    {
        var (world, store) = Game();
        world.NextThing(Giver, 9999);
        world.NextThing(Giver, 0x209);                                                  // the cursor is past both items
        Assert.Equal(0x209, world.NextThing(Giver, 9999));         // an unsent previous restarts
        Assert.Equal(9999, world.NextThing(Receiver, 0x209));                           // another holder restarts from entry 2
        Assert.Equal((ObjectKind.Item, 0), store.Entry(0x209));
    }
}
