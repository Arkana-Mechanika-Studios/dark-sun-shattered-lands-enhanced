namespace DarkSun.Core.Scripting;

/// <summary>One decoded script instruction.</summary>
/// <param name="Targets">the constant local jump and call targets it names (offsets in its chunk)</param>
/// <param name="GlobalCall">a CallGlobal's constant chunk and entry</param>
/// <param name="Texts">the texts of its string operands</param>
public sealed record ScriptInstruction(int Offset, int Length, byte Opcode, IReadOnlyList<int> Targets, (int Chunk, int Entry)? GlobalCall,
    IReadOnlyList<string> Texts);

/// <summary>
/// Decodes script chunks into instructions without running them: each opcode's operands as its handler reads them
/// (expressions, strings, destinations, and the special layouts of Search, SetRecordField and Menu).
/// </summary>
// orig: operand reads of the handlers in the opcode table DS:00C0 (traced from their code: vm_get_params counts,
// vm_eval, vm_read_string exe 0xC387, LoadCell's exe 0xCA67, SearchObjects exe 0xA0C8, SetRecordField exe 0xAF1E, Menu exe
// 0xCB5B, the trace prefix exe 0x98E4); tests: ScriptDecoderTests, ScriptLibraryTests
public sealed class ScriptDecoder
{
    private const string Search = "search";
    private const string Record = "record";
    private const string Menu = "menu";
    private const byte MenuEnd = 0x4A;
    private const byte SearchNext = 0x53;
    private const int Frames = 8;

    /// <summary>How a name string (string kind 1, an object's name at run time) appears in Texts.</summary>
    public const string NameText = "{name}";

    /// <summary>
    /// The operands of each opcode: E an expression, S a string, D a LoadCell destination; or a special layout.
    /// </summary>
    private static readonly string[] Layouts =
    [
        "", "EE", "E", "E", "E", "E", "E", "E", "E", "E", "EE", "EE", "E", "", "", "E",         // 00..0F
        "EEE", "EE", "E", "E", "EE", "", "ED", "E", "E", "", "EE", "EEEE", "EEEE", "E", "E", "E", // 10..1F
        "EE", "EE", "EEEE", "S", "E", "EEEEEE", "", "EE", "EES", "E", "", "", "S", "EE", "E", "EEE", // 20..2F
        "E", "", "EE", Search, "E", "", "E", "EE", "", "EEEE", "EE", "E", "EEE", "E", "E", "E",   // 30..3F
        Record, "E", "E", "E", "E", "E", "E", "", Menu, "EE", "", "EEE", "", "", "", "EE",        // 40..4F
        "EE", "", "E", "", "E", "", "", "", "EEE", "EEE", "EE", "EE", "EEEE", "E", "EEEEE", "E",  // 50..5F
        "", "", "E", "E", "E", "EEE", "EEE", "", "EEEEE", "EEEEE", "EEEEEEE", "EEEEEEE", "EEE", "EEE", "EEE", "EEE", // 60..6F
        "EEEE", "", "", "", "", "", "EE", "EE", "EE", "EE", "EE", "EE", "EE", "EE", "EE", "EE",   // 70..7F
        "EE",                                                                                    // 80
    ];

    private readonly byte[] _fieldTypes;

    /// <param name="fieldTypes">the object field type table (GPLX/1), which decides Search's operands</param>
    public ScriptDecoder(ReadOnlySpan<byte> fieldTypes) => _fieldTypes = fieldTypes.ToArray();

    /// <summary>Decodes a chunk from its start to its end, instruction after instruction.</summary>
    public IReadOnlyList<ScriptInstruction> Decode(ScriptCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        var instructions = new List<ScriptInstruction>();
        code.Ip = 0;
        while (code.Ip < code.Length)
        {
            var instruction = DecodeOne(code);
            if (code.Ip > code.Length)
            {
                throw new ScriptFatalException($"Instruction at {instruction.Offset} runs past the chunk's end.");
            }
            instructions.Add(instruction);
        }
        return instructions;
    }

