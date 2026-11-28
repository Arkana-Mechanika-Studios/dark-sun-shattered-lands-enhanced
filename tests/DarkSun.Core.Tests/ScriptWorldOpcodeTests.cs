using System.Text;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.Tests;

/// <summary>
/// The handlers DamagePercent (0x0B, exe 0xA436), Damage (0x2D, 0xA448) with their shared body (0xA45A) and chooser (0xA536), Take (0x5C, 0xB5B9), Log (0x2C, 0xAA4D),
/// ReadBigNumber (0x3B, 0xAE88), ReadNumber (0x43, 0xB1B8), ReadMoney (0x44, 0xB1DD) and Setvar (0x0D, 0xBCE0), worked out by hand from the original's code
/// (no oracle capture holds them): scripts run on a world and a text window that record what they are asked.
/// </summary>
public sealed class ScriptWorldOpcodeTests
{
    private const int Party = 32766;

    // word 1 = the accumulator
    private static readonly byte[] KeepAccumulator = [0x16, 0x80, 0x87, 1];

    private sealed class OneChunk(byte[] code) : IScriptLibrary
    {
        public byte[]? Load(int chunk, int type) => type == ScriptMachine.Gpl && chunk == 1 ? code : null;
    }

    /// <summary>The typed lines come from a queue; asking past its end ends the script with <see cref="EndOfTyping"/>.</summary>
    private sealed class Typing : IScriptText
    {
        public Queue<byte[]> Lines { get; } = [];
        public void Print(ReadOnlySpan<byte> text, int mode) { }
        public void PrintValue(int value, int mode) { }
        public void NewLine() { }
        public void Continue() { }
        public int YesNo() => 0;
        public void ShowPicture(int picture) { }
        public void ClearPicture() { }
        public void MenuLine(int line, ReadOnlySpan<byte> text) { }
        public int MenuChoice() => 1;
        public byte[] ReadLine() => Lines.Count > 0 ? Lines.Dequeue() : throw new EndOfTyping();
    }

    private sealed class EndOfTyping : Exception;

    /// <summary>The objects that have an external id: handle and id pairs, in handle order.</summary>
    private sealed class Ids(params (int Handle, int Id)[] objects) : IScriptObjects
    {
        public int Find(int id) => throw new NotSupportedException();
        public int Read(int obj, ReadOnlySpan<byte> fields) => throw new NotSupportedException();
        public void Write(int obj, ReadOnlySpan<byte> fields, int value) => throw new NotSupportedException();
        public byte FieldType(int field) => throw new NotSupportedException();
        public int Search(ObjectSearchQuery query) => throw new NotSupportedException();
        public byte[] NameString(int obj) => throw new NotSupportedException();
        public byte[] InlineText(int address) => throw new NotSupportedException();

        public int NextWithExternalId(int start, int id)
        {
            var from = (ushort)start < 9999 ? start : 0;
            return objects.Where(o => o.Handle >= from && (short)o.Id == (short)id).Select(o => o.Handle).DefaultIfEmpty(9999).First();
        }
    }

    /// <summary>A world with a party of four (handles 10 to 13) that records the damage and take services.</summary>
    private sealed class World : IScriptWorld
    {
        public List<string> Calls { get; } = [];
        public Func<int, int> Taken { get; set; } = _ => 0;

        public int NextPartyMember(int previous) => previous == 9999 ? 10 : previous < 13 ? previous + 1 : 9999;

        public void Damage(int selector, int damage) => Calls.Add($"damage {selector} {damage}");

        public void PercentDamage(int selector, int percent) => Calls.Add($"pdamage {selector} {percent}");

        public int Take(int count, int item, int giver, int receiver)
        {
            Calls.Add($"take {count} {item} {giver} {receiver}");
            return Taken(giver);
        }

        public int Request(int kind, int target, int a, int b) => throw new NotSupportedException();
        public int GetRange(int source, int selector) => throw new NotSupportedException();
        public void BindEventTile(int selector) => throw new NotSupportedException();
        public void RegisterTrigger(TriggerList list, TriggerRegistration trigger) => throw new NotSupportedException();
        public void ClearVisibility(int selector) => throw new NotSupportedException();
        public void WriteOrderScript(OrderScriptPacket packet, OrderScriptMode mode, int extra, byte flags) => throw new NotSupportedException();
        public int Clone(int template, int count, int tileX, int tileY, int placementClass, int search) => throw new NotSupportedException();
        public void PassTime(int amount) => throw new NotSupportedException();
        public void IssueOrder(int selector, int kind, int first, int second) => throw new NotSupportedException();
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

    private static ScriptMachine Run(World world, Typing? text, IScriptObjects? objects, ScriptNameSlots? names, params byte[][] parts)
    {
        var machine = new ScriptMachine(new OneChunk([.. parts.SelectMany(p => p)]),
            new ScriptHost(names ?? new ScriptNameSlots(), objects ?? new Ids(), text ?? new Typing(), world, () => 0));
        machine.Run(1, 0, ScriptMachine.Gpl);
        return machine;
    }

