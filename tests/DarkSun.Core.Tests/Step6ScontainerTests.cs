using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>
/// Item use (set context, finalize, the details window's enable rules and routes) and the six-cell container (rebuild with repair, place, pickup
/// with currency, exchange), from the original's code (overlays 158, 176, 177 and 200), over a small world: actor 5 (combatant 1, character 1)
/// holding a pack of three items, and a chest (item 4, handle 340) with a pack of its own.
/// </summary>
public sealed class Step6ScontainerTests
{
    internal const int Actor = 5, PackHead = 330, ChestHandle = 340, ChestPack = 341, Held = 342, Descriptors = 196;

    internal sealed class Presentation : IItemUsePresentation, IItemUseServices
    {
        public List<string> Log { get; } = [];

        public void SetDetailsButton(int control, bool enabled) => Log.Add($"button {control:X} {enabled}");

        public void SetPrompt(int id, int flag) => Log.Add($"prompt {id:X} {flag}");

        public void Message(string text) => Log.Add($"message {text}");

        public void DescribeItem(int counter) => Log.Add($"describe {counter}");

        public int ObjectFlags(int handle) => 0;
    }

    internal sealed class World_
    {
        public GameWorld World { get; }
        public ObjectStore Store { get; }
        public byte[] Items { get; } = new byte[12 * 21];
        public byte[] Templates { get; } = new byte[8 * 20];
        public byte[] Combat { get; } = new byte[42 * 58];
        public byte[] Characters { get; } = new byte[8 * 71];
        public Presentation Host { get; } = new();

