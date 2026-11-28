using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The opcodes AdjustMoney (exe 0xBC94), Fetch (0xAB8E), PartyJoin (0xB202), PartyLeave (0xB228) and CompareText (0xB4BF), the party
/// flag clear sub_7440D (exe 0x6B07D) and the start-up reset sub_742A5 (exe 0x6AF15), worked out by hand from the original's code.
/// </summary>
public sealed class PartyAndResetTests
{
    // ---- the opcodes ----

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

    /// <summary>A world that records the orders and the money it is asked for.</summary>
    private sealed class Recorder : IScriptWorld
    {
        public List<string> Calls { get; } = [];

        public void IssueOrder(int selector, int kind, int first, int second) => Calls.Add($"order {selector} {kind} {first} {second}");

        public void ChangeMoney(int amount) => Calls.Add($"money {amount}");

        public int Request(int kind, int target, int a, int b) => throw new NotSupportedException();
        public int GetRange(int source, int selector) => throw new NotSupportedException();
        public void BindEventTile(int selector) => throw new NotSupportedException();
        public int NextPartyMember(int previous) => throw new NotSupportedException();
        public void RegisterTrigger(TriggerList list, TriggerRegistration trigger) => throw new NotSupportedException();
        public void ClearVisibility(int selector) => throw new NotSupportedException();
        public void WriteOrderScript(OrderScriptPacket packet, OrderScriptMode mode, int extra, byte flags) => throw new NotSupportedException();
        public int Clone(int template, int count, int tileX, int tileY, int placementClass, int search) => throw new NotSupportedException();
        public void PassTime(int amount) => throw new NotSupportedException();
        public int ReadOrderKind(int slot) => throw new NotSupportedException();
        public int? Teleport(int selector, int region, int tileX, int tileY, int search) => throw new NotSupportedException();
        public int TeleportParty(int region, int tileX, int tileY) => throw new NotSupportedException();
        public void Sound(int sound) => throw new NotSupportedException();
        public void Music(int music) => throw new NotSupportedException();
        public void Fight() => throw new NotSupportedException();
        public int LineOfSight(int source, int selector, int radius) => throw new NotSupportedException();
        public int RecordedStatus(int id) => throw new NotSupportedException();
        public void AwardExperience(int actor, int amount) => throw new NotSupportedException();
        public int Give(int count, int item, int receiver, int giver) => throw new NotSupportedException();
        public int NextThing(int container, int previous) => throw new NotSupportedException();
    }

    // word 1 = the accumulator
    private static readonly byte[] KeepAccumulator = [0x16, 0x80, 0x87, 1];

    private static ScriptMachine Machine(byte[] code, IScriptWorld world, IScriptNames? names = null) =>
        new(new ScriptMachineTests.Library(code), new ScriptHost(names ?? new ScriptNameSlots(), new UnportedScriptObjects(), new NoText(), world, () => 0));

    [Fact]
    public void ChangemoneyGivesTheEvaluatedAmountToTheWorld()
    {
        var world = new Recorder();
        // the amount is global long 3 (-30): a negative amount takes money
        var machine = Machine([0x18, 0x00, 7, 0x0C, 0x8A, 3, .. KeepAccumulator], world);
        machine.Variables.GlobalLongs[3] = -30;
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.Equal(["money -30"], world.Calls);
        Assert.Equal(7, machine.Variables.GlobalWords[1]);      // the accumulator is not touched
    }

    [Fact]
    public void ChangemoneyAddsToThePartysMoneyInTheLoadedWorld()
    {
        var registers = new WorldRegisters { Money = 100 };
        var world = World(registers: registers);
        var machine = Machine([0x0C, 0x00, 25, 0x0C, 0x8A, 0], world, registers);
        machine.Variables.GlobalLongs[0] = -400;
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.Equal(100 + 25 - 400, registers.Money);           // the money is not clamped
    }

    [Fact]
    public void FetchIssuesOrderKindTenForTheSecondParameterWithTheFirstAsTarget()
    {
        var world = new Recorder();
        var machine = Machine([0x32, 0x00, 7, 0x00, 11], world);
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.Equal(["order 11 10 7 0"], world.Calls);
        Assert.Equal((short)10, OrderKind.Fetch);
    }

