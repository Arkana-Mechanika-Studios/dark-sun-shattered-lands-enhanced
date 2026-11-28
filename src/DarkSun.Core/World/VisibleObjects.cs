using System.Buffers.Binary;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>
/// The visible object records: eight bytes each, the world position (+0, +2), height (+4), flags (+5) and the owning
/// actor handle (+6), kept sorted by position (y, then x, then height) with the actors' indices into them.
/// </summary>
// orig: the far allocation DS:6690, 1,250 records of 8 bytes (save block 8, the maintainers' notes (not published)); the count DS:1F72
public sealed class VisibleObjects
{
    public const int RecordSize = 8;
    public const int Capacity = 1250;

    /// <summary>The flag that marks a record in use.</summary>
    public const byte InUse = 0x08;

    private const int FlagsOffset = 5;
    private const int OwnerOffset = 6;

    private readonly byte[] _records;

    public VisibleObjects()
        : this(new byte[Capacity * RecordSize])
    {
    }

    public VisibleObjects(byte[] records)
    {
        ArgumentNullException.ThrowIfNull(records);
        if (records.Length != Capacity * RecordSize)
        {
            throw new ArgumentException($"The visible objects are {Capacity} records of {RecordSize} bytes.", nameof(records));
        }
        _records = records;
        while (Count < Capacity && (records[Count * RecordSize + FlagsOffset] & InUse) != 0)
        {
            Count++;
        }
    }

    /// <summary>
    /// Replaces the records with a bank's (block 8: the saved records, the rest of the allocation cleared) and counts them again.
    /// </summary>
    // orig: save_restore_bank exe 0x68DDE clears the 10,000 bytes at DS:6690, reads SAVE block 8 into them and counts the records up to
    // the first without the in-use flag into DS:1F72; the draw cursor DS:57C8 is not touched
    public void Load(ReadOnlySpan<byte> saved)
    {
        _records.AsSpan().Clear();
        saved[..Math.Min(saved.Length, _records.Length)].CopyTo(_records);
        Count = 0;
        while (Count < Capacity && (_records[Count * RecordSize + FlagsOffset] & InUse) != 0)
        {
            Count++;
        }
    }

    /// <summary>
    /// Reads a region's placements over the start of the records (the rest of the allocation keeps its bytes) and counts the records up to
    /// the first without the in-use flag again.
    /// </summary>
    // orig: sub_2F86C exe 0x24C6C: vm_resource_read('ETAB', region) into the allocation DS:6690, then the count DS:1F72 from the flags
    public void ReadPlacements(ReadOnlySpan<byte> placements)
    {
        placements[..Math.Min(placements.Length, _records.Length)].CopyTo(_records);
        Count = 0;
        while (Count < Capacity && (_records[Count * RecordSize + FlagsOffset] & InUse) != 0)
        {
            Count++;
        }
    }

    /// <summary>The records that can reach into a window: their index range and the x bounds a record must lie within.</summary>
    // orig: sub_2E373 exe 0x23773 (matched C, signed words) through the far entry 1DF3:0443
    public (int Start, int End, int Left, int Right) InView(int left, int top, int right, int bottom)
    {
        var (minX, minY, maxX, maxY) = ((short)(left - 0x41), (short)(top - 0x40), (short)(right + 0x41), (short)(bottom + 0x40));
        Window = (minX, minY, maxX, maxY);
        ScanStart = 0;
        var start = 0;
        while (start < Count && (short)Get(start).Y <= minY)
        {
            start++;
        }
        ScanStart = (short)start;
        var end = start;
        while (end < Count && (short)(Get(end).Y - 0x40) <= maxY)
        {
            end++;
        }
        return (start, end, minX, maxX);
    }

    /// <summary>The first record of the range the last <see cref="InView"/> found (its end is left in <see cref="ScanCursor"/> by the callers that keep it).</summary>
    // orig: word DS:57CA, written by sub_2E373 exe 0x23773 (zero, then counted up to the first record below the window's top) and read by sub_30752
    public short ScanStart { get; set; }

