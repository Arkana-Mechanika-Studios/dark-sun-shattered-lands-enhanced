using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.Tests;

public sealed class ObjectSearchTests
{
    // fields of the test layout (the numbers are the installed game's where it has the field)
    private const int Value = 10, Tag = 11, Next = 1, Name = 2, ExternalId = 72, Ready = 77, Weapon = 78, Pack = 79, Link = 80;

    private const int ItemStride = 12, CombatStride = 20, None = 9999;
    private const int FirstItemHandle = 10, GuestHandle = 4;

    /// <summary>
    /// Items (value at 0, tag at 2, next item index at 4, pack handle at 6, name at 8), combatants at handles 0 to 4
    /// (value 0, external id 6, ready item 8, weapon 10, pack 12, link 14), and the item descriptor name, next, pack.
    /// Item i is handle 10 + i. Every link starts as no object.
    /// </summary>
    private sealed class World
    {
        public World(int items = 4)
        {
            var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
            void At(ObjectKind kind, int field, int offset) => offsets[((int)kind - 1) * ObjectLayout.FieldCount + field] = (short)offset;
            At(ObjectKind.Item, Value, 0);
            At(ObjectKind.Item, Tag, 2);
            At(ObjectKind.Item, Next, 4);
            At(ObjectKind.Item, Pack, 6);
            At(ObjectKind.Item, Name, 8);
            At(ObjectKind.Combatant, Value, 0);
            At(ObjectKind.Combatant, ExternalId, 6);
            At(ObjectKind.Combatant, Ready, 8);
            At(ObjectKind.Combatant, Weapon, 10);
            At(ObjectKind.Combatant, Pack, 12);
            At(ObjectKind.Combatant, Link, 14);
            var types = new byte[ObjectLayout.FieldCount];
            types[Value] = 0x13;
            types[Tag] = 0x13;
            types[Next] = 0x16;
            types[Name] = (byte)ObjectKind.Name;
            types[ExternalId] = 0x12;
            types[Ready] = types[Weapon] = types[Pack] = types[Link] = 0x15;
            var edges = new short[ObjectLayout.Kinds * ObjectLayout.EdgeWords];
            edges[0] = Name;
            edges[1] = Next;
            edges[2] = Pack;
            edges[ObjectLayout.EdgeWords - 1] = 2;
            Layout = new ObjectLayout(offsets, types, [ItemStride, CombatStride, 2, 1, 1], edges);
            var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
            Items = new byte[items * ItemStride];
            Combat = new byte[5 * CombatStride];
            for (var h = 0; h <= GuestHandle; h++)
            {
                Entry(catalog, h, ObjectKind.Combatant, h);
                SetLink(h, Ready, None);
                SetLink(h, Weapon, None);
                SetLink(h, Pack, None);
                Set(Combat, h * CombatStride + 6, 1);               // nobody is in the party yet
            }
            for (var i = 0; i < items; i++)
            {
                Entry(catalog, FirstItemHandle + i, ObjectKind.Item, i);
                Set(Items, i * ItemStride + 4, None);
                Set(Items, i * ItemStride + 6, None);
                Set(Items, i * ItemStride + 8, None);
            }
            Entry(catalog, 400, ObjectKind.Name, 0);
            Store = new ObjectStore(Layout, catalog, [Items, Combat, new byte[2], null, null]);
        }

        public ObjectLayout Layout { get; }
        public byte[] Items { get; }
        public byte[] Combat { get; }
        public ObjectStore Store { get; }

        public void Item(int i, int value, int tag = 0, int next = None, int pack = None, int name = None)
        {
            Set(Items, i * ItemStride, value);
            Set(Items, i * ItemStride + 2, tag);
            Set(Items, i * ItemStride + 4, next);
            Set(Items, i * ItemStride + 6, pack);
            Set(Items, i * ItemStride + 8, name);
        }

        public void SetLink(int combatant, int field, int handle) =>
            Set(Combat, combatant * CombatStride + Layout.Offset(ObjectKind.Combatant, field), handle);

        public void InParty(int combatant) => Set(Combat, combatant * CombatStride + 6, -10 - combatant);

        private static void Entry(byte[] catalog, int handle, ObjectKind kind, int index)
        {
            catalog[handle * 3] = (byte)kind;
            BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(handle * 3 + 1), (short)index);
        }

