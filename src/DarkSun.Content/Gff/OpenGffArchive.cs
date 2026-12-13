using System.Buffers.Binary;

namespace DarkSun.Content.Gff;

/// <summary>
/// A GFF archive held open for change: the file behind it, the 28-byte header, the directory with spare room after it, and the cells that say whether the
/// directory differs from the file. The free list the directory ends with records the file ranges that deleted chunks left; this type reads and changes it.
/// </summary>
// orig: the in-memory archive record the resource manager keeps (50 bytes before the directory: the marker, the file handle, the flags word +6, the links, the
// 28-byte header at +16, the dirty word +0x2C, the spare byte count +0x2E); the free-list functions sub_3407B exe 0x2947B and sub_342C3 exe 0x296C3 and the
// directory reload sub_33D56 exe 0x29156 work on it
// DIVERGENCE: the record's marker, its file handle (the stream stands for it), the next link and the archive id are not modelled; nothing ported so far reads them.
// The opener that fills the cells (gff_open) is not ported: <see cref="Open"/> reads them from the file's header and directory instead.
public sealed class OpenGffArchive
{
    /// <summary>The spare directory bytes a reloaded directory gets.</summary>
    // orig: fresh->capacity = 0x300 in sub_33D56
    public const int SpareAfterReload = 0x300;

    /// <summary>The bit of <see cref="Flags"/> that lets the archive be changed.</summary>
    // orig: word +6, tested with 2 by sub_33BA0
    // UNCERTAIN: the name; only its test is traced.
    public const ushort Writable = 2;

    /// <summary>The bit of the header's flags word that says the directory buffer was supplied by the caller and cannot be replaced.</summary>
    // orig: attrs (header +20) tested with 4 by sub_33D56
    // UNCERTAIN: the name.
    public const uint CallerBuffer = 4;

    /// <summary>The bit of the header's flags word that makes every change write the archive back at once.</summary>
    // orig: attrs (header +20) tested with 8 by sub_33BA0
    // UNCERTAIN: the name.
    public const uint WriteThrough = 8;

    private const int FreeEntrySize = 8;
    private const int FreeListOffsetCell = 4;
    /// <summary>The bytes of one chunk record of the directory (id, offset, size).</summary>
    internal const int ChunkRecordSize = 12;

    /// <summary>The bytes of one type record of the directory (tag, count).</summary>
    internal const int TypeRecordSize = 8;

    private const int SegmentedHeaderSize = 12;
    private const int RunSize = 8;

    private readonly Stream _file;

    // The directory buffer holds little-endian numbers at byte offsets; these read and write them there.
    private uint ReadU32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(DirectoryBuffer.AsSpan(at));

    private int ReadI32(int at) => BinaryPrimitives.ReadInt32LittleEndian(DirectoryBuffer.AsSpan(at));

    private ushort ReadU16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(DirectoryBuffer.AsSpan(at));

    private short ReadI16(int at) => BinaryPrimitives.ReadInt16LittleEndian(DirectoryBuffer.AsSpan(at));

