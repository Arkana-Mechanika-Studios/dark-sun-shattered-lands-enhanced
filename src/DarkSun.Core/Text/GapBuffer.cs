namespace DarkSun.Core.Text;

/// <summary>
/// The text editor's buffer: the characters before the cursor, a gap, and the characters after it, all in one array, so that typing at the cursor is a store into the
/// gap. Moving the cursor moves the gap through the text one character at a time.
/// </summary>
// orig: the editor control record of sub_3F7F2 exe 0x34BF2 (GapBuffer.Command): +0 the far text pointer, +4 the capacity, +6 the gap start, +8 the gap end
// (both inclusive), +10 and +12 two words only the reset clears, and the flags +14
// DIVERGENCE: the text pointer is the array; the original's null pointer (after the init command) is an empty array.
public sealed partial class GapBuffer(byte[] data)
{
    /// <summary>The text array: <see cref="First"/> characters, the gap, then the rest up to <see cref="Capacity"/>.</summary>
    // orig: far pointer +0 (the init command stores null)
    public byte[] Data { get; private set; } = data;

    /// <summary>The size of the text area; the gap and the text together fill it.</summary>
    // orig: word +4 (compared as an unsigned word)
    public ushort Capacity { get; set; } = (ushort)data.Length;

    /// <summary>The index of the first character of the gap: the number of characters before the cursor.</summary>
    // orig: word +6
    public short First { get; set; }

    /// <summary>The index of the last character of the gap.</summary>
    // orig: word +8
    public short Last { get; set; }

    /// <summary>A word of the record at +10; the reset command clears it and nothing in the ported code reads it.</summary>
    // orig: word +10
    // UNCERTAIN: the name and use; only the clears of the init and reset commands were traced.
    public short Word10 { get; set; }

    /// <summary>A word of the record at +12; as <see cref="Word10"/>.</summary>
    // orig: word +12
    public short Word12 { get; set; }

    /// <summary>The flag word: bit 1 (2) is set by the init command and by command 1, cleared by command 2; bit 2 (4) is set by command 9 and cleared by command 10.</summary>
    // orig: word +14
    // UNCERTAIN: what the bits mean; the editor widgets that read them are not ported.
    public ushort Flags { get; set; }

    /// <summary>
    /// Moves the gap through the text by a number of characters, a character at a time: right (a positive amount) copies the character after the gap into its first
    /// place, left copies the character before the gap into its last place. The move stops at the first step that would leave the text area.
    /// </summary>
    /// <param name="amount">the characters to move: positive right, negative left (a word)</param>
    // orig: sub_3F9E2 exe 0x34DE2 asm (the step is amount / abs(amount), by the Borland abs at 0000:02FD and idiv)
    // C: the amount and the step are 16-bit words, so -32768 has itself as its absolute value, steps by +1 and leaves 32767 after the step; the gap start may not go
    // below 0 and the gap end may not reach the capacity (an unsigned word compare of the wrapped sum); nothing is changed by a step that would leave the area.
    // DIVERGENCE: an index outside the array throws where the original reads and writes the memory around it.
    public void MoveGap(int amount)
    {
        var remaining = (short)amount;
        while (remaining != 0)
        {
            var magnitude = (short)(remaining < 0 ? -remaining : remaining);
            var step = (short)(remaining / magnitude);
            var first = First;
            var last = Last;
            if (first + step < 0 || (ushort)(last + step) >= Capacity)
            {
                return;
            }
            remaining = (short)(remaining - step);
            if (step > 0)
            {
                Data[first] = Data[last + 1];
            }
            else
            {
                Data[last] = Data[first - 1];
            }
            First = (short)(first + step);
            Last = (short)(last + step);
        }
    }
}
