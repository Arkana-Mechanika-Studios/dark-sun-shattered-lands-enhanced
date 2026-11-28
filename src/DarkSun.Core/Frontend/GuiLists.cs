namespace DarkSun.Core.Frontend;

/// <summary>The header every resident drawing list starts with: its capacity and its count, a high-water mark of the indices written.</summary>
public abstract class GuiList
{
    /// <summary>The capacity word.</summary>
    public int Capacity { get; protected set; }

    /// <summary>The count word: one past the highest index written (never the number of initialised elements).</summary>
    public int Count { get; protected set; }

    /// <summary>The size in bytes the original asked its allocator for (an unsigned 32-bit value built from 16-bit arithmetic).</summary>
    public uint AllocatedBytes { get; protected init; }

    /// <summary>Sets the count word to 0 and leaves the elements as they are, as the line layout of a text box does before it refills its lists.</summary>
    // orig: the store of 0 into the count word at +2 that the text box layout (GuiEbox.Layout) makes on its word list and its pair list
    internal void ResetCount() => Count = 0;

    /// <summary>Sets the count word to a given value, for a host that restores a list from a recorded state (the differential oracle's entry state).</summary>
    // orig: the count word at +2 of the resident lists, set directly
    internal void RestoreCount(int count) => Count = count;
}

/// <summary>A list of signed 16-bit pairs, capacity 64, written by <see cref="Set"/> with one value in both coordinates.</summary>
// orig: gfx_pair_list_create sub_3BFED exe 0x313ED matched; gfx_pair_list_set sub_3C133 exe 0x31533 matched; tests: PrimitivesReplayTests, PrimitivesTests
public sealed class PairList : GuiList
{
    /// <summary>The fixed capacity the constructor gives every pair list, whatever capacity the caller asks for.</summary>
    public const int FixedCapacity = 64;

    private readonly (short X, short Y)[] _pairs = new (short, short)[FixedCapacity];

    internal PairList(uint allocatedBytes)
    {
        AllocatedBytes = allocatedBytes;
        Capacity = FixedCapacity;
        Count = 0;
        _pairs[0] = (0, 0);
    }

    /// <summary>Replaces every cell with the given pairs (x0, y0, x1, y1, ...), for a host that restores a list from a recorded state.</summary>
    // orig: the 64 pair cells of the resident list, written directly
    internal void RestoreCells(ReadOnlySpan<short> values)
    {
        for (var i = 0; i < FixedCapacity; i++)
        {
            _pairs[i] = (values[2 * i], values[2 * i + 1]);
        }
    }

    /// <summary>The pair at an index. Cells never written hold allocator residue in the original; here they are zero and not meaningful.</summary>
    public (short X, short Y) this[int index] => _pairs[index];

    /// <summary>
    /// Stores a value in both coordinates of an index and raises the count to index + 1; an index at or above the capacity (compared unsigned) changes
    /// nothing and answers -1 (FFFF).
    /// </summary>
    /// <returns>0, or -1 when the index is out of range</returns>
    // orig: gfx_pair_list_set sub_3C133 exe 0x31533 matched; tests: PrimitivesReplayTests
    // C: the index is an unsigned word, so 65535 is rejected like 64; holes below the new index are not initialised by the setter.
    public int Set(ushort index, short value)
    {
        if (Capacity <= index)
        {
            return -1;
        }
        _pairs[index] = (value, value);
        if (Count < index + 1)
        {
            Count = index + 1;
        }
        return 0;
    }
}

/// <summary>A list of 14-byte records. Only the header is specified; the records belong to the control that fills them.</summary>
// orig: gfx_record_list_create sub_3C041 exe 0x31441 matched; tests: PrimitivesReplayTests
public sealed class RecordList : GuiList
{
    internal RecordList(int capacity, uint allocatedBytes)
    {
        Capacity = capacity;
        AllocatedBytes = allocatedBytes;
    }
}

/// <summary>A list of 4-byte points. Only the header is specified.</summary>
// orig: gfx_point_list_create sub_3C093 exe 0x31493 matched; tests: PrimitivesReplayTests
public sealed class PointList : GuiList
{
    internal PointList(int capacity, uint allocatedBytes)
    {
        Capacity = capacity;
        AllocatedBytes = allocatedBytes;
    }
}