    private void WriteU32(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(DirectoryBuffer.AsSpan(at), value);

    private void WriteU16(int at, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(DirectoryBuffer.AsSpan(at), value);

    /// <summary>An archive over a file, its directory and spare room as given.</summary>
    /// <param name="file">the archive file, readable, seekable and (to write back) writable</param>
    /// <param name="header">the 28-byte header as it stands in memory</param>
    /// <param name="directory">the directory buffer: the directory first, then the spare room</param>
    /// <param name="capacity">the spare bytes after the directory</param>
    /// <param name="flags">the flags word at +6</param>
    /// <param name="dirty">whether the directory or the header already differs from the file (the dirty word +0x2C)</param>
    public OpenGffArchive(Stream file, GffHeader header, byte[] directory, int capacity, ushort flags = Writable, bool dirty = false)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(directory);
        if (header.DirectoryLength > directory.Length || capacity < 0 || header.DirectoryLength + (long)capacity > directory.Length)
        {
            throw new ArgumentException("The directory buffer is shorter than the directory and its spare room.", nameof(directory));
        }
        _file = file;
        Header = header;
        DirectoryBuffer = directory;
        Capacity = capacity;
        Flags = flags;
        Dirty = dirty;
    }

    /// <summary>The header as it stands in memory.</summary>
    // orig: header +16..+43 (the data end is +0x1C = the directory offset, the directory size +0x20, the flags word +0x24)
    public GffHeader Header { get; private set; }

    /// <summary>The directory buffer: the directory (<see cref="Header"/>'s length) and the spare room after it.</summary>
    public byte[] DirectoryBuffer { get; private set; }

    /// <summary>The directory bytes.</summary>
    public ReadOnlySpan<byte> DirectoryBytes => DirectoryBuffer.AsSpan(0, (int)Header.DirectoryLength);

    /// <summary>The spare bytes after the directory.</summary>
    // orig: dword +0x2E
    public int Capacity { get; private set; }

    /// <summary>Whether the directory or the header differs from the file.</summary>
    // orig: word +0x2C
    public bool Dirty { get; private set; }

    /// <summary>The flags word at +6; see <see cref="Writable"/>.</summary>
    public ushort Flags { get; set; }

    /// <summary>The archive opened before this one, or null.</summary>
    // orig: the previous link (+12)
    public OpenGffArchive? Previous { get; set; }

    /// <summary>The offset of the free list in the directory buffer.</summary>
    // orig: the dword at directory +4 (archive +0x36)
    public int FreeListOffset => checked((int)ReadU32(FreeListOffsetCell));

    /// <summary>The number of free ranges.</summary>
    // orig: the word at the start of the free list
    public int FreeCount => ReadU16(FreeListOffset);

    /// <summary>Reads the header and the directory of a file and keeps the given spare room after the directory.</summary>
    // DIVERGENCE: stands in for the opener (gff_open), which is not ported; the opener's own cells (id, links) are left empty.
    public static OpenGffArchive Open(Stream file, int capacity = 0, ushort flags = Writable)
    {
        ArgumentNullException.ThrowIfNull(file);
        var raw = new byte[GffHeader.Size];
        file.Seek(0, SeekOrigin.Begin);
        file.ReadExactly(raw);
        var header = GffHeader.Read(raw);
        var directory = new byte[header.DirectoryLength + capacity];
        file.Seek(header.DirectoryOffset, SeekOrigin.Begin);
        file.ReadExactly(directory.AsSpan(0, (int)header.DirectoryLength));
        return new OpenGffArchive(file, header, directory, capacity, flags);
    }

    /// <summary>The free range at an index: its file offset and size.</summary>
    // orig: the 8-byte records after the free list's count word (offset at +2, size at +6 of the record's base)
    public (uint Offset, uint Size) FreeRange(int index) => (FreeField(index, 0), FreeField(index, 4));

    /// <summary>
    /// Gives a file range back to the archive. A range that ends where the data ends moves the data end down; otherwise the free list is searched (it is sorted by
    /// offset): the range joins the one before it when that ends where this begins, or the one after it when this ends where that begins, or becomes a new entry of its
    /// own at its sorted place.
    /// </summary>
    /// <returns>0; -1 when a range has to be inserted and the directory has fewer than 8 spare bytes, or the free list is full (65535 entries)</returns>
    // orig: sub_3407B exe 0x2947B asm
    // C: the offsets and sizes are 32-bit and wrap; the spare-room test comes before the search, so a full directory refuses even a range that would only join
    // another; a range that touches both neighbours joins the one before it and leaves the other; the entry that follows is found by a binary search that stops
    // at the first entry after the range (with an equal offset it keeps going and may end at index 0).
    // C: a range ending at the data end changes only the data end; it does not look at the free list, so a free range that now ends at the new data end stays.
    public int ReleaseRange(uint offset, uint size)
    {
        unchecked
        {
            if (offset + size == Header.DirectoryOffset)
            {
                Header = Header with { DirectoryOffset = Header.DirectoryOffset - size };
                return MarkDirty();
            }
            if (Capacity < FreeEntrySize)
            {
                return -1;
            }
            var list = FreeListOffset;
            var count = FreeCount;
            if (count == ushort.MaxValue)
            {
                return -1;
            }
            var index = InsertionIndex(count, offset);
            if (index != 0)
            {
                var (before, beforeSize) = FreeRange(index - 1);
                if (before + beforeSize == offset)
                {
                    SetFreeField(index - 1, 4, beforeSize + size);
                    return MarkDirty();
                }
            }
            if (index < count)
            {
                var (after, afterSize) = FreeRange(index);
                if (offset + size == after)
                {
                    SetFreeField(index, 0, after - size);
                    SetFreeField(index, 4, afterSize + size);
                    return MarkDirty();
                }
            }
            InsertFree(list, count, index, offset, size);
            return MarkDirty();
        }
    }

    /// <summary>
    /// Finds room for a block of a size: a free range of exactly that size, else the smallest free range that is larger, else the end of the data.
    /// </summary>
    /// <returns>the offset (0 when the archive is not a GFFI file), whether it is a free range (and its index in the list); a free range is not removed</returns>
    // orig: sub_342C3 exe 0x296C3 matched
    // DIVERGENCE: the original answers the free list's address, or null for the end of the data, and the index in two output words; and it leaves the outputs
    // untouched when the magic is wrong. Here a range reports a flag and an index, and the index is 0 for the end of the data and for a wrong magic.
    // C: the sizes are compared as unsigned 32-bit words; the first of equally small larger ranges wins; an exact fit ends the search at once.
    public FreeFit FindFreeRange(uint size)
    {
        if (Header.Magic != GffHeader.ArchiveMagic)
        {
            return new FreeFit(0, false, 0);
        }
        var seen = false;
        var selected = 0;
        var best = uint.MaxValue;
        var count = FreeCount;
        for (var i = 0; i < count; i++)
        {
            var (offset, available) = FreeRange(i);
            if (available == size)
            {
                return new FreeFit(offset, true, i);
            }
            if (available >= size && (!seen || available < best))
            {
                seen = true;
                selected = i;
                best = available;
            }
        }
        return seen ? new FreeFit(FreeRange(selected).Offset, true, selected) : new FreeFit(Header.DirectoryOffset, false, 0);
    }

    /// <summary>
    /// Takes one entry out of the free list: the entries after it move down by one, the count falls, the directory shrinks and the spare room grows by 8 bytes, and the
    /// archive is dirty. Nothing changes when the list is empty.
    /// </summary>
    /// <param name="index">the entry to remove (a 16-bit word)</param>
    /// <returns>0; -1 when the free list is empty</returns>
    // orig: sub_33F9C exe 0x2939C matched (the move is sub_34433 exe 0x29833, a replaced.csv row: an overlap-safe copy)
    // C: the entry's place is a 16-bit unsigned offset ((index + 1) << 3 and index << 3 wrap at 64 KiB), and the tail length is an unsigned 32-bit difference tested
    // against zero (the source declares it unsigned), so the last entry, or an index past the list that leaves nothing after it, moves nothing but still counts one
    // entry off, shrinks the directory and extends the spare room. The index is not checked against the count.
    // DIVERGENCE: a move that would read or write outside the directory buffer (an index beyond the list, which the original copies over whatever follows) throws.
    public int RemoveFreeRange(int index)
    {
        var list = FreeListOffset;
        var count = FreeCount;
        if (count == 0)
        {
            return -1;
        }
        if ((short)(count - 1) != (short)index)
        {
            var tail = unchecked((uint)Header.DirectoryLength - ((uint)list + (ushort)((index + 1) << 3) + 2));
            if (tail != 0)
            {
                var destination = list + (ushort)(index << 3) + 2;
                var source = destination + FreeEntrySize;
                if (tail > int.MaxValue || source + (long)tail > DirectoryBuffer.Length)
                {
                    throw new InvalidDataException("The free list entry lies outside the directory buffer.");
                }
                Array.Copy(DirectoryBuffer, source, DirectoryBuffer, destination, (int)tail);
            }
        }
        WriteU16(list, (ushort)(count - 1));
        Header = Header with { DirectoryLength = Header.DirectoryLength - FreeEntrySize };
        Capacity += FreeEntrySize;
        Dirty = true;
        return 0;
    }

    /// <summary>
    /// Writes the header and the directory back to the file and clears <see cref="Dirty"/>, when it is set.
    /// </summary>
    /// <returns>false when the file cannot be written; the archive then stays dirty</returns>
    // the write-back of gff_flush (sub_33ED5 exe 0x292D5, cited by GffDirectory): seek 0, the 28 header bytes, seek to the directory offset, the directory, a commit;
    // any step failing is the error 21 of the caller
    internal bool Flush()
    {
        if (Dirty)
        {
            try
            {
                Span<byte> header = stackalloc byte[GffHeader.Size];
                Header.Write(header);
                _file.Seek(0, SeekOrigin.Begin);
                _file.Write(header);
                _file.Seek(Header.DirectoryOffset, SeekOrigin.Begin);
                _file.Write(DirectoryBuffer, 0, (int)Header.DirectoryLength);
                _file.Flush();
            }
            catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException)
            {
                return false;
            }
        }
        Dirty = false;
        return true;
    }

