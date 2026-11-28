using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

public sealed class ScriptEventsTests
{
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

    /// <summary>Two combatants, handles 0 and 1 (external ids -4 and -5), on tiles (2,3) and (6,7).</summary>
    private static (ScriptMachine Machine, ScriptEvents Events, GameWorld World) Game(params byte[][] chunks)
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 72] = 0;
        var types = new byte[ObjectLayout.FieldCount];
        types[72] = 0x12;
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var combat = new byte[4];
        for (var h = 0; h < 2; h++)
        {
            catalog[h * 3] = (byte)ObjectKind.Combatant;
            catalog[h * 3 + 1] = (byte)h;
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(h * 2), (short)(-4 - h));
        }
        var store = new ObjectStore(new ObjectLayout(offsets, types, [1, 2, 1, 1, 1]), catalog, [null, combat, null, null, null]);
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        actors.SetCachedPosition(0, 2 * 16 + 5, 3 * 16 + 5);
        actors.SetCachedPosition(1, 6 * 16, 7 * 16);
        var registers = new WorldRegisters();
        var world = new GameWorld(store, actors, registers, new TriggerTable(8), new LoggedScriptWorld(_ => { }));
        var machine = new ScriptMachine(new Library(chunks), new ScriptHost(registers, store, new NoText(), world, () => 0));
        return (machine, new ScriptEvents(machine, world), world);
    }

    [Fact]
    public void AnAttackRunsTheTriggerRegisteredForItsTarget()
    {
        var (machine, events, world) = Game(
            [0x65, 0x00, 0x00, 0x00, 0x02, 0x8F, 0xFB],                    // AttackList entry 0, chunk 2, key -5
            [0x16, 0x00, 0x07, 0x87, 0x01]);                               // word 1 = 7
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.Equal(0, machine.Variables.GlobalWords[1]);
        Assert.False(events.Attack(0, 0));                               // handle 0 is id -4: no trigger
        Assert.True(events.Attack(0, 1));                                // handle 1 is id -5
        Assert.Equal(7, machine.Variables.GlobalWords[1]);
        var r = world.Registers;
        Assert.Equal((0, 1, 1), (r.EventActor, r.Target, r.SecondTarget));
        Assert.Equal((2, 3, 0), (r.EventX, r.EventY, r.EventZ));         // the attacker's tile
        Assert.True(events.Attack(0, 1));                                // the trigger stays
        events.Enabled = false;
        Assert.False(events.Attack(0, 1));
    }

    [Fact]
    public void ATileEventPrefersATileTriggerToABox()
    {
        var (machine, events, world) = Game(
            [0x6A, 0x00, 5, 0x00, 5, 0x00, 3, 0x00, 3, 0x00, 0, 0x00, 3, 0x00, 2,   // MoveBoxList (5,5) 3x3 -> chunk 3, priority 2
             0x68, 0x00, 6, 0x00, 6, 0x00, 0, 0x00, 2, 0x00, 1],                   // MoveTileList (6,6) -> chunk 2, priority 1
            [0x16, 0x00, 0x01, 0x87, 0x01],                                         // word 1 = 1
            [0x16, 0x00, 0x02, 0x87, 0x01]);                                        // word 1 = 2
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.True(events.MoveTile(1, 5, 7, 0));                         // only the box holds (5,7)
        Assert.Equal(2, machine.Variables.GlobalWords[1]);
        Assert.True(events.MoveTile(1, 6, 6, 0));                         // the tile wins; its +10 priority byte is 0
        Assert.Equal(1, machine.Variables.GlobalWords[1]);
        Assert.Equal((1, 1, 1), (world.Registers.EventActor, world.Registers.Target, world.Registers.SecondTarget));
        Assert.True(events.MoveTile(1, 6, 6, 1));                         // priority 1 > the tile's 0: the box answers
        Assert.Equal(2, machine.Variables.GlobalWords[1]);
    }
}
