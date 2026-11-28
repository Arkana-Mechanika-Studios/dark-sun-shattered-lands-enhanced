using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace DarkSun.Core.Scripting;

/// <summary>How many bytes a handler reads or writes through a result cell.</summary>
public enum CellWidth
{
    Byte = 1,
    Word = 2,
    Long = 4,
}

/// <summary>
/// Everything a script result can be written to: the variables, the accumulator, the string buffer and the engine's
/// name slots. The original's result cell is a far pointer, so a handler's width decides how many bytes change,
/// whatever the variable's own size (a byte increment of a word changes its low byte only).
/// </summary>
// orig: result sinks VM 3781:00D4 (far pointers), accumulator VM 3781:031B, string buffer VM 3781:0251
public sealed class ScriptMemory(IScriptNames names, ScriptVariables variables)
{
    /// <summary>The string reader's buffer: up to 299 characters and a terminator.</summary>
    public const int StringBufferSize = 300;

    private readonly int[] _accumulator = new int[1];

    /// <summary>The global and local variables.</summary>
    public ScriptVariables Variables { get; } = variables ?? throw new ArgumentNullException(nameof(variables));
    /// <summary>The name slots.</summary>
    public IScriptNames Names { get; } = names;
    /// <summary>The string reader's buffer.</summary>
    public byte[] StringBuffer { get; } = new byte[StringBufferSize];

    /// <summary>Reads the text at an object field address (the object system's); without one, such text cannot be read.</summary>
    public Func<int, byte[]>? InlineText { get; set; }

    /// <summary>The bytes of an object's inline field from its address to the end of its pool (the object system's); without one, they cannot be reached.</summary>
    public Func<int, Memory<byte>>? InlineMemory { get; set; }

    public int Accumulator
    {
        get => _accumulator[0];
        set => _accumulator[0] = value;
    }

    /// <summary>Set when a script stores to a local; while set, loading another chunk clears the locals.</summary>
    // orig: VM_STORAGE_DIRTY 377C:0000 (never reset once set)
    public bool LocalsChanged { get; set; }

    /// <summary>The bytes at a cell, zero-extended to 32 bits for bytes and words (the handlers' movzx).</summary>
    public int Read(ScriptCell cell, CellWidth width)
    {
        if (cell.Kind == CellKind.Name)
        {
            return Names.Read(cell.Index) & Mask(NameWidth(cell.Index, width));
        }
        var bytes = Bytes(cell, width);
        return width switch
        {
            CellWidth.Byte => bytes[0],
            CellWidth.Word => BinaryPrimitives.ReadUInt16LittleEndian(bytes),
            _ => BinaryPrimitives.ReadInt32LittleEndian(bytes),
        };
    }