    /// <summary>
    /// Reads the directory again from the file into a new buffer with <see cref="SpareAfterReload"/> spare bytes after it (the archive is written back first).
    /// </summary>
    /// <returns>0, or the error code: 10 when the directory buffer was supplied by the caller, 21 when the write-back fails, 14 when the directory cannot be read</returns>
    // the archive's part of sub_33D56 exe 0x29156 (GffArchiveSet.ReloadDirectory sets the error cell)
    // DIVERGENCE: the original allocates a new archive record and repoints the head, the active archive and the neighbours' links at it; here the archive keeps its
    // identity, so only the directory buffer is replaced. When the read fails the original has already freed the old record and leaves dangling pointers; here the old
    // directory and capacity stay.
    internal int Reload()
    {
        if ((Header.Flags & CallerBuffer) != 0)
        {
            return 10;
        }
        if (!Flush())
        {
            return 21;
        }
        var fresh = new byte[Header.DirectoryLength + SpareAfterReload];
        try
        {
            _file.Seek(Header.DirectoryOffset, SeekOrigin.Begin);
            _file.ReadExactly(fresh.AsSpan(0, (int)Header.DirectoryLength));
        }
        catch (Exception e) when (e is IOException or NotSupportedException or EndOfStreamException)
        {
            return 14;
        }
        DirectoryBuffer = fresh;
        Capacity = SpareAfterReload;
        return 0;
    }

