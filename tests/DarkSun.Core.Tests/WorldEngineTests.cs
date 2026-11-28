using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Tests;

/// <summary>
/// The visible list's makers and breakers, worked out by hand from the original's code: the reclaim-time actor release sub_2ED17 (exe 0x24117), the
/// drop of low-class objects sub_2EEAC (exe 0x242AC), the visual object record sub_2E652 (exe 0x23A52), the engine start sub_2DF36 (exe 0x23336),
/// the keyboard step sub_25B10 (exe 0x1AF10) and the ranged attack test sub_281AE (exe 0x1D5AE).
/// </summary>
public sealed class WorldEngineTests
{
    private const int Creature = 10;
    private const int Door = 11;
    private const int Far = 1000;

    private sealed class Services : IRemovalServices
    {
        public List<string> Calls { get; } = [];

        public void FlushBackBuffer() => Calls.Add("flush");

        public void Repaint(int viewX, int viewY, int mode, int left, int top, int right, int bottom) =>
            Calls.Add($"repaint {viewX} {viewY} {mode} {left} {top} {right} {bottom}");

        public void CancelTimedEvents(int owner) => Calls.Add($"cancel {owner}");

        public void ClearPartyMark(int source, int parameter) => Calls.Add($"mark {source} {parameter}");

        public byte EffectTypeFlags(int type) => 0;
    }

    private sealed class Animations : IResourceSource
    {
        public byte[]? Read(ResourceKind kind, int resource) => kind == ResourceKind.Animation ? new byte[AnimationCache.HeaderSize + 8] : null;
    }