    private static ScriptMachine Run(World world, params byte[][] parts) => Run(world, null, null, null, parts);

    private static byte[] Op(byte opcode, params int[] operands) => [opcode, .. operands.SelectMany(Literal)];

    // a 15-bit literal, high byte first
    private static byte[] Literal(int value) => [(byte)(value >> 8), (byte)value];

    private static Typing Lines(params string[] lines)
    {
        var text = new Typing();
        foreach (var line in lines)
        {
            text.Lines.Enqueue(Encoding.Latin1.GetBytes(line));
        }
        return text;
    }

    // ---- DamagePercent and Damage

    [Fact]
    public void PDamageHurtsTheOneObjectTheSelectorNamesWithThePercentageService()
    {
        var world = new World();
        Run(world, Op(0x0B, 5, 30));
        Assert.Equal(["pdamage 5 30"], world.Calls);
    }

    [Fact]
    public void DamageHurtsTheOneObjectWithTheFixedService()
    {
        var world = new World();
        Run(world, Op(0x2D, 5, 30));
        Assert.Equal(["damage 5 30"], world.Calls);
    }

    [Fact]
    public void ThePartySelectorHurtsEachMemberInTurn()
    {
        var world = new World();
        Run(world, Op(0x2D, Party, 7), Op(0x0B, Party, 9));
        Assert.Equal(["damage 10 7", "damage 11 7", "damage 12 7", "damage 13 7", "pdamage 10 9", "pdamage 11 9", "pdamage 12 9", "pdamage 13 9"], world.Calls);
    }

    [Fact]
    public void TheSelectorThatMeansNobodyHurtsNobody()
    {
        var world = new World();
        Run(world, Op(0x2D, 32767, 7), Op(0x0B, 32767, 7));
        Assert.Empty(world.Calls);
    }

    [Fact]
    public void ANegativeSelectorHurtsEveryObjectWithThatExternalId()
    {
        var world = new World();
        // 0x8F 0xFE is the byte constant -2; the objects 20 and 22 have the id -2, 21 has -3
        Run(world, null, new Ids((20, -2), (21, -3), (22, -2)), null, [0x2D, 0x8F, 0xFE, 0x00, 4], [0x0B, 0x8F, 0xFE, 0x00, 5]);
        Assert.Equal(["damage 20 4", "damage 22 4", "pdamage 20 5", "pdamage 22 5"], world.Calls);
    }

    [Fact]
    public void ANegativeSelectorWithNoObjectHurtsNobody()
    {
        var world = new World();
        Run(world, null, new Ids((20, -3)), null, [0x2D, 0x8F, 0xFE, 0x00, 4]);
        Assert.Empty(world.Calls);
    }

    [Fact]
    public void TheAmountIsTheSecondParametersLowWordAsASignedWord()
    {
        var world = new World();
        // 0x90 0xFF 0xFB is the word -5
        Run(world, [0x0B, 0x00, 5, 0x90, 0xFF, 0xFB]);
        Assert.Equal(["pdamage 5 -5"], world.Calls);
    }

    [Fact]
    public void TheSelectorsSignIsTheDwordsAndItsHandleTheLowWord()
    {
        var world = new World();
        // the word constant 0xFFFE sign-extends to the dword -2: an external id, not a handle
        Run(world, null, new Ids((30, -2)), null, [0x2D, 0x90, 0xFF, 0xFE, 0x00, 1]);
        Assert.Equal(["damage 30 1"], world.Calls);
    }

    // ---- Take

    [Fact]
    public void TakeAsksForTheCountOnceOfTheGiverAndKeepsTheAnswer()
    {
        var world = new World { Taken = _ => 3 };
        var machine = Run(world, Op(0x5C, 4, 9, 2, 5), KeepAccumulator);
        Assert.Equal(["take 4 9 2 5"], world.Calls);
        Assert.Equal(3, machine.Variables.GlobalWords[1]);
    }

    [Fact]
    public void TheAnswerIsASignExtendedWord()
    {
        var world = new World { Taken = _ => 0xFFFF };
        var machine = Run(world, Op(0x5C, 4, 9, 2, 5));
        Assert.Equal(-1, machine.Accumulator);
    }

    [Fact]
    public void ThePartyGivesInTurnUntilTheSumReachesTheCount()
    {
        var world = new World { Taken = _ => 2 };
        var machine = Run(world, Op(0x5C, 5, 9, Party, 7), KeepAccumulator);
        // each member is asked for the whole count; 2 + 2 + 2 is not below 5
        Assert.Equal(["take 5 9 10 7", "take 5 9 11 7", "take 5 9 12 7"], world.Calls);
        Assert.Equal(6, machine.Variables.GlobalWords[1]);
    }

    [Fact]
    public void ThePartyIsAskedOnlyWhileTheSumIsBelowTheCount()
    {
        var world = new World { Taken = _ => 0 };
        var machine = Run(world, Op(0x5C, 3, 9, Party, 7), KeepAccumulator);
        Assert.Equal(4, world.Calls.Count);
        Assert.Equal(0, machine.Variables.GlobalWords[1]);

        // a count that is not above 0 asks nobody, and the accumulator is cleared first
        world = new World { Taken = _ => 1 };
        machine = Run(world, Op(0x18, 8), Op(0x5C, 0, 9, Party, 7), KeepAccumulator);
        Assert.Empty(world.Calls);
        Assert.Equal(0, machine.Variables.GlobalWords[1]);
    }