    /// <summary>Decodes the instruction at the code's IP and moves past it.</summary>
    public ScriptInstruction DecodeOne(ScriptCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        var offset = code.Ip;
        var opcode = code.ReadByte();
        var found = new Found();
        var values = Operands(code, opcode, found);
        switch (opcode)
        {
            case (byte)ScriptOpcode.BranchTo or (byte)ScriptOpcode.CallLocal or (byte)ScriptOpcode.CompareOr or (byte)ScriptOpcode.BeginIf
                or (byte)ScriptOpcode.BeginElse or (byte)ScriptOpcode.BeginWhile or (byte)ScriptOpcode.EndWhile:  // the opcodes whose first operand is a local target
                Add(found.Targets, values[0]);
                break;
            case (byte)ScriptOpcode.CompareIf:                                       // its second operand is the next case
                Add(found.Targets, values[1]);
                break;
        }
        (int, int)? call = opcode == (byte)ScriptOpcode.CallGlobal && values[0] is { } entry && values[1] is { } chunk ? ((short)chunk, entry) : null;
        return new ScriptInstruction(offset, code.Ip - offset, opcode, found.Targets, call, found.Texts);
    }

    private static void Add(List<int> targets, int? value)
    {
        if (value is { } v)
        {
            targets.Add((ushort)v);
        }
    }

    /// <returns>the constant value of each expression operand (null when it is not a single literal)</returns>
    private List<int?> Operands(ScriptCode code, byte opcode, Found found)
    {
        var values = new List<int?>();
        // opcodes above the table run the default handler, which reads nothing
        var layout = opcode < Layouts.Length ? Layouts[opcode] : "";
        switch (layout)
        {
            case Search:
                SearchOperands(code, found);
                break;
            case Record:
                // a reference word of exactly 0x8000 reads nothing further
                if (code.Peek(0) * 256 + code.Peek(1) != 0x8000)
                {
                    ComplexReference(code);
                    Expression(code, found);
                }
                break;
            case Menu:
                MenuOperands(code, found);
                break;
            default:
                foreach (var kind in layout)
                {
                    switch (kind)
                    {
                        case 'E':
                            values.Add(Expression(code, found));
                            break;
                        case 'S':
                            String(code, found);
                            break;
                        default:
                            Destination(code);
                            break;
                    }
                }
                break;
        }
        return values;
    }

