namespace DarkSun.Core.Scripting;

/// <summary>What the evaluator needs from the machine: its accumulator, variables and names, and the operands that
/// reach back into it (an opcode run for its result, strings, complex accesses).</summary>
public interface IScriptEvaluation
{
    int Accumulator { get; }
    ScriptVariables Variables { get; }
    IScriptNames Names { get; }

    /// <summary>Operand 0x8C: save the parameters, run one opcode, restore them; its result is the accumulator.</summary>
    void RunForResult(byte opcode);

    /// <summary>Operand 0x92: read an inline string into the string buffer.</summary>
    void ReadString();

    /// <summary>Operand 0xB1: a structured (complex) access; a field of text also becomes the result cell.</summary>
    (int Value, ScriptCell? Cell) ReadComplex();
}

/// <summary>
/// The script expression evaluator: eight 32-bit frames, operators applied strictly left to right (no precedence
/// beyond parentheses), all arithmetic 32-bit signed with wrap-around. Returns the value and its result cell.
/// </summary>
// orig: vm_eval exe 0xD15F matched; tests: ScriptEvaluatorTests
public static class ExpressionEvaluator
{
    private const int Frames = 8;

    public static (int Value, ScriptCell Cell) Evaluate(IInstructionStream code, IScriptEvaluation machine)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(machine);
        var ops = new int[Frames];
        var values = new int[Frames];
        var depth = 0;
        var resultCell = ScriptCell.Accumulator;
        while (true)
        {
            var keepReading = false;
            var skipApply = false;
            var operand = 0;
            int token = code.ReadByte();
            if (token < 0x80)
            {
                operand = (token << 8) + code.ReadByte();               // a 15-bit literal, high byte first
            }
            else
            {
                var tag = 0;
                if (token < 0xD0 && (token & VariableResolver.TwoByteIndex) != 0)
                {
                    token -= VariableResolver.TwoByteIndex;
                    tag = VariableResolver.TwoByteIndex;
                }
                switch ((ExpressionToken)token)
                {
                    case ExpressionToken.Accumulator:
                        operand = machine.Accumulator;
                        break;
                    case >= ExpressionToken.FirstVariable and <= ExpressionToken.LastVariable or ExpressionToken.VariableKind13 or ExpressionToken.VariableKind14:
                        (operand, var cell) = VariableResolver.Resolve(code, tag + (token & 0x7F), machine.Variables, machine.Names);
                        resultCell = cell ?? resultCell;
                        break;
                    case ExpressionToken.OpcodeResult:
                        // the original saves the parameters, latches the opcode byte, runs it and restores them
                        machine.RunForResult(code.ReadByte());
                        operand = machine.Accumulator;
                        break;
                    case ExpressionToken.LongLiteral:
                        operand = ((short)code.ReadWordBe() << 16) + code.ReadWordBe();
                        break;
                    case ExpressionToken.ByteLiteral:
                        operand = (sbyte)code.ReadByte();
                        break;
                    case ExpressionToken.WordLiteral:
                        operand = (short)code.ReadWordBe();
                        break;
                    case ExpressionToken.NegatedWord:
                        operand = -(short)code.ReadWordBe();                // NAME(-N): an object id
                        break;
                    case ExpressionToken.Complex:
                        (operand, var field) = machine.ReadComplex();
                        resultCell = field ?? resultCell;
                        break;
                    case ExpressionToken.InlineString:
                        machine.ReadString();
                        operand = 0;
                        resultCell = new ScriptCell(CellKind.StringBuffer, 0);
                        break;
                    case >= ExpressionToken.Add and <= ExpressionToken.BitClear:
                        ops[depth] = token;
                        keepReading = true;
                        skipApply = true;
                        break;
                    case ExpressionToken.OpenParen:
                        if (++depth >= Frames)
                        {
                            throw new ScriptFatalException("Script expression nests more than eight frames.");
                        }
                        keepReading = true;
                        break;
                    case ExpressionToken.CloseParen:
                        operand = values[depth];
                        if (--depth < 0)
                        {
                            throw new ScriptFatalException("Script expression closes a frame it did not open.");
                        }
                        break;
                    default:
                        throw new ScriptFatalException($"Unknown script operand 0x{token:X2}.");
                }
            }
            if (!skipApply)
            {
                values[depth] = Apply(ops[depth], values[depth], operand);
                ops[depth] = 0;
            }
            if (keepReading)
            {
                continue;
            }
            int next = code.Peek(0);
            if ((next >= (int)ExpressionToken.Add && next <= (int)ExpressionToken.BitClear) || (depth > 0 && next == (int)ExpressionToken.CloseParen))
            {
                continue;
            }
            return (values[0], resultCell);
        }
    }

    private static int Apply(int op, int value, int operand) => (ExpressionToken)op switch
    {
        ExpressionToken.Add => unchecked(value + operand),
        ExpressionToken.Subtract => unchecked(value - operand),
        ExpressionToken.Multiply => unchecked(value * operand),
        // DIVERGENCE: dividing by zero faults the original program; here it is a fatal script error
        // UNCERTAIN: int.MinValue / -1 wraps here; the original's 32-bit division helper is not traced for that case
        ExpressionToken.Divide => operand != 0 ? (operand == -1 ? unchecked(-value) : value / operand) : throw new ScriptFatalException("Script divides by zero."),
        ExpressionToken.And => value != 0 && operand != 0 ? 1 : 0,
        ExpressionToken.Or => value != 0 || operand != 0 ? 1 : 0,
        ExpressionToken.Equal => value == operand ? 1 : 0,
        ExpressionToken.NotEqual => value != operand ? 1 : 0,
        ExpressionToken.Greater => value > operand ? 1 : 0,
        ExpressionToken.Less => value < operand ? 1 : 0,
        ExpressionToken.GreaterOrEqual => value >= operand ? 1 : 0,
        ExpressionToken.LessOrEqual => value <= operand ? 1 : 0,
        ExpressionToken.BitAnd => value & operand,
        ExpressionToken.BitOr => value | operand,
        ExpressionToken.BitClear => value & ~operand,
        _ => operand,
    };
}