        private static void Set(byte[] bytes, int at, int value) => BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(at), (short)value);
    }

    private static ObjectSearchQuery Query(int obj, byte test, int comparison = 0, byte start = 0, byte end = 0, int field = Value) =>
        new(obj, start, end, [(ushort)field], 0, test, comparison);

    private static int Search(World w, ObjectSearchQuery query) => w.Store.Search(query);

    [Theory]
    [InlineData(0, 300, 0, 300)]       // minimum
    [InlineData(1, 300, 0, 300)]       // maximum
    [InlineData(2, 300, 0, 300)]       // sum
    [InlineData(3, 300, 0, 1)]         // count
    [InlineData(4, 300, 300, 1)]       // some value equals
    [InlineData(4, 300, 299, 0)]
    [InlineData(5, 300, 250, 1)]       // some value is greater
    [InlineData(5, 300, 300, 0)]
    [InlineData(6, 300, 350, 1)]       // some value is less
    [InlineData(6, 300, 300, 0)]
    public void OneObjectAnswersEachTest(byte test, int value, int comparison, int expected)
    {
        var w = new World();
        w.Item(0, value);
        Assert.Equal(expected, Search(w, Query(FirstItemHandle, test, comparison)));
    }

    [Fact]
    public void ResultsStartAtTheOriginalsInitialValues()
    {
        var w = new World();
        w.Item(0, -4);
        Assert.Equal(-4, Search(w, Query(FirstItemHandle, 0)));
        Assert.Equal(0, Search(w, Query(FirstItemHandle, 1)));                     // the maximum starts at 0
        // a failed read adds nothing: handle 400 is a name, which has no value field
        Assert.Equal(99_999_999, Search(w, Query(400, 0)));
        Assert.Equal(0, Search(w, Query(400, 3)));
        Assert.Equal(-1, w.Store.LastError);
        // no object at all: a negative object, and the party object with nobody in it
        Assert.Equal(int.MaxValue, Search(w, Query(-5, 0)));
        Assert.Equal(0, Search(w, Query(-5, 2)));
        Assert.Equal(int.MaxValue, Search(w, Query(ScriptSelector.Party, 0)));
    }

    [Fact]
    public void TheWalkFollowsNextPackAndNameLinks()
    {
        var w = new World();
        w.Item(0, 5, next: 1, pack: FirstItemHandle + 2, name: 0);
        w.Item(1, 7);
        w.Item(2, 11);
        Assert.Equal(23, Search(w, Query(FirstItemHandle, 2)));
        Assert.Equal(3, Search(w, Query(FirstItemHandle, 3)));                     // the name has no value to count
        Assert.Equal(5, Search(w, Query(FirstItemHandle, 0)));
        Assert.Equal(11, Search(w, Query(FirstItemHandle, 1)));
        Assert.Equal(1, Search(w, Query(FirstItemHandle, 4, 7)));
        Assert.Equal(0, Search(w, Query(FirstItemHandle, 4, 8)));
        Assert.False(w.Store.TraversalOverflowed);
    }

    [Fact]
    public void TheNextLinkIsARecordIndexAndAPackLinkAHandle()
    {
        var w = new World();
        w.Item(0, 1, next: 3);               // item index 3 (handle 13), not handle 3
        w.Item(3, 100);
        w.Item(1, 1000);
        Assert.Equal(101, Search(w, Query(FirstItemHandle, 2)));
    }

    [Fact]
    public void AReferenceReadLeavesTheReferenceHandleItsLastEntry()
    {
        var w = new World();
        w.Item(0, 5, name: 1);
        Search(w, Query(FirstItemHandle, 2));
        Assert.Equal((ObjectKind.Name, 1), w.Store.Entry(ObjectStore.ReferenceHandle));
    }

    [Fact]
    public void ARangeSearchesTheObjectsTheRecordReferences()
    {
        var w = new World();
        w.Item(0, 5);
        w.Item(2, 11);
        w.SetLink(0, Ready, FirstItemHandle);
        w.SetLink(0, Pack, FirstItemHandle + 2);                                      // the weapon stays empty
        // ready item (77) to before the link field (80): words at 8, 10 and 12
        Assert.Equal(16, Search(w, Query(0, 2, start: Ready, end: Link)));
        Assert.Equal(2, Search(w, Query(0, 3, start: Ready, end: Link)));
        // ready item only
        Assert.Equal(5, Search(w, Query(0, 2, start: Ready, end: Weapon)));
        // a field the kind lacks ends the search without reading anything
        Assert.Equal(0, Search(w, Query(0, 2, start: Ready, end: Tag)));
        Assert.Equal(int.MaxValue, Search(w, Query(0, 0, start: Tag, end: Link)));
    }

    [Fact]
    public void ARangeStartingAtOffsetZeroCollectsTheObjectOncePerTwoBytes()
    {
        var w = new World();
        w.Combat[0] = 9;                                                           // combatant 0's value
        // from the value field (offset 0) to the ready item (offset 8): four collections of the object itself
        Assert.Equal(4, Search(w, Query(0, 3, start: Value, end: Ready)));
        Assert.Equal(36, Search(w, Query(0, 2, start: Value, end: Ready)));
    }

    [Fact]
    public void ThePartyIsSearchedMemberByMember()
    {
        var w = new World();
        foreach (var member in new[] { 0, 1, 3 })                                  // combatant 2 is not in the party
        {
            w.InParty(member);
        }
        w.Item(0, 5);
        w.Item(1, 7);
        w.Item(2, 100);
        w.Item(3, 11);
        for (var m = 0; m < 4; m++)
        {
            w.SetLink(m, Ready, FirstItemHandle + m);
        }
        const int party = ScriptSelector.Party;
        Assert.Equal(23, Search(w, Query(party, 2, start: Ready, end: Weapon)));
        Assert.Equal(5, Search(w, Query(party, 0, start: Ready, end: Weapon)));
        Assert.Equal(11, Search(w, Query(party, 1, start: Ready, end: Weapon)));
        Assert.Equal(3, Search(w, Query(party, 3, start: Ready, end: Weapon)));
        Assert.Equal(1, Search(w, Query(party, 4, 7, start: Ready, end: Weapon)));
        Assert.Equal(0, Search(w, Query(party, 4, 100, start: Ready, end: Weapon)));
    }

    [Fact]
    public void AGuestJoinsTheWalkOnlyAfterMemberThree()
    {
        var w = new World();
        w.Item(3, 1000);
        w.SetLink(GuestHandle, Ready, FirstItemHandle + 3);
        w.Store.Party.GuestJoined = true;
        w.Store.Party.GuestHandle = GuestHandle;
        var ready = Query(ScriptSelector.Party, 2, start: Ready, end: Weapon);
        foreach (var member in new[] { 0, 1, 2, 3 })
        {
            w.InParty(member);
        }
        Assert.Equal(1000, Search(w, ready));
        // with member 3 missing, the scan after member 2 finds nobody and never offers the guest
        w.Combat.AsSpan(3 * CombatStride + 6).Clear();
        Assert.Equal(0, Search(w, ready));
        w.Store.Party.GuestJoined = false;
        w.InParty(3);
        Assert.Equal(0, Search(w, ready));
    }

    [Fact]
    public void AKeyedPathReadsTheSecondFieldOnlyWhereTheFirstMatchesTheKey()
    {
        var w = new World();
        w.Item(0, 40, tag: 3, next: 1);
        w.Item(1, 50, tag: 4);
        // segments (tag = 3) then (value, test, 45): the path holds the tag, the value field and the 45
        ObjectSearchQuery Keyed(byte test) => new(FirstItemHandle, 0, 0, [Tag, Value, 45], -1, test, 3);
        Assert.Equal(1, Search(w, Keyed(3)));                                      // item 1 has another tag: no read
        Assert.Equal(40, Search(w, Keyed(2)));
        Assert.Equal(1, Search(w, Keyed(6)));                                      // 40 < 45
        Assert.Equal(0, Search(w, Keyed(5)));
    }

    [Theory]
    [InlineData(30, 60, false)]
    [InlineData(31, 62, true)]    // the last name no longer fits; names are harmless to lose
    [InlineData(32, 62, true)]    // the next link of item 30 no longer fits: the chain ends there
    public void TheWalkStackHoldsThirtyOneEntries(int chain, int visited, bool overflowed)
    {
        // a chain of items each with a pack leaf: the leaves wait on the stack while the chain is walked first
        var w = new World(2 * chain);
        for (var k = 0; k < chain; k++)
        {
            w.Item(k, 1, next: k + 1 < chain ? k + 1 : None, pack: FirstItemHandle + chain + k);
            w.Item(chain + k, 1);
        }
        Assert.Equal(visited, Search(w, Query(FirstItemHandle, 3)));
        Assert.Equal(overflowed, w.Store.TraversalOverflowed);
    }

    [Fact]
    public void ATestPastTheSeventhIsRefused()
    {
        var w = new World();
        Assert.Throws<ScriptUnsupportedException>(() => Search(w, Query(FirstItemHandle, 7)));
    }

    [Fact]
    public void TheLayoutKeepsEachKindsTraversalDescriptor()
    {
        var w = new World();
        Assert.Equal((Name, Next, Pack), (w.Layout.Edge(ObjectKind.Item, 0), w.Layout.Edge(ObjectKind.Item, 1), w.Layout.Edge(ObjectKind.Item, 2)));
        Assert.Equal(2, w.Layout.HighestEdge(ObjectKind.Item));
        Assert.Equal((0, 0), (w.Layout.HighestEdge(ObjectKind.Combatant), w.Layout.Edge(ObjectKind.None, 0)));
    }
}
