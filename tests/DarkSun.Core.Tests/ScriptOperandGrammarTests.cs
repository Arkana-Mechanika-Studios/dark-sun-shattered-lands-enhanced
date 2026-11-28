using DarkSun.Core.Scripting;

namespace DarkSun.Core.Tests;

/// <summary>
/// The decoder (<see cref="ScriptDecoder"/>) keeps its own table of every opcode's operands; the machine reads them in each
/// handler. This test runs each handler on a stream of literal operands and checks that both consumed the same bytes.
/// </summary>
public sealed class ScriptOperandGrammarTests
{
    private const int LastOpcode = 0x80;

    /// <summary>The opcodes whose handler does not simply read its operands: they jump, stop, wait for input or read other layouts.</summary>
    private static readonly HashSet<ScriptOpcode> NotComparable =
    [
        ScriptOpcode.BranchTo, ScriptOpcode.CallLocal, ScriptOpcode.CallGlobal, ScriptOpcode.ReturnLocal, ScriptOpcode.ReturnGlobal,
        ScriptOpcode.ExitScript, ScriptOpcode.StartFight, ScriptOpcode.BeginIf, ScriptOpcode.BeginElse, ScriptOpcode.BeginWhile,
        ScriptOpcode.EndWhile, ScriptOpcode.CompareIf, ScriptOpcode.CompareOr, ScriptOpcode.ShowMenu,
    ];

    private static ScriptMachine MachineWith(byte[] chunk) =>
        new(new ScriptMachineTests.Library(chunk),
            new ScriptHost(new ScriptMachineTests.Names(), new ScriptMachineTests.Objects(), new ScriptMachineTests.TextWindow(),
                new ScriptMachineTests.World(), () => 0x4000));

    [Fact]
    public void TheDecoderReadsTheBytesEachHandlerReads()
    {
        var types = new byte[99];
        Array.Fill(types, (byte)0x11);
        var mismatches = new List<string>();
        var compared = 0;
        var skipped = new List<string>();
        for (var opcode = 0; opcode <= LastOpcode; opcode++)
        {
            if (NotComparable.Contains((ScriptOpcode)opcode) || ScriptOpcodes.Name((byte)opcode) == "Unassigned")
            {
                continue;
            }
            // operands: a run of the literal expression 1 (0x0001)
            var operands = new byte[40];
            for (var i = 1; i < operands.Length; i += 2)
            {
                operands[i] = 1;
            }
            var decoded = new ScriptDecoder(types).DecodeOne(new ScriptCode([(byte)opcode, .. operands]));
            var machine = MachineWith(operands);
            machine.SetContext(1, 0, ScriptMachine.Gpl);
            try
            {
                machine.RunForResult((byte)opcode);
            }
            catch (Exception e) when (e is ScriptFatalException or ScriptUnsupportedException or DivideByZeroException)
            {
                skipped.Add($"{ScriptOpcodes.Name((byte)opcode)} ({e.GetType().Name})");
                continue;
            }
            compared++;
            if (machine.Ip != decoded.Length - 1)
            {
                mismatches.Add($"{ScriptOpcodes.Name((byte)opcode)} 0x{opcode:X2}: handler read {machine.Ip}, decoder {decoded.Length - 1}");
            }
        }
        Assert.True(compared > 60, $"only {compared} opcodes were comparable; skipped: {string.Join(", ", skipped)}");
        Assert.Empty(mismatches);
    }
}
