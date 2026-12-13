using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// MatchText (opcode 0x5B, exe 0xB53C, sub_1613C) and the script session sub_73A18 (exe 0x6A688), worked out by hand from the original's code:
/// the accumulator cleared before the two parameters are read, the answer 1 only when the libc strstr finds the second text in the first, no
/// answer for a parameter that is the accumulator itself, and the session cell DS:15E4 that keeps whatever the first start answered.
/// </summary>
public sealed class ScriptTextOpcodeTests
{
    private sealed class Master(byte[] code) : IScriptLibrary
    {
        public int Runs { get; private set; }

        public byte[]? Load(int chunk, int type)
        {
            if (chunk == 99 && type == ScriptMachine.Mas)
            {
                Runs++;
                return code;
            }
            return null;
        }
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

    private static ScriptHost Host() => new(new ScriptNameSlots(), new UnportedScriptObjects(), new NoText(), new LoggedScriptWorld(_ => { }), () => 0);

    private static byte[] Pack(string text)
    {
        var bits = text.SelectMany(c => Enumerable.Range(0, 7).Select(b => ((c >> (6 - b)) & 1) != 0)).ToList();
        while (bits.Count % 8 != 0)
        {
            bits.Add(false);
        }
        return [.. bits.Chunk(8).Select(b => (byte)b.Aggregate(0, (v, bit) => (v << 1) | (bit ? 1 : 0)))];
    }

    // word 1 = the accumulator
    private static readonly byte[] KeepAccumulator = [0x16, 0x80, 0x87, 1];

    /// <summary>MatchText (global string 2) and a literal text; global string 2 holds the given text; the answer is kept in global word 1.</summary>
    private static int Match(string haystack, string needle, int accumulatorBefore = 7)
    {
        byte[] code = [0x18, 0x00, (byte)accumulatorBefore, 0x5B, 0x86, 2, 0x92, 0x05, .. Pack(needle + "\u0003"), .. KeepAccumulator];
        var machine = new ScriptMachine(new ScriptMachineTests.Library(code), Host());
        System.Text.Encoding.ASCII.GetBytes(haystack).CopyTo(machine.Variables.GlobalStrings, 2 * ScriptVariables.StringSize);
        machine.Run(1, 0, ScriptMachine.Gpl);
        return machine.Variables.GlobalWords[1];
    }

    [Theory]
    [InlineData("Tatooine desert", "desert", 1)]
    [InlineData("Tatooine desert", "Tatooine", 1)]
    [InlineData("Tatooine desert", "Desert", 0)]          // the comparison is by bytes, not by letters
    [InlineData("Tatooine desert", "deserts", 0)]
    [InlineData("Tatooine", "Tatooine desert", 0)]
    [InlineData("Tatooine", "", 1)]                       // strstr finds an empty text at the start
    [InlineData("", "", 1)]
    [InlineData("", "a", 0)]
    public void MatchStringIsOneWhenTheFirstTextHoldsTheSecond(string haystack, string needle, int expected) =>
        Assert.Equal(expected, Match(haystack, needle));

    [Fact]
    public void ThePreviousAccumulatorIsClearedBeforeTheAnswer() => Assert.Equal(0, Match("abc", "x", accumulatorBefore: 9));

    [Fact]
    public void AParameterThatIsAnExpressionWithNoVariableIsTheAccumulatorAndGivesNoAnswer()
    {
        // MatchText with two literals: both result cells are the accumulator's (the literal operands have no storage)
        byte[] code = [0x18, 0x00, 5, 0x5B, 0x00, 1, 0x00, 1, .. KeepAccumulator];
        var machine = new ScriptMachine(new ScriptMachineTests.Library(code), Host());
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.Equal(0, machine.Variables.GlobalWords[1]);

        // one parameter that is a variable and one that is not
        code = [0x18, 0x00, 5, 0x5B, 0x86, 2, 0x00, 1, .. KeepAccumulator];
        machine = new ScriptMachine(new ScriptMachineTests.Library(code), Host());
        machine.Run(1, 0, ScriptMachine.Gpl);
        Assert.Equal(0, machine.Variables.GlobalWords[1]);
    }

    // ---- the session ----

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScriptBoot, ScriptMachine> Machines = [];

    private static (ScriptBoot Boot, Master Library) Boot(byte[] master)
    {
        var library = new Master(master);
        var machine = new ScriptMachine(library, Host());
        var boot = new ScriptBoot(machine);
        Machines.Add(boot, machine);
        return (boot, library);
    }

    private static ScriptMachine Machine(ScriptBoot boot) => Machines.TryGetValue(boot, out var machine) ? machine : throw new InvalidOperationException();

    [Fact]
    public void TheSessionStartsTheMachineOnceAndAnswersItsGate()
    {
        var (boot, library) = Boot([0x16, 0x00, 7, 0x87, 5]);
        Assert.Equal(0, boot.SessionResult);
        Assert.Equal(ScriptBoot.Open, boot.Session());
        Assert.Equal(ScriptBoot.Open, boot.Session());
        Assert.Equal((1, 200, 10000), (library.Runs, boot.Triggers!.Pool.Length / TriggerTable.NodeSize, boot.ArenaSize));
    }

    [Fact]
    public void AFailedStartIsTriedAgainByTheNextSession()
    {
        // the master script writes global word 5, then ends on an unassigned opcode
        var (boot, _) = Boot([0x16, 0x00, 7, 0x87, 5, 0x26]);
        // the failed start answers 0 (differential script-input-v1), so the cell stays 0 and the next call starts again
        Assert.Equal(ScriptBoot.Stopped, boot.Session());
        Assert.Equal((0, 0), (boot.SessionResult, boot.Gate));
        var words = Machine(boot).Variables.GlobalWords;
        words[5] = 0;
        Assert.Equal(ScriptBoot.Stopped, boot.Session());
        Assert.Equal(7, words[5]);
    }

    [Fact]
    public void TheSessionIsZeroForAMachineThatWasStartedByHandBeforeItIsAsked()
    {
        var (boot, library) = Boot([0x16, 0x00, 7, 0x87, 5]);
        boot.Initialize(50, 1);
        // DS:15E4 is its own cell: the start's gate is 2, the cell is still 0, so the session start finds the gate open and answers it
        Assert.Equal(0, boot.SessionResult);
        Assert.Equal(ScriptBoot.Open, boot.Session());
        Assert.Equal((1, 50), (library.Runs, boot.Triggers!.Pool.Length / TriggerTable.NodeSize));
    }
}
