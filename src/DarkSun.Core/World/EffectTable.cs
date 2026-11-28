using System.Buffers.Binary;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>
/// The actors' effects: up to 192 records of ten bytes (save block 23, the count is block 25), sorted by owner handle. A
/// record is the owner (+0), the source actor (+2), the parameter (+4), the effect kind (+6), a serial unique among the
/// owner's effects (+7), the countdown for an effect that counts charges down (+8) and an auxiliary byte (+9).
/// </summary>
// orig: the effect list 3BF6:0106 and its count DS:1E24;
// effect_lower_bound sub_7F1E9 exe 0x76A99, effect_find_serial sub_7F103 exe 0x769B3, effect_find_kind sub_7F14B exe 0x769FB and
// the first-unused-serial scan sub_7F236 exe 0x76AE6 matched; tests: EffectTableTests, EffectReplayTests
// UNCERTAIN: the original compacts and searches one record past the logical end (it reads the tail record's owner and copies
// it down); here that record is one more zero-filled record after the block, because the bytes after the saved block belong to
// other data the rewrite does not hold. A count above 192 is refused when the table is made
public sealed class EffectTable
{
    public const int Capacity = 192;
    public const int RecordSize = 10;

    /// <summary>The saved block's size; the table holds one record more for the tail the original reads.</summary>
    public const int BlockSize = Capacity * RecordSize;

    private const int StorageSize = BlockSize + RecordSize;
    private readonly byte[] _bytes;

    /// <summary>An empty list.</summary>
    public EffectTable()
        : this(new byte[StorageSize], 0)
    {
    }