    // as gff_find_type sub_350D6 exe 0x2A4D6 (GffDirectory reproduces it over the decoded list; this walks the raw bytes the delete edits): the type list starts at the
    // directory's first dword with a signed word count; an ordinary record is 8 + 12 * count bytes, a segmented one 8 + 12 + 8 * runs
    internal int FindType(GffTag tag)
    {
        var at = checked((int)ReadU32(0));
        var types = ReadI16(at);
        at += 2;
        for (var i = 0; i < types; i++)
        {
            if (ReadU32(at) == tag.Value)
            {
                return at;
            }
            var count = ReadU32(at + 4);
            at += GffDirectory.IsSegmented(count)
                ? TypeRecordSize + SegmentedHeaderSize + checked((int)ReadU32(at + TypeRecordSize + 8)) * RunSize
                : TypeRecordSize + (int)(count & GffDirectory.CountMask) * ChunkRecordSize;
        }
        return -1;
    }

    /// <summary>Whether the type record at an offset is segmented.</summary>
    internal bool IsSegmentedType(int typeAt) => GffDirectory.IsSegmented(ReadU32(typeAt + 4));

    // as gff_find_chunk sub_3524E exe 0x2A64E (GffArchive.TryFind reproduces it over the decoded list): a binary search of the type's records by signed id; the first
    // probe reads record 0 even when the type holds none, so a type emptied by a delete reads the bytes that follow it
    internal int FindChunk(int typeAt, int id)
    {
        var count = ReadU32(typeAt + 4) & GffDirectory.CountMask;
        uint high = count + 1;
        uint low = 0;
        do
        {
            var mid = ((high - low + 1) >> 1) + low;
            var at = typeAt + TypeRecordSize + (int)(mid - 1) * ChunkRecordSize;
            var found = ReadI32(at);
            if (found == id)
            {
                return at;
            }
            if (found > id)
            {
                high = mid;
            }
            else
            {
                low = mid;
            }
        }
        while (high - low > 1);
        return -1;
    }

    /// <summary>A chunk record in the directory: its file offset and size.</summary>
    internal (uint Offset, uint Size) ChunkRecord(int at) =>
        (ReadU32(at + 4), ReadU32(at + 8));

    /// <summary>
    /// Takes a chunk record out of the directory: the bytes after it move down by 12, the directory shrinks and the spare room grows by 12, the free list moves down,
    /// the type's count falls, and the archive is dirty.
    /// </summary>
    // the tail of sub_33BA0 exe 0x28FA0 (GffArchiveSet.DeleteChunk): the sub_34433 move of the directory after the record, then the cell updates
    internal void RemoveChunkRecord(int typeAt, int chunkAt)
    {
        var length = (int)Header.DirectoryLength;
        var after = chunkAt + ChunkRecordSize;
        if (after > length)
        {
            throw new InvalidDataException("The chunk record lies beyond the directory.");
        }
        Array.Copy(DirectoryBuffer, after, DirectoryBuffer, chunkAt, length - after);
        Dirty = true;
        Header = Header with { DirectoryLength = Header.DirectoryLength - ChunkRecordSize };
        Capacity += ChunkRecordSize;
        WriteU32(FreeListOffsetCell, (uint)(FreeListOffset - ChunkRecordSize));
        WriteU32(typeAt + 4, ReadU32(typeAt + 4) - 1);
    }