    /// <summary>Puts the window where a call left it (a replay's start state).</summary>
    internal void LoadWindow(short minX, short minY, short maxX, short maxY) => Window = (minX, minY, maxX, maxY);

    /// <summary>The window the last <see cref="InView"/> asked about, with its margins: the least x and y and the greatest x and y a record can lie at.</summary>
    // orig: words DS:574A (least x), DS:5748 (least y), DS:5746 (greatest x), DS:5744 (greatest y), stored by sub_2E373 and read by sub_2EEAC
    // DIVERGENCE: the original stores them only while the animation commands are on (DS:1F80); InView does not know that gate
    public (short MinX, short MinY, short MaxX, short MaxY) Window { get; private set; }

    public ReadOnlySpan<byte> Records => _records;

    /// <summary>How many records are in use: the sorted list's length.</summary>
    // orig: DS:1F72; not saved (a restored game counts the records up to the first one without the in-use flag)
    public int Count { get; set; }

    /// <summary>The index the drawing pass has reached in the list; a removal holds it down to the count.</summary>
    // orig: word DS:57C8, written by the draw pass sub_2E373 exe 0x23773 and held to the count by sub_2E839 exe 0x23C39
    // UNCERTAIN: its meaning is read from those two writers only
    public short ScanCursor { get; set; }

    /// <summary>
    /// Takes the record at an index out of the list: the count falls by one, the records after it move down and the actors that
    /// pointed at them follow. Nothing happens to an empty list; the count falls even when the record was the last.
    /// </summary>
    // orig: sub_25624 exe 0x1AA24 with the count DS:1F72; the record left past the new end keeps its bytes
    public void RemoveAt(int index, ActorTable actors)
    {
        if (Count == 0)
        {
            return;
        }
        var used = Count--;
        Remove(index, used, actors);
    }

    /// <summary>
    /// Adds a record at its sorted place (an equal record's index, else where it sorts), growing the list by one, and returns the index; the
    /// owners' indices after it follow. The list does not check its capacity.
    /// </summary>
    // orig: sub_25594 exe 0x1A994 (record, table, &DS:1F72, actor table, 0x140): the count rises first, the search runs over the old count
    public int Add(VisibleRecord record, ActorTable actors)
    {
        var used = Count++;
        return Insert(record, used, actors);
    }

    /// <summary>Clears the flags byte of a record (the new end of the list is marked this way).</summary>
    public void ClearFlags(int index) => Record(index)[FlagsOffset] = 0;

    /// <summary>The actor that owns a record.</summary>
    public short Owner(int index) => BinaryPrimitives.ReadInt16LittleEndian(Record(index)[OwnerOffset..]);

    public void SetOwner(int index, short owner) => BinaryPrimitives.WriteInt16LittleEndian(Record(index)[OwnerOffset..], owner);

    /// <summary>A record whole.</summary>
    public VisibleRecord Get(int index)
    {
        var record = Record(index);
        return new VisibleRecord(BinaryPrimitives.ReadUInt16LittleEndian(record), BinaryPrimitives.ReadUInt16LittleEndian(record[2..]),
            (sbyte)record[4], record[FlagsOffset], BinaryPrimitives.ReadInt16LittleEndian(record[OwnerOffset..]));
    }

    public void Set(int index, VisibleRecord value)
    {
        var record = Record(index);
        BinaryPrimitives.WriteUInt16LittleEndian(record, value.X);
        BinaryPrimitives.WriteUInt16LittleEndian(record[2..], value.Y);
        record[4] = (byte)value.Z;
        record[FlagsOffset] = value.Flags;
        BinaryPrimitives.WriteInt16LittleEndian(record[OwnerOffset..], value.Owner);
    }

