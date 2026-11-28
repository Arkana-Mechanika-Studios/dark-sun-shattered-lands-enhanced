namespace DarkSun.Core.Text;

/// <summary>The commands of the text editor dispatcher (the second argument of sub_3F7F2).</summary>
// orig: the jump table of sub_3F7F2 exe 0x34BF2 (16 entries; commands 3 and 7 and everything above 15 go straight to the return)
public enum GapOperation : ushort
{
    /// <summary>Stores the payload's low byte at the gap start and moves the gap start on, unless the gap is empty.</summary>
    Insert = 0,

    /// <summary>Sets flag bit 1 (value 2).</summary>
    SetFlag2 = 1,

    /// <summary>Clears flag bit 1 (value 2).</summary>
    ClearFlag2 = 2,

    /// <summary>Empties the record (no text, capacity 0, flags 2) and then resets it.</summary>
    Initialise = 4,

    /// <summary>Copies the text, without the gap, into a bounded buffer and ends it with a NUL.</summary>
    CopyOut = 5,

    /// <summary>Loads text into the buffer and puts the gap at the start.</summary>
    Load = 6,

    /// <summary>Makes the gap the whole area: first 0, last capacity - 1, the two spare words 0.</summary>
    Reset = 8,

    /// <summary>Sets flag bit 2 (value 4).</summary>
    SetFlag4 = 9,

    /// <summary>Clears flag bit 2 (value 4).</summary>
    ClearFlag4 = 10,

    /// <summary>Moves the gap one character left.</summary>
    GapLeft = 11,

    /// <summary>Moves the gap one character right.</summary>
    GapRight = 12,

    /// <summary>Moves the gap end up by one, when it stays below the capacity.</summary>
    GrowGapEnd = 13,

    /// <summary>Moves the gap start down by one, when it stays at or above 0.</summary>
    GrowGapStart = 14,

    /// <summary>Moves the gap to the character position in the payload.</summary>
    MoveTo = 15,
}

/// <summary>
/// The transfer record the copy-out and load commands take: a start word, a length word and a byte buffer (the payload of those commands points to it).
/// </summary>
// orig: the record at the payload of sub_3F7F2 operations 5 and 6: +0 start, +2 length, +4 the far buffer
public sealed class GapTransfer(ushort start, ushort length, byte[] data)
{
    /// <summary>The copy-out skips this many characters of the text first; the load does not read it.</summary>
    // orig: word +0
    public ushort Start { get; set; } = start;

    /// <summary>The copy-out writes at most this many characters (and a NUL after them); the load takes this many characters.</summary>
    // orig: word +2
    public ushort Length { get; set; } = length;

    /// <summary>The buffer the copy-out writes and the load reads.</summary>
    // orig: far pointer +4
    public byte[] Data { get; } = data;
}

public sealed partial class GapBuffer
{
    /// <summary>
    /// The editor dispatcher: one command on the buffer record. 0 inserts a character, 1 and 2 set and clear flag bit 1, 4 initialises the record and 8 resets it, 5 copies
    /// the text out without the gap into a bounded buffer, 6 loads text and puts the gap at the start, 9 and 10 set and clear flag bit 2, 11 and 12 move the gap one
    /// character, 13 and 14 move its end up or its start down, 15 moves the gap to a position. Any other command does nothing.
    /// </summary>
    /// <param name="operation">the command (a word)</param>
    /// <param name="value">the payload of the insert (its low byte is the character) and move-to commands (its low word is the position)</param>
    /// <param name="transfer">the record of the copy-out and load commands</param>
    /// <returns>0, always</returns>
    // orig: sub_3F7F2 exe 0x34BF2 asm (the jump table after the code gives the command of each block; the editor routine of the text-entry widgets sub_3CA96, sub_3D23F, sub_3D406 and sub_3D6AB)
    // C: the insert is refused when the gap size (the unsigned word last - first) is 0; command 13 compares the grown end with the capacity as unsigned words and
    // command 14 tests first - 1 as signed; the copy-out walks the text before the gap and then the text after it, in signed index steps that the unsigned capacity bounds;
    // the load copies the smaller of the length and the capacity but stores the whole length as the gap start, then moves the gap down by the capacity. Command 4 clears
    // the pointer and the capacity and falls into the reset, so its flag word is 2 whatever it was.
    // DIVERGENCE: the copy-out and load need the transfer's buffer to hold what the original writes or reads (the copy-out a NUL after the text); a smaller one throws where the
    // original overwrites or reads the memory next to it. A load longer than the capacity throws in the gap move where the original reads beyond the buffer.
    // UNVERIFIED: no original case; ported from the symbolic assembly and checked against the behaviour-checked functional C of the unpublished byte-exact C reconstruction.
    public int Command(int operation, int value = 0, GapTransfer? transfer = null)
    {
        switch ((ushort)operation)
        {
            case (ushort)GapOperation.Initialise:
                Data = [];
                Capacity = 0;
                Flags = 2;
                Reset();
                break;
            case (ushort)GapOperation.Reset:
                Reset();
                break;
            case (ushort)GapOperation.SetFlag4:
                Flags |= 4;
                break;
            case (ushort)GapOperation.ClearFlag4:
                Flags = (ushort)(Flags & ~4);
                break;
            case (ushort)GapOperation.SetFlag2:
                Flags |= 2;
                break;
            case (ushort)GapOperation.ClearFlag2:
                Flags = (ushort)(Flags & ~2);
                break;
            case (ushort)GapOperation.Insert:
                if ((ushort)(Last - First) != 0)
                {
                    Data[First] = (byte)value;
                    First++;
                }
                break;
            case (ushort)GapOperation.GapLeft:
                MoveGap(-1);
                break;
            case (ushort)GapOperation.GapRight:
                MoveGap(1);
                break;
            case (ushort)GapOperation.GrowGapEnd:
                if ((ushort)(Last + 1) < Capacity)
                {
                    Last++;
                }
                break;
            case (ushort)GapOperation.GrowGapStart:
                if ((short)(First - 1) >= 0)
                {
                    First--;
                }
                break;
            case (ushort)GapOperation.CopyOut:
                CopyOut(transfer ?? throw new ArgumentNullException(nameof(transfer)));
                break;
            case (ushort)GapOperation.Load:
                Load(transfer ?? throw new ArgumentNullException(nameof(transfer)));
                break;
            case (ushort)GapOperation.MoveTo:
                MoveGap((short)(value - First));
                break;
        }
        return 0;
    }

    // the reset block (also the tail of the init command): the gap is the whole area
    private void Reset()
    {
        First = 0;
        Word10 = 0;
        Word12 = 0;
        Last = (short)(Capacity - 1);
    }

    // the text before the gap, then the text after it, from the transfer's start position on, at most Length characters, then a NUL
    private void CopyOut(GapTransfer transfer)
    {
        ushort output = 0, seen = 0;
        short index, from = 0, bound = First;
        do
        {
            for (index = from; index < bound; index++)
            {
                if (transfer.Start <= seen && output < transfer.Length)
                {
                    transfer.Data[output] = Data[index];
                    output++;
                }
                seen++;
            }
            from = (short)(Last + 1);
            bound = (short)Capacity;
        }
        while (Capacity > (ushort)index);
        transfer.Data[output] = 0;
    }

    private void Load(GapTransfer transfer)
    {
        Array.Copy(transfer.Data, Data, Math.Min(transfer.Length, (int)Capacity));
        First = (short)transfer.Length;
        Last = (short)(Capacity - 1);
        MoveGap(-Capacity);
    }
}