    /// <param name="bytes">the 192 records (1,920 bytes), or those and the tail record (1,930)</param>
    /// <param name="count">the number of records in use (DS:1E24)</param>
    public EffectTable(byte[] bytes, int count)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length is not (BlockSize or StorageSize))
        {
            throw new ArgumentException($"The effect list is {BlockSize} bytes of {Capacity} records.", nameof(bytes));
        }
        if (count is < 0 or > Capacity)
        {
            throw new ArgumentOutOfRangeException(nameof(count), count, $"The effect list holds at most {Capacity} records.");
        }
        _bytes = bytes.Length == StorageSize ? bytes : [.. bytes, .. new byte[RecordSize]];
        Count = (short)count;
    }

    /// <summary>Puts another list over this one, in place.</summary>
    public void Load(EffectTable other)
    {
        ArgumentNullException.ThrowIfNull(other);
        other._bytes.AsSpan().CopyTo(_bytes);
        Count = other.Count;
    }

    /// <summary>The list's records, the tail record included.</summary>
    public ReadOnlySpan<byte> Bytes => _bytes;

    /// <summary>The number of records in use.</summary>
    // orig: DS:1E24
    public short Count { get; private set; }

    public short Owner(int index) => BinaryPrimitives.ReadInt16LittleEndian(Record(index));

    public short Source(int index) => BinaryPrimitives.ReadInt16LittleEndian(Record(index)[2..]);

    public short Parameter(int index) => BinaryPrimitives.ReadInt16LittleEndian(Record(index)[4..]);

    public byte Kind(int index) => Record(index)[6];

    public byte Serial(int index) => Record(index)[7];

    /// <summary>The charges or countdown left of an effect with a negative duration, otherwise zero.</summary>
    public byte Countdown(int index) => Record(index)[8];

    public byte Auxiliary(int index) => Record(index)[9];

    public ReadOnlySpan<byte> Record(int index) => At(index);

    /// <summary>
    /// The first position whose owner is not below the handle (the count when there is none), by the original's binary search.
    /// </summary>
    // orig: effect_lower_bound sub_7F1E9 exe 0x76A99 matched
    // C: the owners compare as signed words; the midpoint of the interval [low, high) is read, and when it is below the handle
    // and equals low the interval's start moves one step instead of to the midpoint
    public int LowerBound(short owner)
    {
        if (Count == 0)
        {
            return Count;
        }
        int low = 0, high = Count, mid;
        do
        {
            mid = (low + high) / 2;
            if (Owner(mid) < owner)
            {
                if (low == mid)
                {
                    low++;
                    mid = low;
                }
                else
                {
                    low = mid;
                }
            }
            else
            {
                high = mid;
            }
        }
        while (low != high);
        return mid;
    }

    /// <summary>The position of the owner's effect with a serial (the count when it has none).</summary>
    // orig: effect_find_serial sub_7F103 exe 0x769B3 matched
    // C: the owner of the position at the end of the list is read too (the tail record) before the position is tested
    public int FindSerial(short owner, byte serial)
    {
        var index = LowerBound(owner);
        while (Owner(index) == owner && index < Count)
        {
            if (Serial(index) == serial)
            {
                return index;
            }
            index++;
        }
        return Count;
    }

    /// <summary>The position of the owner's first effect of a kind (the count when it has none).</summary>
    // orig: effect_find_kind sub_7F14B exe 0x769FB matched
    public int FindKind(short owner, byte kind)
    {
        var index = LowerBound(owner);
        while (Owner(index) == owner && index < Count)
        {
            if (Kind(index) == kind)
            {
                return index;
            }
            index++;
        }
        return Count;
    }

    /// <summary>The first serial from 0 to 255 no effect of the owner holds; 0 when all 256 are taken.</summary>
    // orig: sub_7F236 exe 0x76AE6 matched
    public byte FirstUnusedSerial(short owner)
    {
        for (var serial = 0; serial <= byte.MaxValue; serial++)
        {
            var index = FindSerial(owner, (byte)serial);
            if (Owner(index) != owner || index >= Count)
            {
                return (byte)serial;
            }
        }
        return 0;
    }

    /// <summary>Opens a gap for a record at a position: the records from it up move one place up and the count rises; the gap
    /// keeps the record that was there until it is written.</summary>
    // orig: the far memmove of ((count - position) * 10) bytes in effect_insert exe 0x76442 (taken only when the position is
    // below the count) and the count increment
    public void Open(int index)
    {
        if (index < Count)
        {
            Move(index + 1, index, Count - index);
        }
        Count++;
    }

    /// <summary>Writes the fields of the record at a position.</summary>
    public void Write(int index, short owner, short source, short parameter, byte kind, byte serial, byte countdown, byte auxiliary)
    {
        var record = At(index);
        BinaryPrimitives.WriteInt16LittleEndian(record, owner);
        BinaryPrimitives.WriteInt16LittleEndian(record[2..], source);
        BinaryPrimitives.WriteInt16LittleEndian(record[4..], parameter);
        record[6] = kind;
        record[7] = serial;
        record[8] = countdown;
        record[9] = auxiliary;
    }

    /// <summary>Writes a whole record at a position.</summary>
    public void Store(int index, ReadOnlySpan<byte> record) => record[..RecordSize].CopyTo(At(index));

    /// <summary>Sets an owner without touching the rest of the record.</summary>
    public void SetOwner(int index, short owner) => BinaryPrimitives.WriteInt16LittleEndian(At(index), owner);

    /// <summary>Sets a countdown without touching the rest of the record.</summary>
    public void SetCountdown(int index, byte countdown) => At(index)[8] = countdown;

    /// <summary>Removes the record at a position: the records after it move one place down, the tail record after the last
    /// one included, and the count falls.</summary>
    // orig: the far memmove of ((count - position) * 10) bytes and the count decrement in effect_remove_serial
    // exe 0x765E2, effect_remove_kind exe 0x766AB and the resolver's rewrite exe 0x77336
    public void RemoveAt(int index)
    {
        if (index < Count)
        {
            Move(index, index + 1, Count - index);
        }
        Count--;
    }

    private void Move(int to, int from, int records) =>
        Array.Copy(_bytes, from * RecordSize, _bytes, to * RecordSize, records * RecordSize);

    // DIVERGENCE: the original reads and writes whatever lies beyond the list; here that is a fatal error
    private Span<byte> At(int index) => (uint)index <= Capacity ? _bytes.AsSpan(index * RecordSize, RecordSize)
        : throw new ScriptFatalException($"Effect position {index} lies outside the effect list.");
}