    /// <summary>
    /// Puts a record in its sorted place among the first <paramref name="count"/> records and returns its index. The record
    /// that is being placed is the one at <paramref name="oldIndex"/> (the end of the list for a new object): the others
    /// between its old and new place move by one and their owners' indices follow. A new object at the list's end is
    /// inserted before the first record that sorts after it.
    /// </summary>
    // orig: sub_256E4 exe 0x1AAE4 (named symbolic assembly), with the insertion sub_25594, the removal sub_25624, the search
    // sub_25680 and the index repair sub_2560A; the sort key is y, then x (unsigned words), then the height byte (signed)
    // C: the first search runs over every record counted, including the one being placed; only when the place found lies after
    // the old one is it removed first
    public int Place(int oldIndex, VisibleRecord record, int count, ActorTable actors)
    {
        var place = Search(record, count);
        if ((ushort)place > (ushort)oldIndex)
        {
            Remove(oldIndex, place, actors);
            Set(place - 1, record);
            return place - 1;
        }
        return Insert(record, oldIndex, actors);
    }

    // orig: sub_25594 exe 0x1A994: the list holds `used` records; the new one goes where the search puts it
    private int Insert(VisibleRecord record, int used, ActorTable actors)
    {
        var place = Search(record, used);
        if (used - place != 0)
        {
            _records.AsSpan(place * RecordSize, (used - place) * RecordSize).CopyTo(_records.AsSpan((place + 1) * RecordSize));
            actors.ShiftVisibleIndices(place, used, 1);
        }
        Set(place, record);
        return place;
    }

    // orig: sub_25624 exe 0x1AA24: removes a record of a list of `used`, closing the gap and repairing the indices
    private void Remove(int index, int used, ActorTable actors)
    {
        if (used == 0 || used - 1 <= (ushort)index)
        {
            return;
        }
        var moved = used - index - 1;
        if (moved == 0)
        {
            return;
        }
        _records.AsSpan((index + 1) * RecordSize, moved * RecordSize).CopyTo(_records.AsSpan(index * RecordSize));
        actors.ShiftVisibleIndices(index, used, -1);
    }

    /// <summary>The index a record belongs at among the first <paramref name="count"/>: that of an equal record, else where it sorts.</summary>
    // orig: sub_25680 exe 0x1AA80
    private int Search(VisibleRecord key, int count)
    {
        if (count == 0)
        {
            return 0;
        }
        var (low, high) = (0, count - 1);
        var middle = high >> 1;
        while (true)
        {
            var other = Get(middle);
            var order = key.Y.CompareTo(other.Y);
            if (order == 0)
            {
                order = key.X.CompareTo(other.X);
            }
            if (order == 0)
            {
                order = key.Z.CompareTo(other.Z);
            }
            if (order == 0)
            {
                return middle;
            }
            if (order < 0)
            {
                if (middle == low)
                {
                    return middle;
                }
                high = --middle;
            }
            else
            {
                if (middle == high)
                {
                    return middle + 1;
                }
                low = ++middle;
                middle = high;
            }
            middle = ((middle - low) >> 1) + low;
        }
    }

    /// <summary>The record's class: the low three bits of its flags byte.</summary>
    // orig: the byte at +5 masked with 7 by request_replace_actor exe 0x80E4C
    public int Class(int index) => Record(index)[FlagsOffset] & 7;

    // The one known caller with an index outside it, the order slot resolver's owner write for index -1, skips the write (OrderSlotResolver.Resolve).
    // DIVERGENCE: the original writes through its far pointer for any index; here an index outside the allocation is a fatal error
    private Span<byte> Record(int index) => (uint)index < Capacity ? _records.AsSpan(index * RecordSize, RecordSize)
        : throw new ScriptFatalException($"Visible object {index} lies outside the allocation.");
}

/// <summary>A visible object record: world position, height, flags and the owning actor's handle.</summary>
public readonly record struct VisibleRecord(ushort X, ushort Y, sbyte Z, byte Flags, short Owner);