    /// <summary>
    /// Where a new chunk id sorts among a type's records: the index of the record it goes before, the count when it sorts last.
    /// </summary>
    /// <returns>the insertion index, or -1 when the type already has that id</returns>
    // the search of sub_336C4 exe 0x28AC4 (asm): an empty type or a last id below the new one gives the count; otherwise a binary search by signed id that stops
    // when two bounds are one apart (the ids are compared as signed 32-bit words; the bounds and the count as unsigned)
    internal long FindInsertPosition(int typeAt, int id)
    {
        var count = ReadU32(typeAt + 4);
        if (count == 0)
        {
            return 0;
        }
        if (RecordId(typeAt, count - 1) < id)
        {
            return count;
        }
        uint high = count + 1;
        uint low = 0;
        uint mid;
        while (true)
        {
            mid = ((high - low + 1) >> 1) + low;
            var found = RecordId(typeAt, mid - 1);
            if (found < id)
            {
                if (count <= mid || RecordId(typeAt, mid) > id)
                {
                    return mid;
                }
                low = mid;
            }
            else if (found > id)
            {
                high = mid;
                mid--;
            }
            else
            {
                return -1;
            }
            if (high - low <= 1)
            {
                return mid;
            }
        }
    }

    private int RecordId(int typeAt, uint index) =>
        ReadI32(checked(typeAt + TypeRecordSize + (int)index * ChunkRecordSize));

    /// <summary>
    /// Puts a new one-chunk type record first in the type list: the directory after the list's first record moves up by 20 bytes, the directory grows and the
    /// spare room shrinks by 20, the free list moves up, and the list holds one type more.
    /// </summary>
    // the new-type branch of sub_336C4 exe 0x28AC4 (asm); the move is sub_34433
    // C: the move covers the directory length less 10 bytes from the first record on, which is the whole tail only when the type list starts at 8.
    // DIVERGENCE: a move that would end outside the directory buffer throws (the original writes over what follows the buffer).
    internal void InsertTypeRecord(GffTag tag, int id, uint offset, uint size)
    {
        const int added = TypeRecordSize + ChunkRecordSize;
        var list = checked((int)ReadU32(0));
        var first = list + 2;
        var moved = unchecked((uint)Header.DirectoryLength - 10);
        if (moved > int.MaxValue || first + (long)moved + added > DirectoryBuffer.Length)
        {
            throw new InvalidDataException("The directory has no room for a type record.");
        }
        Array.Copy(DirectoryBuffer, first, DirectoryBuffer, first + added, (int)moved);
        Header = Header with { DirectoryLength = Header.DirectoryLength + added };
        Capacity -= added;
        WriteU32(FreeListOffsetCell, (uint)(FreeListOffset + added));
        WriteU16(list, (ushort)(ReadU16(list) + 1));
        var record = DirectoryBuffer.AsSpan(first);
        tag.Write(record);
        BinaryPrimitives.WriteUInt32LittleEndian(record[4..], 1);
        WriteChunkRecord(record[TypeRecordSize..], id, offset, size);
    }

    /// <summary>
    /// Puts a new chunk record into a type at an index: the directory after that place moves up by 12 bytes, the directory grows and the spare room shrinks by 12,
    /// the free list moves up, and the type holds one chunk more.
    /// </summary>
    // the insertion branch of sub_336C4 exe 0x28AC4 (asm); the move is sub_34433
    // DIVERGENCE: a move that would end outside the directory buffer throws.
    internal void InsertChunkRecord(int typeAt, long index, int id, uint offset, uint size)
    {
        var at = checked(typeAt + TypeRecordSize + (int)index * ChunkRecordSize);
        var moved = unchecked((uint)Header.DirectoryLength - (uint)at);
        if (at > Header.DirectoryLength || moved > int.MaxValue || at + (long)moved + ChunkRecordSize > DirectoryBuffer.Length)
        {
            throw new InvalidDataException("The directory has no room for a chunk record.");
        }
        Array.Copy(DirectoryBuffer, at, DirectoryBuffer, at + ChunkRecordSize, (int)moved);
        WriteU32(typeAt + 4, ReadU32(typeAt + 4) + 1);
        WriteChunkRecord(DirectoryBuffer.AsSpan(at), id, offset, size);
        Header = Header with { DirectoryLength = Header.DirectoryLength + ChunkRecordSize };
        Capacity -= ChunkRecordSize;
        WriteU32(FreeListOffsetCell, (uint)(FreeListOffset + ChunkRecordSize));
    }