    [Theory]
    [InlineData(0x45)]
    [InlineData(0x46)]
    public void JoinpartyAndLeavepartyEvaluateOneExpressionAndAnswerZero(byte opcode)
    {
        // the accumulator was 7; the handler stores the service's answer (0); the expression's operand is consumed
        var machine = Machine([0x18, 0x00, 7, opcode, 0x00, 5, .. KeepAccumulator], new Recorder());
        machine.Variables.GlobalWords[1] = 99;
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.Equal(0, machine.Variables.GlobalWords[1]);
        Assert.Equal((0, 0), (PartyMembership.Join(5), PartyMembership.Leave(5)));
    }

    private static int Compare(string first, string second, int accumulatorBefore = 7)
    {
        var machine = Machine([0x18, 0x00, (byte)accumulatorBefore, 0x5A, 0x86, 2, 0x86, 3, .. KeepAccumulator], new Recorder());
        System.Text.Encoding.ASCII.GetBytes(first).CopyTo(machine.Variables.GlobalStrings, 2 * ScriptVariables.StringSize);
        System.Text.Encoding.ASCII.GetBytes(second).CopyTo(machine.Variables.GlobalStrings, 3 * ScriptVariables.StringSize);
        machine.Run(1, 0, ScriptMachine.Gpl);
        return machine.Variables.GlobalWords[1];
    }

    [Theory]
    [InlineData("Athas", "Athas", 1)]
    [InlineData("Athas", "athas", 0)]                       // by bytes, not by letters
    [InlineData("Athas", "Athas!", 0)]
    [InlineData("Athas!", "Athas", 0)]
    [InlineData("", "", 1)]
    [InlineData("", "a", 0)]
    public void StringCompareIsOneForTwoEqualTexts(string first, string second, int expected) => Assert.Equal(expected, Compare(first, second));

    [Fact]
    public void StringCompareClearsTheAccumulatorFirstAndGivesNoAnswerForAParameterThatIsNoVariable()
    {
        Assert.Equal(0, Compare("a", "b", accumulatorBefore: 9));
        // one literal: its result cell is the accumulator's
        var machine = Machine([0x18, 0x00, 5, 0x5A, 0x86, 2, 0x00, 1, .. KeepAccumulator], new Recorder());
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.Equal(0, machine.Variables.GlobalWords[1]);
    }

    // ---- the world ----

