namespace DarkSun.Core.Scripting;

/// <summary>The kinds of place a script value can be written to (the original's result sinks are far pointers to these cells).</summary>
public enum CellKind : byte
{
    Accumulator,
    GlobalFlagByte,
    LocalFlagByte,
    GlobalWord,
    LocalWord,
    GlobalLong,
    LocalLong,
    Name,
    GlobalString,
    LocalString,
    StringBuffer,

    /// <summary>The text of an object's inline field; the index is the field's address (<see cref="Objects.ObjectStore.InlineAddress"/>).</summary>
    ObjectText,
}

/// <summary>A script cell, the place a value is read from or written to: a cell kind and its index (flag byte index for flags, name slot for names).</summary>
public readonly record struct ScriptCell(CellKind Kind, int Index)
{
    public static readonly ScriptCell Accumulator = new(CellKind.Accumulator, 0);
}

/// <summary>
/// The script's name slots 0x20..0x2E: engine cells the scripts read and write (mode, position, region, the current
/// object registers, the time counter, the party's money). Slots 0x29 and 0x2A are 32-bit, the others 16-bit.
/// </summary>
public interface IScriptNames
{
    int Read(int slot);

    void Write(int slot, int value);
}

/// <summary>A script stopped by a condition the original treats as fatal (it ends the program).</summary>
public sealed class ScriptFatalException(string message) : Exception(message);

/// <summary>A script reached a part of the engine the rewrite does not have yet (a world opcode, strings).</summary>
public sealed class ScriptUnsupportedException(string message) : Exception(message);

/// <summary>A script ran past the instruction limit its host set (<see cref="ScriptMachine.InstructionLimit"/>).</summary>
public sealed class ScriptLimitException(string message) : Exception(message);
