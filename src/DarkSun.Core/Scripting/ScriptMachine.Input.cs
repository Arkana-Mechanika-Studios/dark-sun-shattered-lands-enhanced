namespace DarkSun.Core.Scripting;

public sealed partial class ScriptMachine
{
    /// <summary>The bytes ReadText copies from the typed line: a string variable holds 42, the original takes 40.</summary>
    private const int InputBytes = 0x28;

    /// <summary>
    /// ReadText variable: asks the player for a line and stores it, lower-cased, in the string variable. Nothing is asked
    /// when the operand is no variable (its result cell is the accumulator).
    /// </summary>
    // orig: ReadText exe 0xB17A matched (sub_15D7A): sub_7493D (ReadLineInto) with the cell and the limit 40
    // C: exactly 40 bytes are copied, so a line of 40 characters or more leaves the variable unterminated
    private void ReadText()
    {
        GetParams(1);
        if (_parameterCells[0] == ScriptCell.Accumulator)
        {
            return;
        }
        // orig: the cell pointer is read before the dialog (sub_7493D(ptr, 0x28)), so a script run during the dialog cannot redirect it
        ReadLineInto(_parameterCells[0], InputBytes);
    }

    /// <summary>Asks the player for a line and stores it, lower-cased, in a cell: a given number of bytes, no terminator added.</summary>
    /// <param name="cell">where the line goes</param>
    /// <param name="limit">how many bytes are stored (at most 80)</param>
    // orig: sub_7493D exe 0x6B5AD (matched, overlay 173): the dialog sub_74975 (TextWindow.ReadLine), _strlwr, then a memcpy of the limit (an unsigned
    // word capped at 80) bytes to the cell; ReadText and Setvar's string case call it
    // DIVERGENCE: the bytes after the typed line's terminator are the dialog buffer's stale ones in the original; they are zero here
    private void ReadLineInto(ScriptCell cell, int limit)
    {
        var line = new byte[Math.Min((int)(ushort)limit, NumberBytes + 1)];
        foreach (var (letter, at) in _text.ReadLine().Take(line.Length).Select((b, i) => (b, i)))
        {
            line[at] = letter is >= (byte)'A' and <= (byte)'Z' ? (byte)(letter + 32) : letter;
        }
        Memory.CopyBytes(cell, line);
    }
}
