namespace DarkSun.Core.Scripting;

/// <summary>
/// Reads a variable operand's index (one byte, or two big-endian bytes when the tag has 0x40) and resolves it: the
/// value and the cell a result would be written to.
/// </summary>
// orig: vm_resolve_variable exe 0xBEA6 matched; tests: ScriptEvaluatorTests
public static class VariableResolver
{
    public const int TwoByteIndex = 0x40;

    /// <param name="tag">the operand tag: kind, plus 0x40 when the index has two bytes</param>
    /// <returns>the value, and the result cell (null: unchanged, for kinds without storage)</returns>
    public static (int Value, ScriptCell? Cell) Resolve(IInstructionStream code, int tag, ScriptVariables variables, IScriptNames names)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(variables);
        ArgumentNullException.ThrowIfNull(names);
        int index = code.ReadByte();
        if ((tag & TwoByteIndex) != 0)
        {
            // C: the index is built in a signed 16-bit word
            index = (short)(index * 256 + code.ReadByte());
            tag &= 0x3F;
        }
        switch ((VariableKind)tag)
        {
            case VariableKind.GlobalFlag:
                return (Flag(variables.GlobalFlags, index), new ScriptCell(CellKind.GlobalFlagByte, index / 8));
            case VariableKind.LocalFlag:
                return (Flag(variables.LocalFlags, index), new ScriptCell(CellKind.LocalFlagByte, index / 8));
            case VariableKind.GlobalWord:
                return (Item(variables.GlobalWords, index), new ScriptCell(CellKind.GlobalWord, index));
            case VariableKind.LocalWord:
                return (Item(variables.LocalWords, index), new ScriptCell(CellKind.LocalWord, index));
            case VariableKind.GlobalLong:
                return (Item(variables.GlobalLongs, index), new ScriptCell(CellKind.GlobalLong, index));
            case VariableKind.LocalLong:
                return (Item(variables.LocalLongs, index), new ScriptCell(CellKind.LocalLong, index));
            case VariableKind.Name:
                if (index is >= ScriptNameSlot.First and <= ScriptNameSlot.Last)
                {
                    return (names.Read(index), new ScriptCell(CellKind.Name, index));
                }
                throw new ScriptFatalException($"Script name index {index} outside 0x20..0x2E (the original sets 9999, then stops).");
            case VariableKind.GlobalString:
                return (tag, new ScriptCell(CellKind.GlobalString, index));
            case VariableKind.LocalString:
                return (tag, new ScriptCell(CellKind.LocalString, index));
            default:
                // kinds without storage: the value is the tag itself and the result cell stays as it was
                return (tag, null);
        }
    }

    /// <summary>Bit n of a flag array (n is the bit index): byte n / 8, mask 1 &lt;&lt; (n % 8), read as 0 or 1.</summary>
    // orig: masks DS:00B0 (01 02 04 .. 80)
    // C: n / 8 and n % 8 are signed divisions; a negative n reads outside the array (here: a fatal error).
    private static int Flag(byte[] flags, int bitIndex) => bitIndex >= 0 && (Item(flags, bitIndex / 8) & (1 << (bitIndex % 8))) > 0 ? 1
        : bitIndex >= 0 ? 0 : throw Outside(bitIndex);

    // DIVERGENCE: the original does not bound indices and reads past the arrays; here that is a fatal error.
    private static int Item(byte[] array, int index) => (uint)index < (uint)array.Length ? array[index] : throw Outside(index);
    private static int Item(short[] array, int index) => (uint)index < (uint)array.Length ? array[index] : throw Outside(index);
    private static int Item(int[] array, int index) => (uint)index < (uint)array.Length ? array[index] : throw Outside(index);
    private static ScriptFatalException Outside(int index) => new($"Script variable index {index} outside its array.");
}