    private static (ObjectStore Store, byte[] Combat) Store(Action<byte[]>? catalogEntries = null)
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        catalogEntries?.Invoke(catalog);
        var combat = new byte[4 * 58];
        return (new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [21, 58, 1, 71, 1]), catalog,
            [new byte[21], combat, null, new byte[71], null]), combat);
    }

    private static GameWorld World(ObjectStore? store = null, WorldRegisters? registers = null)
    {
        store ??= Store().Store;
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        return new GameWorld(store, actors, registers ?? new WorldRegisters(), new TriggerTable(0), new LoggedScriptWorld(_ => { }));
    }

    private static void Entry(byte[] catalog, int handle, ObjectKind kind, int record)
    {
        catalog[handle * 3] = (byte)kind;
        BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(handle * 3 + 1), (short)record);
    }

    // ---- the party flag clear ----

    [Fact]
    public void ThePartysAiFlagIsClearedUnlessTheRecordKeepsIt()
    {
        var (store, combat) = Store(catalog =>
        {
            Entry(catalog, 0, ObjectKind.Combatant, 0);
            Entry(catalog, 1, ObjectKind.Combatant, 1);
            Entry(catalog, 2, ObjectKind.Combatant, 2);
            Entry(catalog, 3, ObjectKind.Item, 0);
        });
        // the combat record's character index (+4) must be below 17; the flag byte is +33
        BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(0 * 58 + 4), 1);
        BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(1 * 58 + 4), 2);
        BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(2 * 58 + 4), 17);
        combat[0 * 58 + 33] = 0x3F;      // takes the bit off
        combat[1 * 58 + 33] = 0x60;      // bit 0x40: left as it is
        combat[2 * 58 + 33] = 0x20;      // no character (17): left alone
        combat[3 * 58 + 33] = 0x20;      // slot 3 is no combatant
        PartyAiFlags.Clear(store);
        Assert.Equal(new byte[] { 0x1F, 0x60, 0x20, 0x20 }, new[] { combat[33], combat[58 + 33], combat[2 * 58 + 33], combat[3 * 58 + 33] });
    }

    [Fact]
    public void AnUnsetBitStaysUnset()
    {
        var (store, combat) = Store(catalog => Entry(catalog, 0, ObjectKind.Combatant, 0));
        combat[33] = 0x1F;
        PartyAiFlags.Clear(store);
        Assert.Equal(0x1F, combat[33]);
    }

    // ---- the start-up reset ----

    [Fact]
    public void TheResetRebuildsTheTablesFromAnyState()
    {
        var (store, _) = Store(catalog =>
        {
            Entry(catalog, 0, ObjectKind.Combatant, 0);
            Entry(catalog, 20, ObjectKind.Combatant, 1);
            Entry(catalog, 100, ObjectKind.Item, 3);
            Entry(catalog, 300, ObjectKind.Item, 4);
        });
        var registers = new WorldRegisters { Mode = 5, SelectedActor = 7, Reference = 1 };
        var world = World(store, registers);
        store.Party.GuestHandle = 5;
        world.Orders.Issue(20, 15, 3, 4);
        world.Orders.Prepend(20);
        world.Orders.Prepend(2);
        world.Orders.Issue(2, 13, 20, 0);
        world.Paths.SetDirection(2, 3);
        world.Statuses.Set(3, 8);
        world.Resolver.FreeLists.SetHead(CatalogList.Actors, 55);
        world.Resolver.FreeLists.SetCount(CatalogList.Actors, 9);
        world.Resolver.FreeLists.SetCount(CatalogList.Reserved, 3);

        Assert.Equal(1, new WorldCatalogReset(world).Run());

        // the registers and the scratch handles
        Assert.Equal((0, 0, 0x209, 0x20B), ((int)registers.Mode, (int)registers.SelectedActor, (int)registers.Reference, store.Party.GuestHandle));
        // the orders: every record empty and unlinked but the party's four, which are the active list, the last put first
        for (var slot = 4; slot < OrderTable.Slots; slot++)
        {
            var record = world.Orders.Record(slot).ToArray();
            Assert.All(record[..17], b => Assert.Equal(0, b));
            Assert.Equal((0xFF, 0xFF), ((int)record[17], (int)record[18]));
        }
        Assert.Equal(3, world.Orders.Head);
        Assert.Equal(new[] { 0xFF, 0, 1, 2 }, Enumerable.Range(0, 4).Select(s => (int)world.Orders.Next(s)));
        Assert.Equal(new[] { 1, 2, 3, 0xFF }, Enumerable.Range(0, 4).Select(s => (int)world.Orders.Previous(s)));
        Assert.All(Enumerable.Range(0, 4), s => Assert.Equal(0, world.Orders.Kind(s)));
        Assert.All(Enumerable.Range(0, 4), s => Assert.Equal(PathTable.NoDirection, world.Paths.Direction(s)));
        // the catalog: nothing in use; the three free lists, each running from its highest handle down to its lowest (handle 4 is the party's and
        // is never listed, so the order slot list ends at 5)
        for (var handle = 0; handle < store.Count; handle++)
        {
            Assert.Equal(ObjectKind.None, store.Entry(handle).Kind);
        }
        var lists = world.Resolver.FreeLists;
        Assert.Equal((0x2F, 0x13F, 0x207), ((int)lists.Head(CatalogList.OrderSlots), (int)lists.Head(CatalogList.Actors), (int)lists.Head(CatalogList.Reserved)));
        Assert.Equal((0x2E, 0x13E, 0x206), (store.Entry(0x2F).Index, store.Entry(0x13F).Index, store.Entry(0x207).Index));
        Assert.Equal((ObjectStore.NoObject, ObjectStore.NoObject, ObjectStore.NoObject),
            (store.Entry(5).Index, store.Entry(0x30).Index, store.Entry(0x140).Index));
        Assert.Equal((0, 0), ((int)lists.Count(CatalogList.Actors), (int)lists.Count(CatalogList.Reserved)));
        // the story characters' statuses, entry 0 too
        Assert.All(world.Statuses.Bytes.ToArray(), b => Assert.Equal(1, b));
    }

    [Fact]
    public void TheResetRunsAgainWheneverItIsCalled()
    {
        var world = World();
        var reset = new WorldCatalogReset(world);
        Assert.Equal(1, reset.Run());
        world.Registers.Mode = 9;
        world.Orders.Prepend(10);
        Assert.Equal(1, reset.Run());
        Assert.Equal((0, 3), ((int)world.Registers.Mode, (int)world.Orders.Head));
        Assert.Equal(0xFF, world.Orders.Next(0));
    }
}
