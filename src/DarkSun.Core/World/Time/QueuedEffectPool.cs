using System.Buffers.Binary;

namespace DarkSun.Core.World.Time;

/// <summary>
/// The queued-effect pool: 84 packed records {i16 owner, i8 kind} that name an effect visual an actor is to show. A negative kind marks
/// a record whose visual is held back (-(kind + 2)).
/// </summary>
// orig: SAVE block 24 (3BF6:000A, 252 bytes) with the working count DS:1E26 (not saved: it is zero after a load); sub_7E9DB exe 0x7628B,
// sub_7EA27 exe 0x762D7, sub_7EAE7 exe 0x76397, sub_7E709 exe 0x75FB9, sub_7EA7B exe 0x7632B
public sealed class QueuedEffectPool
{
    public const int Capacity = 84;
    public const int RecordSize = 3;
    public const int BlockSize = Capacity * RecordSize;

    private readonly byte[] _records;

    public QueuedEffectPool(byte[]? records = null, int count = 0)
    {
        if (records is not null && records.Length != BlockSize)
        {
            throw new ArgumentException($"The pool block is {BlockSize} bytes.", nameof(records));
        }
        _records = records ?? new byte[BlockSize];
        Count = (short)count;
    }

    /// <summary>The working count (DS:1E26).</summary>
    public short Count { get; set; }

    /// <summary>The block as saved (block 24).</summary>
    public byte[] ToBlock() => (byte[])_records.Clone();

    public short Owner(int index) => BinaryPrimitives.ReadInt16LittleEndian(_records.AsSpan(index * RecordSize));

    public sbyte Kind(int index) => (sbyte)_records[index * RecordSize + 2];

    /// <summary>The index of the record of an owner and kind, or -1; a held-back record matches its original kind.</summary>
    // orig: sub_7EA7B exe 0x7632B: a negative stored kind k matches the argument -k - 2 (16-bit, compared with the unsigned argument byte)
    public int Find(short owner, byte kind)
    {
        for (var i = 0; i < Count; i++)
        {
            if (Owner(i) != owner)
            {
                continue;
            }
            var stored = Kind(i);
            if (stored >= 0 ? stored == kind : (short)(-stored - 2) == kind)
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>Queues an owner and kind unless the pool already holds it or is full.</summary>
    // orig: sub_7E9DB exe 0x7628B
    public void Add(short owner, byte kind)
    {
        if (Find(owner, kind) != -1 || Count >= Capacity)
        {
            return;
        }
        BinaryPrimitives.WriteInt16LittleEndian(_records.AsSpan(Count * RecordSize), owner);
        _records[Count * RecordSize + 2] = kind;
        Count++;
    }

    /// <summary>Removes the record of an owner and kind.</summary>
    // orig: sub_7EA27 exe 0x762D7
    public void Remove(short owner, byte kind)
    {
        var index = Find(owner, kind);
        if (index != -1)
        {
            RemoveAt(index);
        }
    }

    /// <summary>Holds back every record of an owner: its kind becomes -(kind + 2).</summary>
    // orig: sub_7EAE7 exe 0x76397
    public void HoldBack(short owner)
    {
        for (var i = 0; i < Count; i++)
        {
            if (Owner(i) == owner)
            {
                _records[i * RecordSize + 2] = (byte)(-((sbyte)_records[i * RecordSize + 2] + 2));
            }
        }
    }

    /// <summary>
    /// Releases the held-back records of an owner: each takes its kind back, its visual is started, and the record is removed.
    /// </summary>
    // orig: sub_7E709 exe 0x75FB9 (the visual is sub_7E7CD(owner, kind, 6, 4, 2, flag))
    // C: the original compares the stored kind as a signed byte; after a removal the scan continues at the same index
    public void Release(short owner, int flag, ITimeHost host)
    {
        var i = 0;
        while (i < Count)
        {
            if (Owner(i) == owner && Kind(i) < 0)
            {
                _records[i * RecordSize + 2] = (byte)(-(sbyte)_records[i * RecordSize + 2] + 0xFE);
                host.QueuedEffectVisual(owner, _records[i * RecordSize + 2], flag);
                RemoveAt(i);
            }
            else
            {
                i++;
            }
        }
    }

    // orig: the compaction of sub_7EA27 and sub_7E709 copies (count - index) records from index + 1, one past the last in use
    private void RemoveAt(int index)
    {
        if (index < Count)
        {
            var length = Math.Min((Count - index) * RecordSize, BlockSize - (index + 1) * RecordSize);
            if (length > 0)
            {
                Array.Copy(_records, (index + 1) * RecordSize, _records, index * RecordSize, length);
            }
        }
        Count--;
    }
}
