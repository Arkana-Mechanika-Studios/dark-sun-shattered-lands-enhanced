using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>A text window that shows nothing and picks the first item.</summary>
internal sealed class SilentText : IScriptText
{
    public List<string> Printed { get; } = [];
    public Queue<byte[]> Lines { get; } = [];
    public void Print(ReadOnlySpan<byte> text, int mode) => Printed.Add(System.Text.Encoding.Latin1.GetString(text));
    public void PrintValue(int value, int mode) { }
    public void NewLine() { }
    public void Continue() { }
    public int YesNo() => 0;
    public void ShowPicture(int picture) { }
    public void ClearPicture() { }
    public void MenuLine(int line, ReadOnlySpan<byte> text) { }
    public int MenuChoice() => 1;
    public byte[] ReadLine() => Lines.Dequeue();
}

/// <summary>
/// SetRecordField, Award, Give, NextHeldItem and ReadText over a small real object store, from the original's code (no oracle
/// capture holds them).
/// </summary>
public sealed class ObjectOpcodeTests
{
    private const int ExternalId = 72, Status = 73, Allegiance = 74, CharacterReference = 71, Race = 20, Experience = 41, NextExperience = 42;

    private static readonly int[] ClassFields = [35, 36, 37];

    /// <summary>
    /// Eight combatants, the first four the party: combatant h (58 bytes) names character h (71 bytes); external ids -10, -20, -20,
    /// -20, then -30, -20, -30, -20.
    /// </summary>
    private static (GameWorld World, WorldRegisters Names, ScriptMachine Machine) Game(byte[] chunk, SilentText? text = null)
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        void At(ObjectKind kind, int field, int offset) => offsets[((int)kind - 1) * ObjectLayout.FieldCount + field] = (short)offset;
        At(ObjectKind.Combatant, CharacterReference, 4);
        At(ObjectKind.Combatant, ExternalId, 6);
        At(ObjectKind.Combatant, Status, 28);
        At(ObjectKind.Combatant, Allegiance, 29);
        At(ObjectKind.Character, Experience, 0);
        At(ObjectKind.Character, NextExperience, 4);
        At(ObjectKind.Character, Race, 24);
        for (var i = 0; i < ClassFields.Length; i++)
        {
            At(ObjectKind.Character, ClassFields[i], 33 + i);
        }
        var types = new byte[ObjectLayout.FieldCount];
        types[CharacterReference] = (byte)ObjectKind.Character;
        types[ExternalId] = 0x12;
        types[Status] = types[Allegiance] = types[Race] = 0x10;
        types[Experience] = types[NextExperience] = 0x14;
        foreach (var field in ClassFields)
        {
            types[field] = 0x10;
        }
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var combat = new byte[8 * 58];
        var characters = new byte[8 * 71];
        short[] ids = [-10, -20, -20, -20, -30, -20, -30, -20];
        for (var h = 0; h < 8; h++)
        {
            catalog[h * 3] = (byte)ObjectKind.Combatant;
            BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(h * 3 + 1), (short)h);
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(h * 58 + 4), (short)h);
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(h * 58 + 6), ids[h]);
            combat[h * 58 + 29] = 1;                                             // the party's side
            characters[h * 71 + 24] = 1;                                         // human
        }
        var store = new ObjectStore(new ObjectLayout(offsets, types, [1, 58, 1, 71, 1]), catalog, [null, combat, null, characters, null]);
        var names = new WorldRegisters();
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), names,
            new TriggerTable(0), new LoggedScriptWorld(_ => { }));
        var machine = new ScriptMachine(new ScriptMachineTests.Library(chunk), new ScriptHost(names, store, text ?? new SilentText(), world, () => 0));
        return (world, names, machine);
    }

    private static int Field(GameWorld world, int handle, int field) => world.Objects.ReadField(handle, field);

    [Fact]
    public void SetrecordStoresAtANameSlotsObject()
    {
        var (world, names, machine) = Game([0x40, 0x80, 0x25, 1, Status, 0x00, 5]);       // SetRecordField (slot 0x25).status = 5
        names.Write(0x25, 5);
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.Equal(5, Field(world, 5, Status));
        Assert.Equal(0, Field(world, 6, Status));
        Assert.Equal(5, machine.Accumulator);                                            // the value stays in the accumulator
    }

    [Fact]
    public void SetrecordLeavesTheReservedObjectsAlone()
    {
        var (world, names, machine) = Game([0x40, 0x80, 0x25, 1, Status, 0x00, 5]);
        names.Write(0x25, 3);                                                           // objects 0..3 are the reserved ones
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.Equal(0, Field(world, 3, Status));
        names.Write(0x25, 9999);
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.Equal(0, Field(world, 3, Status));
    }

    [Fact]
    public void SetrecordWithAPositiveWordStoresForEveryObjectWithThatNegatedExternalId()
    {
        var (world, _, machine) = Game([0x40, 0x00, 20, 1, Status, 0x00, 7]);              // everything with id -20
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.Equal([0, 0, 0, 0, 0, 7, 0, 7], Enumerable.Range(0, 8).Select(h => Field(world, h, Status)));   // handles 1..3 are reserved
    }

    // orig: the dispatcher's trace hook (exe 0x22220) sets word 3972:000A to (opcode == 0x33) before every opcode, so a Setrecord (0x40) walk never sees it set
    [Fact]
    public void SetrecordWithAZeroWordDoesNotReachTheExtraMemberOutsideASearch()
    {
        var (world, _, machine) = Game([0x40, 0x00, 0x00, 1, Status, 0x00, 7]);
        world.Objects.Party.GuestJoined = true;                                       // left set by an earlier SearchObjects, say
        world.Objects.Party.GuestHandle = 6;
        machine.Run(1, 0, ScriptMachine.Gpl);
        // the walk starts after handle 0 and meets members 1..3, which are reserved; the extra member is not offered
        Assert.Equal([0, 0, 0, 0, 0, 0, 0, 0], Enumerable.Range(0, 8).Select(h => Field(world, h, Status)));
        Assert.False(world.Objects.Party.GuestJoined);
    }

    // orig: exe 0x22220: word 3972:000A = (opcode == 0x33) on every dispatch; an ExitScript (0x31) with DS:11B2 set first calls sub_856F5
    [Fact]
    public void TheTraceHookOffersTheExtraMemberOnlyDuringASearchAndEndsAWaitingDialogOnExit()
    {
        var (world, _, _) = Game([0x31]);
        world.Objects.Party.GuestHandle = 6;
        world.TraceOpcode((byte)ScriptOpcode.SearchObjects);
        Assert.Equal(6, world.NextPartyMember(3));
        world.TraceOpcode((byte)ScriptOpcode.NextPartyMember);
        Assert.Equal(ObjectStore.NoObject, world.NextPartyMember(3));
        world.TextWait = true;
        world.TraceOpcode((byte)ScriptOpcode.SearchObjects);
        Assert.True(world.TextWait);                                                  // only ExitScript ends the dialogs
        world.TraceOpcode((byte)ScriptOpcode.ExitScript);
        Assert.False(world.TextWait);
        Assert.False(world.Objects.Party.GuestJoined);
    }

    [Fact]
    public void SetrecordWithTheWordAt0x8000ReadsNothing()
    {
        // the reference word is left unread, so its bytes run as opcodes: 0x80 is GetRange, here with the operands 5 and 1
        var (world, names, machine) = Game([0x40, 0x80, 0x00, 0x05, 0x00, 0x01, ScriptCode.ExitScript]);
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.Equal(1, names.Read(0x28));                                              // GetRange named its nearest object
        Assert.Equal(0, Field(world, 0, Status));
    }

    [Fact]
    public void SetrecordNamingNoObjectIsFatal()
    {
        var (_, _, machine) = Game([0x40, 0x80, 0x20, 1, Status, 0x00, 5]);                // slot 0x20 holds no object
        Assert.Throws<ScriptFatalException>(() => machine.Run(1, 0, ScriptMachine.Gpl));
    }

    private static uint Experienced(GameWorld world, int member) =>
        BinaryPrimitives.ReadUInt32LittleEndian(world.Objects.Pool(ObjectKind.Character)!.AsSpan(member * 71));

    private static uint NextMark(GameWorld world, int member) =>
        BinaryPrimitives.ReadUInt32LittleEndian(world.Objects.Pool(ObjectKind.Character)!.AsSpan(member * 71 + 4));

    [Fact]
    public void AwardAddsExperienceAndRaisesTheNextMark()
    {
        var (world, _, _) = Game([]);
        world.AwardExperience(1, 100);
        Assert.Equal((100u, 100u), (Experienced(world, 1), NextMark(world, 1)));
        world.AwardExperience(1, -30);                                                  // a loss: the mark stays
        Assert.Equal((70u, 100u), (Experienced(world, 1), NextMark(world, 1)));
        Assert.Equal((0u, 0u), (Experienced(world, 0), NextMark(world, 0)));
    }

    [Fact]
    public void AwardSharesTheAmountAmongTheClassesAndTruncatesTowardZero()
    {
        var (world, _, _) = Game([]);
        var characters = world.Objects.Pool(ObjectKind.Character)!;
        characters[71 + 24] = 2;                                                        // a dwarf with two classes
        characters[71 + 33] = 1;
        characters[71 + 35] = 4;
        world.AwardExperience(1, 101);
        Assert.Equal(50u, Experienced(world, 1));
        world.AwardExperience(1, -101);
        Assert.Equal(0u, Experienced(world, 1));                                        // -101 / 2 = -50 each way
        characters[2 * 71 + 24] = 3;                                                    // no class at all counts as one
        world.AwardExperience(2, 9);
        Assert.Equal(9u, Experienced(world, 2));
    }

    [Fact]
    public void AwardIsCappedAtTwoBillion()
    {
        var (world, _, _) = Game([]);
        BinaryPrimitives.WriteInt32LittleEndian(world.Objects.Pool(ObjectKind.Character)!.AsSpan(0), 1_999_999_990);
        world.AwardExperience(0, 100);
        Assert.Equal((2_000_000_000u, 2_000_000_000u), (Experienced(world, 0), NextMark(world, 0)));
    }

    // orig: exe 0x6B8EB..0x6B8F8: out of combat the award ends with sub_8F24F (the dialogs end, then the party's level walk); in combat it does not
    [Fact]
    public void AnAwardOutOfCombatEndsTheDialogsForTheLevelWalk()
    {
        var (world, _, _) = Game([]);
        world.TextWait = true;
        world.Registers.Mode = CombatMode.Running;
        world.AwardExperience(0, 100);
        Assert.True(world.TextWait);
        world.Registers.Mode = CombatMode.None;
        world.AwardExperience(0, 100);
        Assert.False(world.TextWait);
    }

    [Fact]
    public void AwardSkipsMembersThatAreOutOfTheFightOrOnAnotherSide()
    {
        var (world, _, _) = Game([]);
        var combat = world.Objects.Pool(ObjectKind.Combatant)!;
        combat[0 * 58 + 28] = 3;                                                        // a status above 2
        combat[1 * 58 + 29] = 2;                                                        // not on the party's side
        combat[2 * 58 + 28] = 0xFF;                                                     // a signed byte: -1 is fine
        world.AwardExperience(0, 100);
        world.AwardExperience(1, 100);
        world.AwardExperience(2, 100);
        world.AwardExperience(4, 100);                                                  // only handles below 4
        Assert.Equal([0u, 0u, 100u, 0u], Enumerable.Range(0, 4).Select(m => Experienced(world, m)));
    }

    [Fact]
    public void InputStringStoresTheLowerCasedLineInTheVariable()
    {
        var text = new SilentText();
        text.Lines.Enqueue("Hello Athas"u8.ToArray());
        var (_, _, machine) = Game([0x42, 0x86, 2], text);                               // ReadText global string 2
        var cell = machine.Variables.GlobalStrings.AsSpan(2 * ScriptVariables.StringSize, ScriptVariables.StringSize);
        cell.Fill((byte)'#');
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.Equal("hello athas", System.Text.Encoding.Latin1.GetString(cell[..11]));
        Assert.All(cell[11..40].ToArray(), b => Assert.Equal(0, b));                      // 40 bytes were copied, zero after the line
        Assert.Equal("##", System.Text.Encoding.Latin1.GetString(cell[40..]));
    }

    [Fact]
    public void InputStringCopiesFortyBytesAndAsksNothingForANonVariable()
    {
        var text = new SilentText();
        text.Lines.Enqueue(System.Text.Encoding.ASCII.GetBytes(new string('X', 60)));
        var (_, _, machine) = Game([0x42, 0x86, 1], text);
        machine.Run(1, 0, ScriptMachine.Gpl);
        var stored = machine.Variables.GlobalStrings.AsSpan(ScriptVariables.StringSize, ScriptVariables.StringSize).ToArray();
        Assert.Equal(new string('x', 40), System.Text.Encoding.ASCII.GetString(stored[..40]));
        Assert.Equal([0, 0], stored[40..]);                                              // bytes 40 and 41 of the 42 were not touched
        var (_, _, none) = Game([0x42, 0x00, 5], new SilentText());                      // a literal: no variable, nothing asked
        none.Run(1, 0, ScriptMachine.Gpl);
    }

    [Fact]
    public void AwardOpcodeGivesToOneActorTheWholePartyOrNobody()
    {
        var (world, _, machine) = Game([0x21, 0x00, 2, 0x00, 40,                         // Award 2, 40
                                        0x21, 0x7F, 0xFE, 0x00, 10,                      // Award 32766 (the party), 10
                                        0x21, 0x7F, 0xFF, 0x00, 99]);                    // Award 32767, 99: nobody
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.Equal([10u, 10u, 50u, 10u], Enumerable.Range(0, 4).Select(m => Experienced(world, m)));
    }
}
