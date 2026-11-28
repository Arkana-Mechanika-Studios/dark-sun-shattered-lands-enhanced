using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>
/// vm_read_complex (exe 0xC656) calls vm_fatal while no field access has succeeded (the far pointer DS:42C8 is still null), and the party's money is one
/// cell (3781:0357) for the scripts' name slot 0x2A and the inventory screens. Native evidence: cr16-gpl031-all1 and cr16-gpl066-all1.
/// </summary>
public sealed class ScriptFirstFieldReadTests
{
    private sealed class OneChunk(byte[] code) : IScriptLibrary
    {
        public byte[]? Load(int chunk, int type) => type == ScriptMachine.Gpl && chunk == 1 ? code : null;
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

    // SetAccumulator of (the selected actor's field 20 == 6), as GPL 31:59 has it; field 20 is not in this layout, so its read fails
    private static readonly byte[] MissingFieldTest = [0x18, 0xB1, 0x80, 0x25, 0x01, 0x14, 0xD7, 0x8F, 0x06];

    // the same test of field 72, which this layout has (the combatant's external id at +6)
    private static readonly byte[] PresentFieldTest = [0x18, 0xB1, 0x80, 0x25, 0x01, 0x48, 0xD7, 0x8F, 0x06];

    private const byte ExitScript = 0x31;

    private static (ScriptMachine Machine, List<int> Fatals) Machine(params byte[][] parts)
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 72] = 6;
        var types = new byte[ObjectLayout.FieldCount];
        types[72] = 0x12;
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        catalog[0] = (byte)ObjectKind.Combatant;
        var combat = new byte[58];
        BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(6), -4);
        var store = new ObjectStore(new ObjectLayout(offsets, types, [1, 58, 1, 71, 1]), catalog, [null, combat, null, new byte[71], null]);
        var registers = new WorldRegisters();
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), registers, new TriggerTable(8),
            new LoggedScriptWorld(_ => { }));
        var machine = new ScriptMachine(new OneChunk([0x00, .. parts.SelectMany(p => p), ExitScript]), new ScriptHost(registers, store, new NoText(), world, () => 0));
        var fatals = new List<int>();
        machine.Fatal = stop =>
        {
            fatals.Add(fatals.Count);
            stop();
        };
        return (machine, fatals);
    }

    [Fact]
    public void AFieldReadBeforeAnyAccessSucceededIsAFatalScriptError()
    {
        var (machine, fatals) = Machine(MissingFieldTest);
        machine.Run(1, 1, ScriptMachine.Gpl);
        Assert.Single(fatals);
    }

    [Fact]
    public void AFailedReadAfterASuccessfulOneIsNotFatal()
    {
        var (machine, fatals) = Machine(PresentFieldTest, MissingFieldTest);
        machine.Run(1, 1, ScriptMachine.Gpl);
        Assert.Empty(fatals);
    }

    [Fact]
    public void TheInventoryMoneyIsTheScriptsMoneySlot()
    {
        var registers = new WorldRegisters();
        var state = new InventoryState(new PartyRoster(), registers);
        registers.Write(ScriptNameSlot.Money, 3_000_000);
        Assert.Equal(3_000_000u, state.Currency);
        state.Currency = 0xFFFFFFF0;
        Assert.Equal(-16, registers.Money);
    }
}