    private static void WriteChunkRecord(Span<byte> record, int id, uint offset, uint size)
    {
        BinaryPrimitives.WriteInt32LittleEndian(record, id);
        BinaryPrimitives.WriteUInt32LittleEndian(record[4..], offset);
        BinaryPrimitives.WriteUInt32LittleEndian(record[8..], size);
    }

    /// <summary>Writes bytes into the archive file at an offset.</summary>
    /// <returns>false when the file cannot be positioned or written</returns>
    // the gff_seek / dos_write pair of sub_336C4 exe 0x28AC4: the seek must answer the offset and the write the byte count
    internal bool WriteData(uint offset, ReadOnlySpan<byte> bytes)
    {
        try
        {
            _file.Seek(offset, SeekOrigin.Begin);
            _file.Write(bytes);
            return true;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Marks the directory as differing from the file.</summary>
    internal void MarkChanged() => Dirty = true;

    /// <summary>
    /// Takes the range a block was written to out of the free space: the data end moves up when the block went there, a free range of exactly the block's size leaves
    /// the list, and a larger one shrinks from its front.
    /// </summary>
    // the bookkeeping at the end of sub_336C4 exe 0x28AC4 (asm), run only when the write succeeded; the entry is addressed by the 16-bit index shifted left by 3
    internal void TakeRange(FreeFit fit, uint size)
    {
        unchecked
        {
            if (Header.DirectoryOffset == fit.Offset)
            {
                Header = Header with { DirectoryOffset = Header.DirectoryOffset + size };
                return;
            }
            var entry = FreeListOffset + (ushort)(fit.Index << 3);
            var entrySize = ReadU32(entry + 6);
            if (entrySize == size)
            {
                RemoveFreeRange((ushort)fit.Index);
                return;
            }
            WriteU32(entry + 6, entrySize - size);
            WriteU32(entry + 2, ReadU32(entry + 2) + size);
        }
    }

    // the binary search of sub_3407B: the index the range sorts to (the count when it sorts after every entry)
    private int InsertionIndex(int count, uint offset)
    {
        if (count != 0 && FreeRange(count - 1).Offset < offset)
        {
            return count;
        }
        if (count != 0)
        {
            ushort high = (ushort)(count + 1);
            ushort low = 0;
            do
            {
                var mid = (ushort)((((ushort)(high - low + 1)) >> 1) + low);
                if (FreeRange(mid - 1).Offset >= offset)
                {
                    high = mid;
                }
                else if (mid < count)
                {
                    if (FreeRange(mid).Offset > offset)
                    {
                        return mid;
                    }
                    low = mid;
                }
            }
            while ((ushort)(high - low) > 1);
        }
        return 0;
    }

    private void InsertFree(int list, int count, int index, uint offset, uint size)
    {
        var at = list + 2 + index * FreeEntrySize;
        var length = (int)Header.DirectoryLength;
        var tail = length - at;
        if (tail < 0 || length + FreeEntrySize > DirectoryBuffer.Length)
        {
            throw new InvalidDataException("The free list lies outside the directory buffer.");
        }
        Array.Copy(DirectoryBuffer, at, DirectoryBuffer, at + FreeEntrySize, tail);
        Header = Header with { DirectoryLength = Header.DirectoryLength + FreeEntrySize };
        Capacity -= FreeEntrySize;
        WriteU16(list, (ushort)(count + 1));
        SetFreeField(index, 0, offset);
        SetFreeField(index, 4, size);
    }

    private uint FreeField(int index, int field) => ReadU32(FreeListOffset + 2 + index * FreeEntrySize + field);

    private void SetFreeField(int index, int field, uint value) =>
        WriteU32(FreeListOffset + 2 + index * FreeEntrySize + field, value);

    private int MarkDirty()
    {
        Dirty = true;
        return 0;
    }
}

/// <summary>Where a block of a given size can go in an archive.</summary>
/// <param name="Offset">the file offset: a free range's, or the end of the data</param>
/// <param name="FromFreeList">whether the offset is a free range (the caller then removes or shrinks it)</param>
/// <param name="Index">the free range's index in the list; 0 otherwise</param>
public readonly record struct FreeFit(uint Offset, bool FromFreeList, int Index);
