using DarkSun.Core.Scripting;

namespace DarkSun.Core.Tests;

public sealed class ScriptEvaluatorTests
{
    private sealed class Machine : IScriptEvaluation, IScriptNames
    {
        public int Accumulator { get; set; }
        public ScriptVariables Variables { get; } = new();
        public IScriptNames Names => this;
        public List<byte> Ran { get; } = [];
        public int Read(int slot) => slot * 1000;
        public void Write(int slot, int value) { }
        public void RunForResult(byte opcode)
        {
            Ran.Add(opcode);
            Accumulator = 77;
        }
        public void ReadString() { }
        public (int Value, ScriptCell? Cell) ReadComplex() => (0, null);
    }

    private static (int Value, ScriptCell Cell) Eval(Machine m, params byte[] bytes) =>
        ExpressionEvaluator.Evaluate(new ScriptCode(bytes), m);

    [Fact]
    public void LiteralsReadInEachEncoding()
    {
        var m = new Machine();
        Assert.Equal(0x0102, Eval(m, 0x01, 0x02).Value);                     // high byte first
        Assert.Equal(-1, Eval(m, 0x8F, 0xFF).Value);                         // signed byte
        Assert.Equal(-2, Eval(m, 0x90, 0xFF, 0xFE).Value);                   // signed big-endian word
        Assert.Equal(-5, Eval(m, 0x91, 0x00, 0x05).Value);                   // NAME(-N)
        Assert.Equal(unchecked((int)0xFFFE0001), Eval(m, 0x8B, 0xFF, 0xFE, 0x00, 0x01).Value);
    }

    [Fact]
    public void OperatorsApplyLeftToRightAndParenthesesNest()
    {
        var m = new Machine();
        Assert.Equal(20, Eval(m, 0x00, 2, 0xD1, 0x00, 3, 0xD3, 0x00, 4).Value);                   // (2 + 3) * 4
        Assert.Equal(14, Eval(m, 0x00, 2, 0xD3, 0xE2, 0x00, 3, 0xD1, 0x00, 4, 0xE1).Value);       // 2 * (3 + 4)
        Assert.Equal(1, Eval(m, 0x00, 5, 0xD9, 0x00, 3).Value);                                   // 5 > 3
        Assert.Equal(0b0100, Eval(m, 0x00, 0b0110, 0xDF, 0x00, 0b0010).Value);                    // and-not
        Assert.Equal(-3, Eval(m, 0x8F, 0xF9, 0xD4, 0x00, 2).Value);                               // -7 / 2 toward zero
    }

    [Fact]
    public void TheExpressionEndsAtTheFirstNonOperator()
    {
        var m = new Machine();
        var code = new ScriptCode([0x00, 2, 0x12, 0x00]);
        Assert.Equal(2, ExpressionEvaluator.Evaluate(code, m).Value);
        Assert.Equal(2, code.Ip);                                                                  // the next opcode is not consumed
    }

    [Fact]
    public void VariablesResolveTheirValueAndCell()
    {
        var m = new Machine();
        m.Variables.GlobalWords[5] = 7;
        m.Variables.GlobalFlags[1] = 0b10;                                                       // flag 9
        Assert.Equal((7, new ScriptCell(CellKind.GlobalWord, 5)), Eval(m, 0x87, 5));
        Assert.Equal((7, new ScriptCell(CellKind.GlobalWord, 5)), Eval(m, 0xC7, 0x00, 5));      // two-byte index
        Assert.Equal((1, new ScriptCell(CellKind.GlobalFlagByte, 1)), Eval(m, 0x8D, 9));
        Assert.Equal(0, Eval(m, 0x8D, 8).Value);
        Assert.Equal((0x29 * 1000, new ScriptCell(CellKind.Name, 0x29)), Eval(m, 0x89, 0x29));
        Assert.Equal((3, ScriptCell.Accumulator), Eval(m, 0x83, 0));                            // no storage: the tag, cell unchanged
    }

    [Fact]
    public void AnOpcodeCanRunForItsResult()
    {
        var m = new Machine();
        Assert.Equal(78, Eval(m, 0x8C, 0x18, 0xD1, 0x00, 1).Value);
        Assert.Equal([0x18], m.Ran);
    }

    [Fact]
    public void FatalConditionsStopTheScript()
    {
        var m = new Machine();
        Assert.Throws<ScriptFatalException>(() => Eval(m, 0x00, 1, 0xD4, 0x00, 0));                       // divide by zero
        Assert.Throws<ScriptFatalException>(() => Eval(m, 0x89, 0x10));                                     // name outside 0x20..0x2E
        Assert.Throws<ScriptFatalException>(() => Eval(m, [.. Enumerable.Repeat((byte)0xE2, 8), 0x00, 1]));  // nine frames
        Assert.Throws<ScriptFatalException>(() => Eval(m, 0x87, 250));                                      // past the words
    }

    [Fact]
    public void ChunksEndWithExitGpl()
    {
        var code = new ScriptCode([0x18]);
        Assert.Equal(0x18, code.ReadByte());
        Assert.Equal(ScriptCode.ExitScript, code.ReadByte());
        Assert.Throws<ScriptFatalException>(() => code.ReadByte());
    }
}