    /// <summary>Writes the low bytes of a value to a cell.</summary>
    public void Write(ScriptCell cell, CellWidth width, int value)
    {
        if (cell.Kind == CellKind.Name)
        {
            var mask = Mask(NameWidth(cell.Index, width));
            var merged = (Names.Read(cell.Index) & ~mask) | (value & mask);
            Names.Write(cell.Index, ScriptNameSlot.IsLong(cell.Index) ? merged : (short)merged);
            return;
        }
        var bytes = Bytes(cell, width);
        switch (width)
        {
            case CellWidth.Byte:
                bytes[0] = (byte)value;
                break;
            case CellWidth.Word:
                BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)value);
                break;
            default:
                BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
                break;
        }
    }

    /// <summary>The zero-terminated text at a cell.</summary>
    // DIVERGENCE: without a terminator the original reads on past the cell's storage; here the text ends there.
    public ReadOnlySpan<byte> Text(ScriptCell cell)
    {
        if (cell.Kind == CellKind.Name)
        {
            // orig: a name slot is a far pointer to an engine cell (VM_NAMES, resolve_variable exe 0xBEA6), so its text is the cell's bytes
            // DIVERGENCE: the cells are scattered engine variables; the original reads on into whatever follows the cell when it holds no
            // zero byte, here the text ends with the cell's own bytes (2, or 4 for slots 0x29 and 0x2A)
            var cellBytes = NameBytes(cell.Index);
            var zero = cellBytes.AsSpan().IndexOf((byte)0);
            return zero < 0 ? cellBytes : cellBytes.AsSpan(0, zero);
        }
        if (cell.Kind == CellKind.ObjectText)
        {
            return (InlineText ?? throw new ScriptUnsupportedException("The object system's inline text is not available."))(cell.Index);
        }
        var storage = Storage(cell.Kind);
        var offset = Offset(cell);
        if (offset < 0 || offset >= storage.Length)
        {
            throw Outside(cell.Index);
        }
        var text = storage[offset..];
        var end = text.IndexOf((byte)0);
        return end < 0 ? text : text[..end];
    }

    /// <summary>Copies the zero-terminated text at one cell to another, terminator included (strcpy).</summary>
    // DIVERGENCE: the original copies without a bound; a text that does not fit its destination's storage is a fatal
    // error here.
    public void CopyText(ScriptCell destination, ScriptCell source)
    {
        var text = Text(source).ToArray();
        var withTerminator = new byte[text.Length + 1];
        text.CopyTo(withTerminator, 0);
        Store(destination, withTerminator);
    }

    /// <summary>Copies bytes to a cell's storage as they are, with no terminator added (memcpy).</summary>
    // DIVERGENCE: the original copies without a bound; bytes that do not fit the cell's storage are a fatal error here
    public void CopyBytes(ScriptCell destination, ReadOnlySpan<byte> bytes) => Store(destination, bytes);

    /// <summary>Copies bytes to the start of a cell's storage: a name slot's engine cell, an object's inline field, or a variable.</summary>
    private void Store(ScriptCell destination, ReadOnlySpan<byte> bytes)
    {
        if (destination.Kind == CellKind.Name)
        {
            // orig: the copy goes through the slot's far pointer into the engine cell
            // DIVERGENCE: bytes that do not fit the cell (2, or 4 for slots 0x29 and 0x2A) would overwrite the engine variables
            // that follow it, which this model does not hold; they are a fatal error here. The bytes the copy leaves alone keep their value.
            var cellBytes = NameBytes(destination.Index);
            if (bytes.Length > cellBytes.Length)
            {
                throw Outside(destination.Index);
            }
            bytes.CopyTo(cellBytes);
            var value = cellBytes.Length == 4 ? BinaryPrimitives.ReadInt32LittleEndian(cellBytes) : BinaryPrimitives.ReadInt16LittleEndian(cellBytes);
            Names.Write(destination.Index, value);
            return;
        }
        // DIVERGENCE: the original copies without a bound; bytes that do not fit the destination's storage are a fatal error here
        // (an object's inline field may run on through its pool, whose neighbouring records the original would overwrite alike)
        var storage = destination.Kind == CellKind.ObjectText ? InlineSpan(destination.Index) : Storage(destination.Kind);
        var offset = destination.Kind == CellKind.ObjectText ? 0 : Offset(destination);
        if (offset < 0 || offset + bytes.Length > storage.Length)
        {
            throw Outside(destination.Index);
        }
        bytes.CopyTo(storage[offset..]);
    }

    private Span<byte> InlineSpan(int address) =>
        (InlineMemory ?? throw new ScriptUnsupportedException("The object system's inline fields are not available."))(address).Span;

    /// <summary>The bytes of a name slot's engine cell, low byte first.</summary>
    private byte[] NameBytes(int slot)
    {
        if (slot is < ScriptNameSlot.First or > ScriptNameSlot.Last)
        {
            throw new ScriptFatalException($"Script name slot {slot} is outside 0x20..0x2E.");
        }
        var value = Names.Read(slot);
        return ScriptNameSlot.IsLong(slot) ? BitConverter.GetBytes(value) : BitConverter.GetBytes((short)value);
    }

    /// <summary>
    /// Stores a value in a variable by kind and index (LoadCell's destination): words and longs take the value,
    /// flags are set when it is nonzero and cleared when zero. Strings, names and the other kinds are left as they are.
    /// </summary>
    /// <param name="index">the operand's index, an unsigned 16-bit word</param>
    // orig: exe 0xC246 (jump table for kinds 2..14); masks DS:00B0 (set) and DS:00B8 (clear)
    public void Store(int kind, int index, int value)
    {
        var v = Variables;
        switch ((VariableKind)kind)
        {
            case VariableKind.GlobalLong:
                Write(new ScriptCell(CellKind.GlobalLong, index), CellWidth.Long, value);
                break;
            case VariableKind.LocalLong:
                Write(new ScriptCell(CellKind.LocalLong, index), CellWidth.Long, value);
                LocalsChanged = true;
                break;
            case VariableKind.GlobalWord:
                Write(new ScriptCell(CellKind.GlobalWord, index), CellWidth.Word, value);
                break;
            case VariableKind.LocalWord:
                Write(new ScriptCell(CellKind.LocalWord, index), CellWidth.Word, value);
                LocalsChanged = true;
                break;
            case VariableKind.GlobalFlag:
                SetFlag(v.GlobalFlags, index, value != 0);
                break;
            case VariableKind.LocalFlag:
                SetFlag(v.LocalFlags, index, value != 0);
                LocalsChanged = true;
                break;
        }
    }

    /// <summary>Clears the locals before another chunk runs, if a script has stored to them.</summary>
    // orig: vm_clear_storage exe 0xD0BE matched
    public void ClearLocals()
    {
        if (!LocalsChanged)
        {
            return;
        }
        var v = Variables;
        Array.Clear(v.LocalFlags);
        Array.Clear(v.LocalWords);
        Array.Clear(v.LocalLongs);
        Array.Clear(v.LocalStrings);
    }

    private static void SetFlag(byte[] flags, int n, bool on)
    {
        var at = n >> 3;
        if (at >= flags.Length)
        {
            throw Outside(n);
        }
        var bit = (byte)(1 << (n & 7));
        flags[at] = on ? (byte)(flags[at] | bit) : (byte)(flags[at] & ~bit);
    }

    private Span<byte> Bytes(ScriptCell cell, CellWidth width)
    {
        // orig: an inline field's cell is the far address the field read returned
        var storage = cell.Kind == CellKind.ObjectText ? InlineSpan(cell.Index) : Storage(cell.Kind);
        var offset = cell.Kind == CellKind.ObjectText ? 0 : Offset(cell);
        // DIVERGENCE: the original writes through the pointer into whatever follows the cell; here a width that
        // reaches past its storage is a fatal error.
        return offset >= 0 && offset + (int)width <= storage.Length ? storage.Slice(offset, (int)width) : throw Outside(cell.Index);
    }

    private static int Offset(ScriptCell cell) => cell.Index * cell.Kind switch
    {
        CellKind.GlobalWord or CellKind.LocalWord => 2,
        CellKind.GlobalLong or CellKind.LocalLong => 4,
        CellKind.GlobalString or CellKind.LocalString => ScriptVariables.StringSize,
        _ => 1,
    };

    private Span<byte> Storage(CellKind kind)
    {
        var v = Variables;
        return kind switch
        {
            CellKind.Accumulator => MemoryMarshal.AsBytes(_accumulator.AsSpan()),
            CellKind.GlobalFlagByte => v.GlobalFlags,
            CellKind.LocalFlagByte => v.LocalFlags,
            CellKind.GlobalWord => MemoryMarshal.AsBytes(v.GlobalWords.AsSpan()),
            CellKind.LocalWord => MemoryMarshal.AsBytes(v.LocalWords.AsSpan()),
            CellKind.GlobalLong => MemoryMarshal.AsBytes(v.GlobalLongs.AsSpan()),
            CellKind.LocalLong => MemoryMarshal.AsBytes(v.LocalLongs.AsSpan()),
            CellKind.GlobalString => v.GlobalStrings,
            CellKind.LocalString => v.LocalStrings,
            _ => StringBuffer,
        };
    }

    private static CellWidth NameWidth(int slot, CellWidth width) =>
        (int)width <= (ScriptNameSlot.IsLong(slot) ? 4 : 2) ? width : throw Outside(slot);

    private static int Mask(CellWidth width) => width switch
    {
        CellWidth.Byte => 0xFF,
        CellWidth.Word => 0xFFFF,
        _ => -1,
    };

    private static ScriptFatalException Outside(int i) => new($"Script cell {i} written past its storage.");
}
