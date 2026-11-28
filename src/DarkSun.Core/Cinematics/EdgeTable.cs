namespace DarkSun.Core.Cinematics;

/// <summary>
/// A transition's per-scanline edge table: for each of the 200 screen rows the left and the right edge of the area the effect has uncovered, as two
/// signed 16-bit words, -1 where the row has none yet.
/// </summary>
// orig: a block of 200 four-byte entries (800 bytes), filled with 0xFF bytes by the transition's setup, written by the edge builders and read by the
// copy routines through far pointers (the row's left word at +0, its right word at +2); tests: TransitionTests
public sealed class EdgeTable
{
    /// <summary>The screen rows.</summary>
    public const int Rows = 200;

    // DIVERGENCE: one row more than the original's block. The edge builders clamp a row to 0..200 in places, so the original can write the four bytes past
    // its block (its allocator's guard byte and the heap after it); here that row exists. A row index outside the table reads -1 and ignores writes
    // (the original reads and writes the heap there).
    private readonly short[] _left;
    private readonly short[] _right;

    /// <summary>A table with every edge not set.</summary>
    public EdgeTable()
        : this(Rows)
    {
    }

    /// <summary>A table of a given number of rows (the band effects size theirs by their operand), with every edge not set.</summary>
    /// <param name="rows">the number of rows; the table holds one more, for the reason above</param>
    public EdgeTable(int rows)
    {
        _left = new short[rows + 1];
        _right = new short[rows + 1];
        Array.Fill(_left, ScreenRect.Unset);
        Array.Fill(_right, ScreenRect.Unset);
    }

    /// <summary>The left edge of a row.</summary>
    public short Left(int row) => (uint)row < _left.Length ? _left[row] : ScreenRect.Unset;

    /// <summary>The right edge of a row.</summary>
    public short Right(int row) => (uint)row < _right.Length ? _right[row] : ScreenRect.Unset;

    /// <summary>Sets the left edge of a row.</summary>
    public void SetLeft(int row, short value)
    {
        if ((uint)row < _left.Length)
        {
            _left[row] = value;
        }
    }

    /// <summary>Sets both edges of a row.</summary>
    public void Set(int row, short left, short right)
    {
        if ((uint)row < _left.Length)
        {
            _left[row] = left;
            _right[row] = right;
        }
    }

    /// <summary>Sets the right edge of a row.</summary>
    public void SetRight(int row, short value)
    {
        if ((uint)row < _right.Length)
        {
            _right[row] = value;
        }
    }

    /// <summary>Copies the first rows of another table over this one (the effects copy the new table over the old one after each step).</summary>
    /// <param name="other">the table to copy</param>
    /// <param name="rows">how many rows, counted from row 0</param>
    // orig: the fmemcpy of 0x320 bytes (200 rows) in the transition effects; the band effects copy their own rows one by one
    public void CopyFrom(EdgeTable other, int rows = Rows)
    {
        for (var row = 0; row < rows; row++)
        {
            Set(row, other.Left(row), other.Right(row));
        }
    }
}