    // ---- the input opcodes and Log

    [Fact]
    public void InputNumberStoresTheLowWordAndAsksEvenForTheAccumulator()
    {
        var world = new World();
        var machine = Run(world, Lines("70000", "9"), null, null, [0x43, 0x87, 4], [0x43, 0x00, 5]);
        Assert.Equal(unchecked((short)70000), machine.Variables.GlobalWords[4]);
        Assert.Equal(9, machine.Accumulator & 0xFFFF);
    }

    [Fact]
    public void InputBignumStoresALongAndAsksNothingForTheAccumulator()
    {
        var world = new World();
        var text = Lines("-70000");
        var machine = Run(world, text, null, null, [0x3B, 0x8A, 2], [0x3B, 0x00, 5]);
        Assert.Equal(-70000, machine.Variables.GlobalLongs[2]);
        Assert.Empty(text.Lines);                                         // the second operand is no variable: the dialog did not open
    }

    [Fact]
    public void InputMoneyAsksAgainWhileTheNumberIsAboveTheMoney()
    {
        var names = new ScriptNameSlots();
        names.Write(0x2A, 100);
        var text = Lines("500", "50");
        var machine = Run(new World(), text, null, names, [0x44, 0x87, 1]);
        Assert.Equal(50, machine.Variables.GlobalWords[1]);
        Assert.Empty(text.Lines);
    }

    [Fact]
    public void LogReadsItsTextIntoTheStringBufferAndShowsNothing()
    {
        var world = new World();
        var machine = Run(world, [0x2C, 0x05, .. Pack("Hi\u0003")]);
        Assert.Equal("Hi", Encoding.ASCII.GetString(machine.Memory.StringBuffer.AsSpan(0, 2)));
        Assert.Empty(world.Calls);
    }

    private static byte[] Pack(string text)
    {
        var bits = text.SelectMany(c => Enumerable.Range(0, 7).Select(b => ((c >> (6 - b)) & 1) != 0)).ToList();
        while (bits.Count % 8 != 0)
        {
            bits.Add(false);
        }
        return [.. bits.Chunk(8).Select(b => (byte)b.Aggregate(0, (v, bit) => (v << 1) | (bit ? 1 : 0)))];
    }

    // ---- Setvar: it asks again until the machine is stopped, which a typing window cannot do, so the end of the lines ends the test

    private static ScriptMachine Setvar(Typing text)
    {
        var machine = new ScriptMachine(new OneChunk([0x0D]), new ScriptHost(new ScriptNameSlots(), new Ids(), text, new World(), () => 0));
        Assert.Throws<EndOfTyping>(() => machine.Run(1, 0, ScriptMachine.Gpl));
        return machine;
    }

    [Fact]
    public void SetvarStoresAWordALongAFlagAndAString()
    {
        var machine = Setvar(Lines("1", "3", "77", "2", "1", "123456", "3", "9", "1", "4", "2", "Hello World!"));
        var v = machine.Variables;
        Assert.Equal(77, v.GlobalWords[3]);
        Assert.Equal(123456, v.GlobalLongs[1]);
        Assert.Equal(0x02, v.GlobalFlags[1]);                                                           // flag 9 is bit 1 of byte 1
        // ten bytes are copied, lower-cased, with no terminator
        Assert.Equal("hello worl", Encoding.ASCII.GetString(v.GlobalStrings.AsSpan(2 * ScriptVariables.StringSize, 10)));
        Assert.Equal(0, v.GlobalStrings[2 * ScriptVariables.StringSize + 10]);
    }

    [Fact]
    public void AFlagIsClearedByAZeroValueAndSetByAnyOther()
    {
        var machine = Setvar(Lines("3", "9", "5", "3", "10", "1", "3", "9", "0"));
        Assert.Equal(0x04, machine.Variables.GlobalFlags[1]);
    }

    [Fact]
    public void AKindOfZeroOrOutOfRangeStoresNothingAndAsksAgain()
    {
        // kind 0 reads no index; kind 5 and -1 read the index and take no value
        var machine = Setvar(Lines("0", "5", "3", "-1", "3", "1", "2", "8"));
        Assert.Equal(8, machine.Variables.GlobalWords[2]);
        Assert.All(machine.Variables.GlobalWords.Where((_, i) => i != 2), w => Assert.Equal(0, w));
    }

    [Fact]
    public void AnIndexBeforeTheArrayIsFatal()
    {
        var machine = new ScriptMachine(new OneChunk([0x0D]), new ScriptHost(new ScriptNameSlots(), new Ids(), Lines("1", "-1", "5"), new World(), () => 0));
        Assert.Throws<ScriptFatalException>(() => machine.Run(1, 0, ScriptMachine.Gpl));
    }
}