    /// <summary>An expression, as the evaluator reads it; its value when it is one literal.</summary>
    // orig: vm_eval exe 0xD15F matched
    private int? Expression(ScriptCode code, Found found)
    {
        var depth = 0;
        var tokens = 0;
        int? literal = null;
        while (true)
        {
            tokens++;
            var keepReading = false;
            int token = code.ReadByte();
            if (token < 0x80)
            {
                literal = (token << 8) + code.ReadByte();
            }
            else
            {
                var twoBytes = token < 0xD0 && (token & VariableResolver.TwoByteIndex) != 0;
                if (twoBytes)
                {
                    token -= VariableResolver.TwoByteIndex;
                }
                switch ((ExpressionToken)token)
                {
                    case ExpressionToken.Accumulator:
                        break;
                    case >= ExpressionToken.FirstVariable and <= ExpressionToken.LastVariable or ExpressionToken.VariableKind13 or ExpressionToken.VariableKind14:
                        code.Ip += twoBytes ? 2 : 1;
                        break;
                    case ExpressionToken.OpcodeResult:
                        Operands(code, code.ReadByte(), found);
                        break;
                    case ExpressionToken.LongLiteral:
                        literal = ((short)((IInstructionStream)code).ReadWordBe() << 16) + ((IInstructionStream)code).ReadWordBe();
                        break;
                    case ExpressionToken.ByteLiteral:
                        literal = (sbyte)code.ReadByte();
                        break;
                    case ExpressionToken.WordLiteral:
                        literal = (short)((IInstructionStream)code).ReadWordBe();
                        break;
                    case ExpressionToken.NegatedWord:
                        code.Ip += 2;
                        break;
                    case ExpressionToken.Complex:
                        ComplexReference(code);
                        break;
                    case ExpressionToken.InlineString:
                        String(code, found);
                        break;
                    case >= ExpressionToken.Add and <= ExpressionToken.BitClear:
                        keepReading = true;
                        break;
                    case ExpressionToken.OpenParen:
                        if (++depth >= Frames)
                        {
                            throw new ScriptFatalException("Script expression nests more than eight frames.");
                        }
                        keepReading = true;
                        break;
                    case ExpressionToken.CloseParen:
                        if (--depth < 0)
                        {
                            throw new ScriptFatalException("Script expression closes a frame it did not open.");
                        }
                        break;
                    default:
                        throw new ScriptFatalException($"Unknown script operand 0x{token:X2} at {code.Ip - 1}.");
                }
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
            return tokens == 1 ? literal : null;
        }
    }

    // orig: vm_read_string exe 0xC387
    private static void String(ScriptCode code, Found found)
    {
        Span<byte> scratch = stackalloc byte[ScriptMemory.StringBufferSize];
        switch ((StringOperandKind)code.Peek(0))
        {
            case StringOperandKind.ObjectName:
                code.Ip++;
                found.Texts.Add(NameText);
                return;
            case StringOperandKind.Bytes:
                code.Ip++;
                ScriptText.ReadBytes(code, scratch);
                break;
            case StringOperandKind.Packed:
                code.Ip++;
                ScriptText.Unpack(code, scratch);
                break;
            default:
                return;
        }
        found.Texts.Add(System.Text.Encoding.Latin1.GetString(scratch[..scratch.IndexOf((byte)0)]));
    }

    /// <summary>What an instruction's operands name: local targets and string texts, in reading order.</summary>
    private sealed class Found
    {
        public List<int> Targets { get; } = [];
        public List<string> Texts { get; } = [];
    }

    /// <summary>LoadCell's destination: a variable tag and index, or a complex reference.</summary>
    // orig: exe 0xCA67
    private static void Destination(ScriptCode code)
    {
        int tag = code.ReadByte() & 0x7F;
        var twoBytes = (tag & VariableResolver.TwoByteIndex) != 0;
        if (twoBytes)
        {
            tag -= VariableResolver.TwoByteIndex;
        }
        if (tag >= 0x10)
        {
            ComplexReference(code);
            return;
        }
        code.Ip += twoBytes ? 2 : 1;
    }

    // orig: exe 0xC79C
    private static void ComplexReference(ScriptCode code)
    {
        int word = ((IInstructionStream)code).ReadWordBe();
        if (word >= 0x8000 && (word & 0x7FFF) is not (0x25 or 0x26 or 0x27 or 0x28 or 0x2B or 0x2C))
        {
            return;
        }
        var fields = code.ReadByte();
        code.Ip += fields;
    }

    /// <summary>Search: an object, two bytes, then field tests (field, test, and for some tests a value), joined by 0x53.</summary>
    // orig: exe 0xA0C8 (a value follows tests 4..6 on fields of types 0x10, 0x12..0x14)
    private void SearchOperands(ScriptCode code, Found found)
    {
        Expression(code, found);
        code.Ip += 2;
        do
        {
            if (code.Peek(0) == SearchNext)
            {
                code.Ip++;
            }
            var field = code.ReadByte();
            var test = code.ReadByte();
            if (ScriptSearchSyntax.IsValueTest(test) && ScriptSearchSyntax.ReadsExpression(FieldType(field)))
            {
                Expression(code, found);
            }
        }
        while (code.Peek(0) == SearchNext);
    }

    // DIVERGENCE: the original reads the bytes after the 99-entry table for higher fields; here they are an error.
    private byte FieldType(int field) => field < _fieldTypes.Length ? _fieldTypes[field]
        : throw new ScriptFatalException($"Object field {field} is outside the field type table.");

    /// <summary>Menu: a title, then items (text, target, enabled) until a 0x4A byte, with trace opcodes between.</summary>
    // orig: exe 0xCB5B
    // DIVERGENCE: the original also stops after 25 enabled items, which depends on the values; decoding reads to 0x4A. Headless only: the runtime menu stops at 25
    // (ScriptMachine.Menu)
    private void MenuOperands(ScriptCode code, Found found)
    {
        TracePrefix(code, found);
        Expression(code, found);
        while (code.Peek(0) != MenuEnd)
        {
            TracePrefix(code, found);
            Expression(code, found);
            Add(found.Targets, Expression(code, found));
            Expression(code, found);
            TracePrefix(code, found);
        }
        code.Ip++;
    }

    // orig: vm_trace_prefix exe 0x98E4 matched
    private void TracePrefix(ScriptCode code, Found found)
    {
        while (code.Peek(0) is (byte)ScriptOpcode.TraceSource or (byte)ScriptOpcode.TraceVariable or (byte)ScriptOpcode.TraceLine or (byte)ScriptOpcode.TraceParams)
        {
            Operands(code, code.ReadByte(), found);
        }
    }
}