    /// <summary>A world with a creature (handle 10, a combatant), a door (11, an item) and removable objects 60 to 70 (items), each a record apart.</summary>
    private static (GameWorld World, Services Services, VisibleObjects Visible, AnimationCache Cache) Build()
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        void Entry(int handle, ObjectKind kind, int record)
        {
            catalog[handle * 3] = (byte)kind;
            BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(handle * 3 + 1), (short)record);
        }
        Entry(Creature, ObjectKind.Combatant, 1);
        Entry(Door, ObjectKind.Item, 0);
        foreach (var handle in Enumerable.Range(60, 11))
        {
            Entry(handle, ObjectKind.Item, 0);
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
        return (world, services, visible, new AnimationCache(new Animations(), world.Engine.Animations));
    }

    private static void Show(GameWorld world, VisibleObjects visible, int index, int actor, byte flags = VisibleObjects.InUse, ushort x = 0, ushort y = 0)
    {
        visible.Set(index, new VisibleRecord(x, y, 0, flags, (short)actor));
        world.Actors.SetVisibleIndex(actor, (short)index);
        world.Actors.SetBitmapSlot(actor, -1);
        visible.Count = Math.Max(visible.Count, index + 1);
    }

    // ---- the reclaim-time release ----

    [Fact]
    public void AReleaseLeavesTheRecordInTheListAndTakesTheActorAway()
    {
        var (world, services, visible, cache) = Build();
        Show(world, visible, 0, Creature, VisibleObjects.InUse | 2);
        var slot = cache.Acquire(1);
        world.Actors.SetAnimation(Creature, slot);
        world.Actors.SetBitmapSlot(Creature, 5);
        Assert.True(world.Removal.Reclaim(Creature, 0, 0));
        Assert.Equal(1, visible.Count);
        Assert.Equal(Creature, visible.Owner(0));
        Assert.All(world.Actors.RecordBytes(Creature).ToArray(), b => Assert.Equal(0xFF, b));
        Assert.Equal(0, cache.References(slot));
        Assert.Equal(["cancel 10"], services.Calls);
    }

    [Fact]
    public void TheAnimationSlotIsOnlyGivenUpWhileTheActorHasABitmapSlot()
    {
        var (world, _, visible, cache) = Build();
        Show(world, visible, 0, Door, VisibleObjects.InUse | 1);
        var slot = cache.Acquire(1);
        world.Actors.SetAnimation(Door, slot);
        world.Actors.SetBitmapSlot(Door, -1);
        Assert.True(world.Removal.Reclaim(Door, 0, 0));
        Assert.Equal(1, cache.References(slot));
        Assert.All(world.Actors.RecordBytes(Door).ToArray(), b => Assert.Equal(0xFF, b));
    }

    [Fact]
    public void AnItemNeitherLosesEffectsNorEvents()
    {
        var (world, services, visible, _) = Build();
        Show(world, visible, 0, Door);
        Assert.True(world.Removal.Reclaim(Door, 0, 0));
        Assert.Empty(services.Calls);
    }

    [Fact]
    public void NothingIsReleasedWhileCommandsAreOffForAnActorBeingRemovedOrForClassSixAndUp()
    {
        var (world, _, visible, _) = Build();
        Show(world, visible, 0, Creature);
        world.Engine.Animations.CommandsEnabled = false;
        Assert.False(world.Removal.Reclaim(Creature, 0, 0));
        world.Engine.Animations.CommandsEnabled = true;

        world.Actors.SetFlags(Creature, 2);
        Assert.False(world.Removal.Reclaim(Creature, 0, 0));
        world.Actors.SetFlags(Creature, 0);

        foreach (var recordClass in new[] { 6, 7 })
        {
            Show(world, visible, 0, Creature, (byte)(VisibleObjects.InUse | recordClass));
            Assert.False(world.Removal.Reclaim(Creature, 0, 0));
        }
        Assert.NotEqual(0xFF, world.Actors.Flags(Creature));

        Show(world, visible, 0, Creature, VisibleObjects.InUse | 5);
        Assert.True(world.Removal.Reclaim(Creature, 0, 0));
    }

    [Fact]
    public void ARepaintCoversTheSpriteAndFlushesAPendingScreenFirst()
    {
        var (world, services, visible, _) = Build();
        world.Actors.SetSpriteOrigin(Creature, 100, 50);
        world.Actors.SetBitmapSize(Creature, 30, 40);
        world.Engine.View.X = 20;
        world.Engine.View.Y = 10;
        world.Engine.View.Pending = 1;
        Show(world, visible, 0, Creature);
        Assert.True(world.Removal.Reclaim(Creature, 1, 2));
        Assert.Equal(["cancel 10", "flush", "repaint 20 10 2 80 40 110 80"], services.Calls);
        Assert.Equal(0, world.Engine.View.Pending);
    }

    // ---- the drop of low-class objects ----

    /// <summary>Records 0 to 4: a party object, a far low-class object (60), one in the window (61), a class 7 one (62) and a low handle (40).</summary>
    private static (GameWorld World, VisibleObjects Visible) DropWorld()
    {
        var (world, _, visible, _) = Build();
        Show(world, visible, 0, 2, x: Far);
        Show(world, visible, 1, 60, VisibleObjects.InUse | 1, Far, 0);
        Show(world, visible, 2, 61, VisibleObjects.InUse | 3, 100, 100);
        Show(world, visible, 3, 62, VisibleObjects.InUse | 7, Far, 0);
        Show(world, visible, 4, 40, VisibleObjects.InUse | 1, Far, 0);
        world.Actors.SetTemplate(60, 0x123);
        world.Actors.SetTemplate(61, 0x234);
        world.Actors.SetTemplate(62, 0x345);
        // the window of a screen at the origin: the records between x -65 and 384, and y -64 and 263
        visible.InView(0, 0, 319, 199);
        return (world, visible);
    }

    [Fact]
    public void ALowClassObjectOutsideTheWindowBecomesAStaticObjectAgain()
    {
        var (world, visible) = DropWorld();
        new VisibleDropper(world).DropVisible(3, 0, 0);
        Assert.Equal(5, visible.Count);
        Assert.Equal(-0x123, visible.Owner(1));                  // released: the record keeps the negated template
        Assert.All(world.Actors.RecordBytes(60).ToArray(), b => Assert.Equal(0xFF, b));
        Assert.Equal(61, visible.Owner(2));                      // inside the window: kept
        Assert.Equal(62, visible.Owner(3));                      // class 7 is above 3
        Assert.Equal(40, visible.Owner(4));                      // handles below 48 stay
        Assert.Equal(2, visible.Owner(0));
    }

    [Fact]
    public void WithADistanceOfAnyKindTheObjectsInTheWindowGoToo()
    {
        var (world, visible) = DropWorld();
        new VisibleDropper(world).DropVisible(3, 1, 0);
        Assert.Equal((-0x123, -0x234), (visible.Owner(1), visible.Owner(2)));
        Assert.Equal(62, visible.Owner(3));
    }

    [Fact]
    public void TheClassArgumentIsCappedAtSixAndASixIsNeverReleased()
    {
        var (world, visible) = DropWorld();
        visible.Set(3, visible.Get(3) with { Flags = (byte)(VisibleObjects.InUse | 6) });
        new VisibleDropper(world).DropVisible(0x1FF, 0, 0);      // a byte, 255, then 6: the class 6 record is looked at but not released
        Assert.Equal(-0x123, visible.Owner(1));
        Assert.Equal(62, visible.Owner(3));
        Assert.NotEqual(0xFF, world.Actors.Flags(62));
    }

    [Fact]
    public void RemovingAtOnceTakesTheRecordOutOfTheListAndStopsWhenThereIsRoom()
    {
        var (world, visible) = DropWorld();
        new VisibleDropper(world).DropVisible(7, 1, 1);
        // record 1 (class 1) went at once; there is room (more than 100 free), so the walk ends: the others stay
        Assert.Equal(4, visible.Count);
        Assert.Equal([2, 61, 62, 40], new[] { 0, 1, 2, 3 }.Select(i => (int)visible.Owner(i)));
        Assert.Equal(0xFF, world.Actors.Flags(60));
    }

    [Fact]
    public void WithLittleRoomLeftTheWalkGoesOnAndSkipsTheRecordThatTookThePlaceOfTheRemovedOne()
    {
        var (world, _, visible, _) = Build();
        // three removable objects first, then enough party records to leave 50 free records
        foreach (var (index, actor) in new[] { (0, 60), (1, 61), (2, 62) })
        {
            Show(world, visible, index, actor, VisibleObjects.InUse | 1, Far, 0);
        }
        for (var index = 3; index < VisibleObjects.Capacity - 50; index++)
        {
            visible.Set(index, new VisibleRecord(Far, 0, 0, VisibleObjects.InUse, 1));
        }
        visible.Count = VisibleObjects.Capacity - 50;
        visible.InView(0, 0, 319, 199);
        new VisibleDropper(world).DropVisible(7, 0, 1);
        // 60 went (free 51: not enough), the walk moved on to index 1, which is now 62; 61 slid to index 0 and was not looked at
        Assert.Equal(VisibleObjects.Capacity - 52, visible.Count);
        Assert.Equal(61, visible.Owner(0));
    }

    [Fact]
    public void NothingIsDroppedWhileCommandsAreOff()
    {
        var (world, visible) = DropWorld();
        world.Engine.Animations.CommandsEnabled = false;
        new VisibleDropper(world).DropVisible(7, 1, 1);
        Assert.Equal(5, visible.Count);
        Assert.Equal(60, visible.Owner(1));
    }

    [Fact]
    public void TheDropperLeavesTheOtherReclaimStepToItsPartner()
    {
        var (world, _, _, _) = Build();
        var other = new Recording();
        new VisibleDropper(world, other).DropObjects(4, 2);
        Assert.Equal([(4, 2)], other.Calls);
    }

    private sealed class Recording : IReclaimer
    {
        public List<(int Level, int Kind)> Calls { get; } = [];

        public void DropObjects(int level, int kind) => Calls.Add((level, kind));

        public void DropVisible(int placementClass, int anyDistance, int removeAtOnce) => throw new NotSupportedException();
    }

    // ---- the visual record ----

    [Fact]
    public void AVisualRecordIsSortedInAndMarksTheActorAndItsOwnRecord()
    {
        var (world, _, visible, _) = Build();
        Show(world, visible, 0, 7, VisibleObjects.InUse | 2, 100, 100);
        var records = new VisualRecords(world.Actors, visible);
        Assert.Equal(0, records.Add(7, 50, 60, -3, 5));
        Assert.Equal(2, visible.Count);
        Assert.Equal(new VisibleRecord(50, 60, -3, 0x6D, 7), visible.Get(0));
        Assert.Equal(new VisibleRecord(100, 100, 0, VisibleObjects.InUse | 2 | 0x40, 7), visible.Get(1));
        Assert.Equal(1, world.Actors.VisibleIndex(7));                  // the actor's own record moved down
        Assert.Equal(2, world.Actors.Flags(7));
    }

    [Fact]
    public void ARecordThatSortsAfterEveryOtherLandsOnePastTheNewEndOfTheList()
    {
        var (world, _, visible, _) = Build();
        Show(world, visible, 0, 7, VisibleObjects.InUse, 100, 100);
        visible.Set(1, visible.Get(0));                                  // what a removal leaves past the end: a copy of the last record
        var records = new VisualRecords(world.Actors, visible);
        // the slot the count rose over takes part in the search and the insertion, so a record that sorts after everything is put at the count
        Assert.Equal(2, records.Add(7, 90, 150, 4, 0xFD));              // the class is the low three bits
        Assert.Equal(2, visible.Count);
        Assert.Equal(new VisibleRecord(90, 150, 4, 0x6D, 7), visible.Get(2));
        Assert.Equal(0, world.Actors.VisibleIndex(7));
    }

    [Fact]
    public void ARecordThatSortsInTheMiddleShiftsTheRestUp()
    {
        var (world, _, visible, _) = Build();
        Show(world, visible, 0, 7, VisibleObjects.InUse, 100, 100);
        Show(world, visible, 1, 8, VisibleObjects.InUse, 100, 200);
        visible.Set(2, visible.Get(1));
        var records = new VisualRecords(world.Actors, visible);
        Assert.Equal(1, records.Add(8, 5, 150, 0, 2));
        Assert.Equal(3, visible.Count);
        Assert.Equal([7, 8, 8], new[] { 0, 1, 2 }.Select(i => (int)visible.Owner(i)));
        Assert.Equal((0, 2), (world.Actors.VisibleIndex(7) + 0, (int)world.Actors.VisibleIndex(8)));    // actor 8's own record moved to 2
        Assert.Equal(0x40, visible.Get(2).Flags & 0x40);
    }

    [Fact]
    public void AFullListRefusesAndChangesNothing()
    {
        var (world, _, visible, _) = Build();
        Show(world, visible, 0, 7);
        visible.Count = VisibleObjects.Capacity;
        Assert.Equal(-1, new VisualRecords(world.Actors, visible).Add(7, 1, 2, 3, 4));
        Assert.Equal((VisibleObjects.Capacity, 0), (visible.Count, (int)world.Actors.Flags(7)));
    }

    // ---- the engine start ----

    [Fact]
    public void TheEngineStartsOnceAndEmptiesTheActorTable()
    {
        var (world, _, visible, cache) = Build();
        world.Engine.Animations.CommandsEnabled = true;
        var slot = cache.Acquire(1);
        world.Engine.Animations.CommandsEnabled = false;
        visible.ScanCursor = 9;
        world.Actors.SetFlags(5, 3);
        var init = new WorldEngineInit(world);
        Assert.Equal(1, init.Run());
        Assert.True(world.Engine.Animations.CommandsEnabled);
        Assert.Equal(0, visible.ScanCursor);
        Assert.Equal(0, cache.References(slot));
        for (var actor = 0; actor < ActorTable.Capacity; actor++)
        {
            Assert.Equal(0xFF, world.Actors.Flags(actor));
        }

        // running, it does nothing
        world.Actors.SetFlags(5, 3);
        visible.ScanCursor = 4;
        Assert.Equal(0, init.Run());
        Assert.Equal((3, 4), ((int)world.Actors.Flags(5), (int)visible.ScanCursor));
    }

    // ---- the keyboard step ----

    private const int Combatants = 10;

    /// <summary>Combatants 0 to 9 on the tiles (n, n), open ground, order slots 20 and 21 free.</summary>
    private static GameWorld Walkers(short mode = 0)
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var combat = new byte[(Combatants + 1) * 58];
        foreach (var handle in Enumerable.Range(0, Combatants))
        {
            catalog[handle * 3] = (byte)ObjectKind.Combatant;
            BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(handle * 3 + 1), (short)handle);
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(handle * 58 + 4), 0);
        }
        var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]), catalog,
            [null, combat, null, new byte[71], null]);
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        foreach (var handle in Enumerable.Range(0, Combatants))
        {
            actors.SetCachedPosition(handle, (ushort)(handle * 16 + 8), (ushort)(handle * 16 + 8));
        }
        var registers = new WorldRegisters { Mode = mode };
        var freeLists = new CatalogFreeLists(store);
        foreach (var free in new[] { 21, 20 })
        {
            freeLists.Push(free, CatalogList.OrderSlots);
        }
        var resolver = new OrderSlotResolver(store, actors, new OrderTable(), freeLists, new VisibleObjects(), registers, NoEffectReferences.Instance);
        return new GameWorld(store, actors, registers, new TriggerTable(8), new LoggedScriptWorld(_ => { }), resolver)
        {
            Map = new RegionGrid(new byte[RegionGrid.Cells]),
            Effects = new ActorEffects(new EffectTable(), new NoEffectServices()),
        };
    }

    private sealed class NoEffectServices : IEffectServices
    {
        public int Clock => 0;

        public sbyte ClockDivisor => 1;

        public void ScheduleExpiry(int due, short owner, byte serial) { }

        public void CancelExpiry(short owner, byte serial) { }

        public bool Accepts(short actor, short source, sbyte kind) => true;

        public void BeforeRemove(short actor, short kind) { }

        public void Recalculate(short actor) { }

        public void RewriteTimedOwners(short from, short to) { }
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(3, 0)]
    [InlineData(6, 0)]
    [InlineData(6, 2)]
    public void AFreeTileIsOrderedAndTheMarkerSet(int actor, int mode)
    {
        var world = Walkers((short)mode);
        var step = new ActorStep(world);
        Assert.Equal(1, step.Run(actor, 40, 21));
        // the path service marks the kind it has started by negating it
        Assert.Equal((40, 21, (int)OrderKind.Coordinate), (world.Orders.Target(actor), BinaryPrimitives.ReadInt16LittleEndian(world.Orders.Record(actor)[2..]), Math.Abs(world.Orders.Kind(actor))));
        Assert.Equal(1, step.Marker);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(7, 0)]
    [InlineData(7, 2)]
    public void ABlockedTileIsRefusedAndNothingIsWritten(int actor, int mode)
    {
        var world = Walkers((short)mode);
        RegionGrid.SetFlag(world.Map, 40, 21, RegionGrid.Flag40);
        var step = new ActorStep(world);
        Assert.Equal(0, step.Run(actor, 40, 21));
        Assert.Equal((0, 0), (world.Orders.Target(actor), (int)world.Orders.Kind(actor)));
        Assert.Equal(0, step.Marker);
    }

    [Fact]
    public void APartyMemberInCombatAttacksTheCreatureWhoseFootprintCoversTheBlockedTile()
    {
        var world = Walkers(2);
        RegionGrid.SetFlag(world.Map, 8, 8, RegionGrid.Flag40);
        var step = new ActorStep(world);
        // creature 8 stands on tile (8, 8): handles 5 to 47 are searched and the first that covers the tile is attacked; that counts as done,
        // and no walk is ordered
        Assert.Equal(1, step.Run(1, 8, 8));
        Assert.Equal(0, step.Marker);
        Assert.Equal((0, 0), (world.Orders.Target(1), (int)world.Orders.Kind(1)));
    }

    [Fact]
    public void APartyMemberInCombatWithNoCreatureOnTheBlockedTileGetsNothing()
    {
        var world = Walkers(2);
        RegionGrid.SetFlag(world.Map, 30, 30, RegionGrid.Flag40);
        var step = new ActorStep(world);
        Assert.Equal(0, step.Run(1, 30, 30));
        Assert.Equal(0, step.Marker);
    }

    // ---- the ranged attack test ----

    private const int CombatStride = 58;
    private const int ItemStride = 21;
    private const int TemplateStride = 20;

    private static (GameWorld World, byte[] Items, byte[] Templates) Armed()
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var items = new byte[8 * ItemStride];
        var templates = new byte[8 * TemplateStride];
        var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [ItemStride, CombatStride, 25, 71, TemplateStride]),
            new byte[(ObjectStore.ReferenceHandle + 4) * 3], [items, new byte[4 * CombatStride], new byte[25 * 4], new byte[4 * 71], templates]);
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(8),
            new LoggedScriptWorld(_ => { }));
        // combat record 2's character reference (the object whose things are listed) is 3
        BinaryPrimitives.WriteInt16LittleEndian(world.CombatRecords.Combatant(2)[CombatRecords.CharacterIndex..], 3);
        return (world, items, templates);
    }

    private static void Weapon(byte[] items, byte[] templates, int item, int template, int range, int flags = 0)
    {
        BinaryPrimitives.WriteInt16LittleEndian(items.AsSpan(item * ItemStride + CombatRecords.ItemType), (short)template);
        templates[template * TemplateStride + CombatRecords.TypeRange] = (byte)range;
        BinaryPrimitives.WriteInt16LittleEndian(templates.AsSpan(template * TemplateStride + CombatRecords.TypeFlags), (short)flags);
    }

    private static AttackList ListOf(params (int Kind, int Index, int Property)[] entries)
    {
        var list = new AttackList();
        void Put(int entry, int parent, int kind, int index, int property)
        {
            var at = entry * 10;
            list.Bytes[at + 1] = (byte)parent;
            BinaryPrimitives.WriteInt16LittleEndian(list.Bytes.AsSpan(at + 2), (short)kind);
            BinaryPrimitives.WriteInt16LittleEndian(list.Bytes.AsSpan(at + 4), (short)index);
            BinaryPrimitives.WriteInt16LittleEndian(list.Bytes.AsSpan(at + 6), (short)property);
        }
        Put(0, entries.Length + 1, 2, 3, 0);
        for (var entry = 0; entry < entries.Length; entry++)
        {
            Put(entry + 1, 0, entries[entry].Kind, entries[entry].Index, entries[entry].Property);
        }
        return list;
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(8, 1)]
    [InlineData(9, 0)]          // the range byte must be at least the distance
    [InlineData(-1, 1)]
    public void ARangedWeaponReachesAsFarAsItsRangeByte(int distance, int expected)
    {
        var (world, items, templates) = Armed();
        Weapon(items, templates, 1, 3, 8);
        Assert.Equal(expected, new AttackReach(world).Reaches(ListOf((1, 1, AttackList.WeaponProperty)), 3, distance));
    }

    [Fact]
    public void AMeleeWeaponAloneNeverReaches()
    {
        var (world, items, templates) = Armed();
        Weapon(items, templates, 1, 3, 1);
        Assert.Equal(0, new AttackReach(world).Reaches(ListOf((1, 1, AttackList.WeaponProperty)), 3, 0));
        Assert.Equal(0, new AttackReach(world).Reaches(ListOf(), 3, 0));
        // a ranged item that is carried but not held in a hand is not a weapon
        Weapon(items, templates, 2, 4, 8);
        Assert.Equal(0, new AttackReach(world).Reaches(ListOf((1, 2, 0x10)), 3, 3));
    }

    [Fact]
    public void ARangeByteIsASignedChar()
    {
        var (world, items, templates) = Armed();
        Weapon(items, templates, 1, 3, 0x80);                 // -128: not a ranged weapon at all
        Assert.Equal(0, new AttackReach(world).Reaches(ListOf((1, 1, AttackList.WeaponProperty)), 3, -200));
    }

    [Fact]
    public void AWeaponThatUsesAmmunitionNeedsSome()
    {
        var (world, items, templates) = Armed();
        Weapon(items, templates, 1, 3, 8, flags: 8);
        // the quiver: item record 2 in slot 1, three arrows
        items[2 * ItemStride + CombatRecords.ItemSlot] = 1;
        BinaryPrimitives.WriteInt16LittleEndian(items.AsSpan(2 * ItemStride + CombatRecords.ItemCount), 0);
        var list = ListOf((1, 1, AttackList.WeaponProperty), (1, 2, 0x4F));
        Assert.Equal(0, new AttackReach(world).Reaches(list, 3, 4));
        BinaryPrimitives.WriteInt16LittleEndian(items.AsSpan(2 * ItemStride + CombatRecords.ItemCount), 3);
        items[2 * ItemStride + CombatRecords.ItemEnchant] = 9;
        Assert.Equal(1, new AttackReach(world).Reaches(list, 3, 4));
        Assert.Equal(9, world.CombatState.AmmunitionEnchant);          // the ammunition call leaves its byte, whatever the range says
        Assert.Equal(0, new AttackReach(world).Reaches(list, 3, 20));
    }

    [Fact]
    public void InCombatAReachingFighterMustNotHaveSwungOrActed()
    {
        var (world, items, templates) = Armed();
        Weapon(items, templates, 1, 3, 8);
        var list = ListOf((1, 1, AttackList.WeaponProperty));
        var reach = new AttackReach(world);
        world.Registers.Mode = 2;
        Assert.Equal(1, reach.Reaches(list, 3, 4));
        world.CombatState.Swings[3] = 1;
        Assert.Equal(0, reach.Reaches(list, 3, 4));
        world.CombatState.Swings[3] = 0;
        world.CombatState.BlowsUsed[3] = 1;
        Assert.Equal(0, reach.Reaches(list, 3, 4));
        // outside combat the counters do not matter
        world.Registers.Mode = 0;
        Assert.Equal(1, reach.Reaches(list, 3, 4));
    }

    [Fact]
    public void TheCombatRecordsCharacterReferenceIsTheObjectWhoseThingsAreListed()
    {
        var (world, _, _) = Armed();
        // nothing is held by an object the catalog does not know
        Assert.Equal(0, new AttackReach(world).Reaches(2, 3));
    }
}
