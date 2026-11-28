using System.Buffers.Binary;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// A new member's starting equipment (sub_70A18) over a small world with the real field layout: a party member (handle 0, combat record 0, character
/// record 0) and a class equipment table the test writes. The expectations are worked out from the assembly.
/// </summary>
public sealed class StartingEquipmentTests
{
    private const int Member = 0;
    private const int ExternalId = 72, Quantity = 82, NextItem = 1, Pack = 79, Template = 4, Slot = 85, Name = 2, CharacterRef = 71, Flags = 16;
    private const int TableAt = 0x38CE * 16 + 0x5400;

    private static readonly int[] Links = [77, 78, 79, 80, 81];

    private sealed class Rig
    {
        public ObjectStore Store { get; }
        public GameWorld World { get; }
        public byte[] Exe { get; } = new byte[320_000];
        public List<(int Handle, int Template, int Priority)> Made { get; } = [];
        public int Result { get; set; }
        public byte[] Characters { get; } = new byte[3 * 71];
        public byte[] Templates { get; } = new byte[4 * 20];
        public byte[] Items { get; } = new byte[12 * 21];

        public Rig()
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
            At(ObjectKind.ItemTemplate, Flags, 0);
            var types = new byte[ObjectLayout.FieldCount];
            types[NextItem] = 0x16;
            types[Name] = (byte)ObjectKind.Name;
            types[Template] = (byte)ObjectKind.ItemTemplate;
            types[CharacterRef] = (byte)ObjectKind.Character;
            types[ExternalId] = 0x12;
            types[Quantity] = 0x13;
            types[Slot] = 0x10;
            types[Flags] = 0x12;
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
            catalog[Member * 3] = (byte)ObjectKind.Combatant;
            for (var free = 0; free < 12; free++)
            {
                var record = Items.AsSpan(free * 21);
                BinaryPrimitives.WriteInt16LittleEndian(record[4..], (short)(free < 11 ? free + 1 : 9999));
                BinaryPrimitives.WriteInt16LittleEndian(record[8..], 9999);
                record[17] = 255;
            }
            var combat = new byte[42 * 58];
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(4), 0);
            foreach (var at in new[] { 8, 10, 12, 14, 16 })
            {
                BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(at), 9999);
            }
            // template 1 is a weapon-like one (flags & 3)
            Templates[20] = 2;
            Store = new ObjectStore(layout, catalog, [Items, combat, new byte[25], Characters, Templates]) { FreeItemRecord = 0 };
            World = new GameWorld(Store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(),
                new TriggerTable(0), new LoggedScriptWorld(_ => { }));
            // two reserved handles for the anchors, and the actors' free list: 70, 71, 72
            World.Resolver.FreeLists.Push(401, CatalogList.Reserved);
            World.Resolver.FreeLists.Push(400, CatalogList.Reserved);
            foreach (var handle in new[] { 72, 71, 70 })
            {
                World.Resolver.FreeLists.Push(handle, CatalogList.Actors);
            }
        }

        public void Table(int entry, int template, int slot)
        {
            BinaryPrimitives.WriteInt16LittleEndian(Exe.AsSpan(TableAt + entry * 3), (short)template);
            Exe[TableAt + entry * 3 + 2] = (byte)slot;
        }

        public int Instantiate(int handle, int template, int priority)
        {
            Made.Add((handle, template, priority));
            if (Result != 0)
            {
                return Result;
            }
            var record = Store.FreeItemRecord;
            Store.FreeItemRecord = Store.RecordValue(ObjectKind.Item, record, NextItem);
            Store.SetRecordValue(ObjectKind.Item, record, ExternalId, template);
            Store.SetRecordValue(ObjectKind.Item, record, Quantity, 1);
            Store.SetRecordValue(ObjectKind.Item, record, NextItem, 9999);
            Store.SetRecordValue(ObjectKind.Item, record, Pack, 9999);
            Store.SetRecordValue(ObjectKind.Item, record, Template, template == 1185 ? 1 : 0);
            Store.SetRecordValue(ObjectKind.Item, record, Slot, -1);
            Store.SetEntry(handle, ObjectKind.Item, record);
            return 0;
        }

        public StartingEquipment Equipment() => new(World, CreationTables.FromExecutable(Exe), Instantiate);

        public void Character(int flags, int race = 1)
        {
            BinaryPrimitives.WriteInt16LittleEndian(Characters.AsSpan(0x12), (short)flags);
            Characters[0x18] = (byte)race;
        }

        /// <summary>The (id, slot) of the items on a combatant's link: the chain hanging from the field.</summary>
        public List<(int Id, int Slot)> Chain(int link)
        {
            var chain = new List<(int, int)>();
            var anchor = Store.RecordValue(ObjectKind.Combatant, Store.Entry(Member).Index, link);
            if (anchor >= ObjectStore.NoObject)
            {
                return chain;
            }
            var record = Store.Entry(anchor).Index;
            for (var guard = 0; record != ObjectStore.NoObject && guard < 10; guard++)
            {
                chain.Add((Store.RecordValue(ObjectKind.Item, record, ExternalId), (byte)Store.RecordValue(ObjectKind.Item, record, Slot)));
                record = Store.RecordValue(ObjectKind.Item, record, NextItem);
            }
            return chain;
        }
    }

    [Fact]
    public void AMemberGetsTheItemsOfTheRangeTheClassFlagPicks()
    {
        var rig = new Rig();
        rig.Table(0, 1012, 3);
        rig.Table(1, 1185, 10);
        rig.Table(2, 1023, 0);
        rig.Character(0x40);
        rig.Equipment().Give(Member);
        // entries 0..2, each made with the priority 7 on the first free handle (released and taken again each time)
        Assert.Equal([(70, 1012, 7), (70, 1185, 7), (70, 1023, 7)], rig.Made);
        // the template of 1185 is a weapon one: it goes under the link 78; the others under 77, the later one in front
        Assert.Equal([(1023, 0), (1012, 3)], rig.Chain(77));
        Assert.Equal([(1185, 10)], rig.Chain(78));
    }

    [Theory]
    [InlineData(0x20, 8, 0xC)]
    [InlineData(0x40, 0, 2)]
    [InlineData(0x200, 3, 7)]
    [InlineData(0x01, 0xD, 0x10)]
    [InlineData(0x08, 0xD, 0x10)]
    [InlineData(0x400, 0x11, 0x13)]
    [InlineData(0x100, 0x14, 0x17)]
    [InlineData(0x80, 0x1A, 0x1B)]
    [InlineData(0x00, 0x18, 0x19)]
    public void TheClassFlagsPickTheRangeInTheOriginalsOrder(int flags, int first, int last)
    {
        var rig = new Rig();
        for (var entry = 0; entry < 0x1E; entry++)
        {
            rig.Table(entry, 2000 + entry, 0);
        }
        rig.Character(flags);
        rig.Equipment().Give(Member);
        Assert.Equal(Enumerable.Range(first, last - first + 1).Select(e => 2000 + e), rig.Made.Select(m => m.Template));
    }

    [Fact]
    public void TheFirstFlagTestedWinsWhenSeveralAreSet()
    {
        var rig = new Rig();
        for (var entry = 0; entry < 0x1E; entry++)
        {
            rig.Table(entry, 2000 + entry, 0);
        }
        rig.Character(0x80 | 0x400 | 0x20);
        rig.Equipment().Give(Member);
        Assert.Equal(2008, rig.Made[0].Template);
    }

    [Fact]
    public void ARaceOfEightGetsItsOneItemWhateverTheClass()
    {
        var rig = new Rig();
        for (var entry = 0; entry < 0x1E; entry++)
        {
            rig.Table(entry, 2000 + entry, 0);
        }
        rig.Character(0x20, race: 8);
        rig.Equipment().Give(Member);
        Assert.Equal([2000 + 0x1C], rig.Made.Select(m => m.Template));
    }

    [Fact]
    public void AnItemThatCannotBeMadeIsDroppedAndTheNextTried()
    {
        var rig = new Rig();
        rig.Table(0, 1012, 3);
        rig.Table(1, 1185, 10);
        rig.Table(2, 1023, 0);
        rig.Character(0x40);
        rig.Result = 1;
        rig.Equipment().Give(Member);
        Assert.Equal(3, rig.Made.Count);
        Assert.Empty(rig.Chain(77));
        Assert.Empty(rig.Chain(78));
    }

    [Fact]
    public void NoFreeHandleMeansNoItems()
    {
        var rig = new Rig();
        rig.Table(0, 1012, 3);
        rig.Character(0x40);
        while (rig.World.Resolver.FreeLists.Pop(CatalogList.Actors) != ObjectStore.NoObject)
        {
        }
        rig.Equipment().Give(Member);
        Assert.Empty(rig.Made);
    }
}