        public World_()
        {
            var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
            void At(ObjectKind kind, int field, int offset) => offsets[((int)kind - 1) * ObjectLayout.FieldCount + field] = (short)offset;
            At(ObjectKind.Item, 72, 0);
            At(ObjectKind.Item, 82, 2);
            At(ObjectKind.Item, 1, 4);
            At(ObjectKind.Item, 79, 8);
            At(ObjectKind.Item, 4, 10);
            At(ObjectKind.Item, 85, 17);
            At(ObjectKind.Item, 2, 18);
            At(ObjectKind.Combatant, 71, 4);
            At(ObjectKind.Combatant, 72, 6);
            foreach (var (link, at) in new[] { (77, 8), (78, 10), (79, 12), (80, 14), (81, 16) })
            {
                At(ObjectKind.Combatant, link, at);
            }
            At(ObjectKind.Character, 72, 16);
            At(ObjectKind.ItemTemplate, 16, 15);
            var types = new byte[ObjectLayout.FieldCount];
            types[1] = 0x16;
            types[2] = (byte)ObjectKind.Name;
            types[4] = (byte)ObjectKind.ItemTemplate;
            types[71] = (byte)ObjectKind.Character;
            types[72] = 0x12;
            types[82] = 0x13;
            types[85] = types[16] = 0x10;
            foreach (var link in new[] { 77, 78, 79, 80, 81 })
            {
                types[link] = 0x15;
            }
            var edges = new short[ObjectLayout.Kinds * ObjectLayout.EdgeWords];
            short[] item = [2, 1, 79];
            item.CopyTo(edges, 0);
            edges[16] = 2;
            short[] combatant = [71, 0, 77, 78, 79, 80, 81];
            combatant.CopyTo(edges, ObjectLayout.EdgeWords);
            edges[ObjectLayout.EdgeWords + 16] = 6;
            var layout = new ObjectLayout(offsets, types, [21, 58, 25, 71, 20], edges);
            var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
            void Handle(int handle, ObjectKind kind, int index)
            {
                catalog[handle * 3] = (byte)kind;
                BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(handle * 3 + 1), (short)index);
            }
            Handle(Actor, ObjectKind.Combatant, 1);
            Handle(PackHead, ObjectKind.Item, 0);
            Handle(ChestHandle, ObjectKind.Item, 4);
            Handle(ChestPack, ObjectKind.Item, 5);
            for (var i = 0; i < 12; i++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(Items.AsSpan(i * 21 + 4), 9999);
                BinaryPrimitives.WriteInt16LittleEndian(Items.AsSpan(i * 21 + 8), 9999);
                BinaryPrimitives.WriteInt16LittleEndian(Items.AsSpan(i * 21 + 12), 0);
            }
            // the actor's pack: item 0 -> item 1; the chest (item 4) hangs its pack on handle 341 (item 5 -> item 6)
            BinaryPrimitives.WriteInt16LittleEndian(Items.AsSpan(4), 1);
            BinaryPrimitives.WriteInt16LittleEndian(Items.AsSpan(4 * 21 + 8), ChestPack);
            BinaryPrimitives.WriteInt16LittleEndian(Items.AsSpan(5 * 21 + 4), 6);
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(58 + 4), 1);
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(58 + 2), 3);
            foreach (var at in new[] { 8, 10, 12, 14, 16 })
            {
                BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(58 + at), 9999);
            }
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(58 + 12), PackHead);
            BinaryPrimitives.WriteInt16LittleEndian(Characters.AsSpan(71 + 12), 17);
            Store = new ObjectStore(layout, catalog, [Items, Combat, new byte[25 * 4], Characters, Templates]) { FreeItemRecord = 7 };
            World = new GameWorld(Store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(),
                new TriggerTable(0), new LoggedScriptWorld(_ => { }));
            World.ItemUse.Presentation = Host;
            World.ItemUse.Services = Host;
            World.ItemUse.MemorySlot = power => power % 9;
            var records = new byte[Descriptors * 32];
            World.PowerTable = ExecutablePowerTable.FromRecords(records);
            World.Targeting.Powers = World.PowerTable;
        }

        public Span<byte> Item(int index) => Items.AsSpan(index * 21, 21);

        public void Describe(int index, int id, int template, int context, int counter, int count = 0)
        {
            var row = Item(index);
            BinaryPrimitives.WriteInt16LittleEndian(row, (short)id);
            BinaryPrimitives.WriteInt16LittleEndian(row[2..], (short)count);
            BinaryPrimitives.WriteInt16LittleEndian(row[10..], (short)template);
            row[14] = (byte)counter;
            row[15] = (byte)context;
        }

        public void Kind(int descriptor, int kind, int first = 0)
        {
            var records = (byte[])typeof(ExecutablePowerTable).GetField("_records", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(World.PowerTable)!;
            records[descriptor * 32 + 12] = (byte)kind;
            records[descriptor * 32] = (byte)first;
        }
    }

    [Fact]
    public void TheContextPromptComesFromTheIndexOrTheItemsCounter()
    {
        var w = new World_();
        var use = w.World.ItemUse;
        use.SetContext(5, 255, 9999);
        Assert.Equal((0, 255, 9999), (use.Prompt, use.ActiveMode, use.ActiveIndex));
        use.SetContext(5, 0, 7);
        Assert.Equal(7 + 0x5208, use.Prompt);
        use.SetContext(5, 1, 0x8A);
        Assert.Equal(0x8A + 0xB2E, use.Prompt);
        use.SetContext(5, 1, 0xAC);
        Assert.Equal(0x2B5F, use.Prompt);
        w.Describe(2, -31008, 1, 33, 65, 33);
        use.SetContext(5, 3, 2);
        Assert.Equal(32 + 0x5208, use.Prompt);                                   // the wand case's 21032
        w.Templates[20 + 15] = 2;                                                // a template with flag 2 reads the byte at +14
        w.Item(2)[14] = 10;
        use.SetContext(5, 3, 2);
        Assert.Equal(9 + 0x5208, use.Prompt);
    }

    [Fact]
    public void CommitOneSpendsTheChargeAndRemovesTheItemAtZeroAndCommitZeroSpendsNothing()
    {
        var w = new World_();
        var use = w.World.ItemUse;
        w.Describe(0, -31008, 1, 33, 2);
        use.SetContext(Actor, 3, 0);
        use.Finalize(0);
        Assert.Equal(2, w.Item(0)[14]);
        Assert.Equal((9999, 255, 0x0F), (use.ActiveIndex, use.ActiveMode, use.ActiveActor));
        use.SetContext(Actor, 3, 0);
        use.Finalize(1);
        Assert.Equal((1, 33), (w.Item(0)[14], (int)w.Item(0)[2]));              // reset writes +2 from +15, then the charge falls
        use.SetContext(Actor, 3, 0);
        use.Finalize(1);
        Assert.Equal(0, w.Item(0)[14]);
        // the pack head went with the item: the actor's pack now starts at item 1
        var pack = w.World.Contents.Gather(Actor);
        Assert.DoesNotContain(Enumerable.Range(0, pack.Count), i => pack[i].Kind == ObjectKind.Item && pack[i].Index == 0);
    }

    [Fact]
    public void AFlaggedTemplateKeepsItsCounterAndTheItemRemains()
    {
        var w = new World_();
        w.Templates[20 + 15] = 2;
        w.Describe(0, -1, 1, 4, 9);
        w.World.ItemUse.SetContext(Actor, 3, 0);
        w.World.ItemUse.Finalize(1);
        Assert.Equal(4, w.Item(0)[14]);                                          // the reset wrote +15 into +14; the decrement is skipped
    }

    [Fact]
    public void ASpellsHistoryAndMemorisedCounterAreUpdated()
    {
        var w = new World_();
        var use = w.World.ItemUse;
        const int counters = 0x4B08 + Actor * 30;
        use.SetMemoryByte(counters + 3, 2);
        foreach (var power in new[] { 3, 12, 3 })
        {
            use.SetContext(Actor, 0, power);
            use.Finalize(1);
        }
        int Word(int cell) => use.MemoryByte(0x4AFD + Actor * 30 + 2 * cell) | use.MemoryByte(0x4AFD + Actor * 30 + 2 * cell + 1) << 8;
        Assert.Equal([13, 4, 0], [Word(0), Word(1), Word(2)]);                  // 3 -> [4]; 12 -> [13, 4]; 3 again is found and stays
        Assert.Equal(0, use.MemoryByte(counters + 3));                           // 3 % 9 = slot 3, spent twice from 2
        use.SetContext(Actor, 1, 12);
        use.SetMemoryByte(0x4B11 + Actor * 30 + 3, 5);
        use.Finalize(1);
        Assert.Equal(4, use.MemoryByte(0x4B11 + Actor * 30 + 3));
    }

    [Fact]
    public void ACommittedUseInCombatSpendsTheActiveActorsAction()
    {
        var w = new World_();
        w.World.Registers.Mode = 1;
        w.Describe(0, -1, 1, 4, 9);
        w.World.ItemUse.SetContext(Actor, 3, 0);
        w.World.ItemUse.Finalize(0);
        Assert.Equal(0x0F, w.World.ItemUse.ActiveActor);
    }

    [Theory]
    [InlineData(0, 30500, 0, 0, false)]                 // no use flag
    [InlineData(1, 30500, 0, 0, true)]                  // a script item
    [InlineData(1, 31017, 0, 0, true)]                  // food
    [InlineData(1, 31041, 0, 0, false)]                 // past the band: no context byte
    [InlineData(1, 100, 5, 0, true)]                    // slot class 0
    [InlineData(1, 100, 5, 6, true)]                    // slot class 6, descriptor 4 usable
    [InlineData(1, 100, 5, 5, false)]                   // slot class 5 disables
    [InlineData(1, 100, 0xC5, 6, false)]                // descriptor 0xC4
    public void TheUseButtonFollowsTheOriginalsRules(int use, int id, int context, int slotClass, bool enabled)
    {
        var w = new World_();
        w.Templates[20 + 9] = (byte)slotClass;
        w.Describe(2, -id, 1, id is 30500 or 31017 or 100 ? context : 0, 0);
        w.Kind(4, 1, first: 0);
        w.World.SceneMode = 2;
        w.World.ItemUse.OpenDetails(2, 10, 20, use);
        Assert.Equal(enabled, w.World.ItemUse.UseEnabled);
        Assert.Equal(2, w.World.Inventory.State.DetailsItem);
        Assert.Equal(1, w.World.Inventory.State.DetailsToggle);
    }

    [Fact]
    public void TheUseFlagIsKeptOnlyWhileTheSceneIsSuspended()
    {
        var w = new World_();
        w.Describe(2, -100, 1, 5, 0);
        w.Templates[20 + 9] = 0;
        w.World.SceneMode = 1;
        w.World.ItemUse.OpenDetails(2, 0, 0, 1);
        Assert.Equal(0, w.World.Inventory.State.DetailsUse);
        Assert.False(w.World.ItemUse.UseEnabled);
        w.World.ItemUse.CloseDetails();
        Assert.Equal(-1, w.World.Inventory.State.DetailsItem);
    }

    [Fact]
    public void TheWorldRouteClosesTheScreensSetsTheContextAndBeginsTheTargeting()
    {
        var w = new World_();
        w.Describe(2, -31008, 1, 33, 65, 33);
        w.Kind(32, 1);
        w.World.SceneMode = 2;
        w.World.Inventory.State.SelectedActor = 9;
        w.World.ItemUse.OpenDetails(2, 0, 0, 1);
        w.World.ItemUse.Use(4);
        Assert.Equal((9, 3, 2), ((int)w.World.ItemUse.ActiveActor, (int)w.World.ItemUse.ActiveMode, (int)w.World.ItemUse.ActiveIndex));
        Assert.Equal(21032, w.World.ItemUse.Prompt);
        var t = w.World.Targeting.State;
        Assert.Equal((9, 21032, 32, 1, 6), (t.Caster, t.Aux, t.Power, t.Aux2, (int)t.Level));
        Assert.True(w.World.Targeting.Active);
        Assert.Equal(1, w.World.SceneMode);
        Assert.Equal(-1, w.World.Inventory.State.DetailsItem);
    }

    [Fact]
    public void ThePortraitRouteWaitsForAPortrait()
    {
        var w = new World_();
        w.Describe(2, -100, 1, 11, 0, 10);
        w.Kind(10, 3);
        w.World.SceneMode = 2;
        w.World.Inventory.State.SelectedActor = 9;
        w.World.ItemUse.OpenDetails(2, 0, 0, 1);
        w.World.ItemUse.Use(0);
        var state = w.World.Inventory.State;
        Assert.Equal((10, 1), ((int)state.PendingDescriptor, (int)state.PortraitTarget));
        Assert.Equal(3, state.ActiveMode);
        Assert.Equal(2, state.ActiveIndex);
        Assert.False(w.World.Targeting.Active);
    }

    [Fact]
    public void ADescriptorFrom248RestoresThePsionicPointsAndSpendsTheItem()
    {
        var w = new World_();
        w.Describe(0, -100, 1, 250, 1, 5);
        w.World.SceneMode = 2;
        w.World.Inventory.State.SelectedActor = Actor;
        BinaryPrimitives.WriteInt16LittleEndian(w.Characters.AsSpan(Actor * 71 + 12), 17);
        w.World.ItemUse.OpenDetails(0, 0, 0, 1);
        w.World.ItemUse.Use(0);
        Assert.Equal(17, BinaryPrimitives.ReadInt16LittleEndian(w.Combat.AsSpan(Actor * 58 + 2)));      // combat+2 = character+12 of the party index
        Assert.Equal(0, w.Item(0)[14]);                                                          // the charge fell to zero
        Assert.Equal((9999, 255), ((int)w.World.ItemUse.ActiveIndex, (int)w.World.ItemUse.ActiveMode));
    }

    [Fact]
    public void AModifierOfEightOrMoreOnlyDescribesTheItem()
    {
        var w = new World_();
        w.Describe(2, -100, 1, 5, 7, 12);
        w.World.SceneMode = 2;
        w.World.ItemUse.OpenDetails(2, 0, 0, 1);
        w.World.ItemUse.Use(8);
        Assert.Contains("describe 12", w.Host.Log);
        Assert.False(w.World.ItemUse.DetailsOpen);
        Assert.Equal(0, w.World.ItemUse.ActiveMode);                              // no context was established
    }

    [Fact]
    public void ADetailsCallbackOfKindOneClosesAndReturnsMinusOne()
    {
        var w = new World_();
        w.Describe(2, -100, 1, 5, 7);
        w.World.SceneMode = 2;
        w.World.ItemUse.OpenDetails(2, 0, 0, 1);
        Assert.Equal(-1, w.World.ItemUse.DetailsCallback([1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]));
        Assert.False(w.World.ItemUse.DetailsOpen);
    }

    // ---- the container

    private static void Place(World_ w, int item, int position)
    {
        w.Item(item)[17] = (byte)position;
    }

    [Fact]
    public void TheRebuildMapsPositionsToCellsAndRepairsAnInvalidOne()
    {
        var w = new World_();
        Place(w, 5, 2);
        Place(w, 6, 0);                                                          // no valid position
        w.World.Inventory.State.SixCellOwner = ChestHandle;
        w.World.Containers.Rebuild();
        var nodes = w.World.Inventory.State.SixCellNodes;
        var graph = w.World.Contents.Gather(ChestHandle, new byte[800]);
        Assert.Equal(5, graph[nodes[1]].Index);                                  // position 2 -> cell 1
        Assert.Equal(1, w.Item(6)[17]);                                          // the repaired item took the first free cell
        Assert.Equal(6, graph[nodes[0]].Index);
        Assert.All(nodes.Skip(2), n => Assert.Equal(-1, n));
    }
}