/// <summary>
/// The constructors of the resident drawing lists. Each answers 0 whatever happens and leaves the list in its output: null when the allocation failed
/// (the original stores the allocator's null pointer and still returns 0).
/// </summary>
public static class GuiLists
{
    /// <summary>
    /// Creates a pair list: always capacity 64, count 0, first pair (0,0); the capacity argument has no effect.
    /// </summary>
    /// <param name="list">the output</param>
    /// <param name="requestedCapacity">ignored by the original</param>
    /// <param name="allocate">the allocator, given the size in bytes; null means it always succeeds</param>
    // orig: gfx_pair_list_create sub_3BFED exe 0x313ED matched; tests: PrimitivesReplayTests
    // C: sizeof is 260 (4-byte header and 64 pairs); the requested capacity is never read.
    public static int CreatePairList(out PairList? list, int requestedCapacity, Func<uint, bool>? allocate = null)
    {
        _ = requestedCapacity;
        list = Allocate(260, allocate) ? new PairList(260) : null;
        return 0;
    }

    /// <summary>Creates a record list of the capacity asked for: 18 + (capacity - 1) * 14 bytes, header capacity and count 0.</summary>
    // orig: gfx_record_list_create sub_3C041 exe 0x31441 matched; tests: PrimitivesReplayTests
    // C: the size is computed in 16-bit arithmetic (imul ax,ax,0xE; add ax,0x12) and only then widened to the allocator's 32-bit argument, so capacity 0
    // asks for 4 bytes and a capacity above 4681 wraps. The spec text calls it 32-bit arithmetic; the disassembly (movzx eax,ax after the add) says otherwise.
    public static int CreateRecordList(out RecordList? list, ushort capacity, Func<uint, bool>? allocate = null)
    {
        var size = (uint)(ushort)((ushort)(capacity - 1) * 14 + 0x12);
        list = Allocate(size, allocate) ? new RecordList(capacity, size) : null;
        return 0;
    }

    /// <summary>Creates a point list of the capacity asked for: 8 + (capacity - 1) * 4 bytes, header capacity and count 0.</summary>
    // orig: gfx_point_list_create sub_3C093 exe 0x31493 matched; tests: PrimitivesReplayTests
    // C: the size is 16-bit arithmetic (shl ax,2; add ax,8) widened afterwards, as for the record list.
    public static int CreatePointList(out PointList? list, ushort capacity, Func<uint, bool>? allocate = null)
    {
        var size = (uint)(ushort)((ushort)(capacity - 1) * 4 + 8);
        list = Allocate(size, allocate) ? new PointList(capacity, size) : null;
        return 0;
    }

    private static bool Allocate(uint size, Func<uint, bool>? allocate) => allocate is null || allocate(size);
}

/// <summary>A list of signed 16-bit words, capacity 64, written one value at an index.</summary>
// orig: gfx_word_list_create sub_3BF9F exe 0x3139F matched; gfx_word_list_set sub_3C0E5 exe 0x314E5 matched; tests: PrimitivesTests
// VERIFIED: 3 original cases oracle/contracts/unverified/sheet-io.json (SheetIoReplayTests); the pair list's twin, ported from the matched C.
public sealed class WordList : GuiList
{
    /// <summary>The fixed capacity the constructor gives every word list.</summary>
    public const int FixedCapacity = 64;

    private readonly short[] _values = new short[FixedCapacity];

    /// <summary>Creates a word list: always capacity 64, count 0, first value 0; the capacity argument has no effect.</summary>
    /// <param name="list">the output; null when the allocation failed</param>
    /// <param name="requestedCapacity">ignored by the original</param>
    /// <param name="allocate">the allocator, given the size in bytes; null means it always succeeds</param>
    /// <returns>0 always</returns>
    // orig: gfx_word_list_create sub_3BF9F exe 0x3139F matched; tests: PrimitivesTests
    public static int Create(out WordList? list, int requestedCapacity, Func<uint, bool>? allocate = null)
    {
        _ = requestedCapacity;
        list = allocate is null || allocate(132) ? new WordList() : null;
        return 0;
    }

    private WordList()
    {
        AllocatedBytes = 132;
        Capacity = FixedCapacity;
        Count = 0;
        _values[0] = 0;
    }

    /// <summary>Replaces every cell with the given values, for a host that restores a list from a recorded state.</summary>
    // orig: the 64 word cells of the resident list, written directly
    internal void RestoreCells(ReadOnlySpan<short> values) => values[..FixedCapacity].CopyTo(_values);

    /// <summary>The value at an index (never written cells are allocator residue in the original; zero here).</summary>
    public short this[int index] => _values[index];

    /// <summary>Stores a value and raises the count to index + 1; an index at or above the capacity (unsigned) changes nothing and answers -1.</summary>
    // orig: gfx_word_list_set sub_3C0E5 exe 0x314E5 matched; tests: PrimitivesTests
    public int Set(ushort index, short value)
    {
        if (Capacity <= index)
        {
            return -1;
        }
        _values[index] = value;
        if (Count < index + 1)
        {
            Count = index + 1;
        }
        return 0;
    }
}
