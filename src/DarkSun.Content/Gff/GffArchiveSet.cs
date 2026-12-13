namespace DarkSun.Content.Gff;

/// <summary>
/// The archives the resource manager holds open and the state it shares: the most recently opened archive (the head of the list, linked by each archive's
/// previous link), the active archive its calls work on, how a search moves from one archive to the next, and the code of the last error.
/// </summary>
// orig: the resource manager cells DS:9DCA (active archive), DS:9DC6 (traversal mode), DS:9DC4 (last error) and the list head; gff_init sub_3460B exe 0x29A0B sets
// the mode to 1 and the error to 0
// DIVERGENCE: the "initialised" marker (DS:9DD2) is not modelled: a set is always initialised, so gff_ready (sub_351BF exe 0x2A5BF) reduces to clearing the error code.
public sealed class GffArchiveSet
{
    /// <summary>No archive is active.</summary>
    public const int ErrorNoActiveArchive = 12;

    /// <summary>The active archive cannot be changed.</summary>
    public const int ErrorReadOnly = 30;

    /// <summary>The archive has no such type.</summary>
    public const int ErrorNoType = 4;

    /// <summary>The type is segmented, which a delete does not handle.</summary>
    public const int ErrorSegmentedType = 31;

    /// <summary>The type has no such chunk.</summary>
    public const int ErrorNoChunk = 6;

    /// <summary>The chunk's file range could not be given back.</summary>
    public const int ErrorRangeRelease = 8;

    /// <summary>The directory has no room for a record and cannot be reloaded to make room.</summary>
    public const int ErrorNoDirectoryRoom = 10;

    /// <summary>No room was found for the bytes (the archive is not a GFFI file).</summary>
    public const int ErrorNoRoom = 15;

    /// <summary>The type already has a chunk of that id.</summary>
    public const int ErrorDuplicateId = 29;

    private const int ErrorWrite = 21;

    /// <summary>The most recently opened archive; the list runs from it through the previous links.</summary>
    // orig: the far pointer mechanic_item_N_179297
    public OpenGffArchive? Head { get; set; }

    /// <summary>The archive the calls work on.</summary>
    // orig: DS:9DCA
    public OpenGffArchive? Active { get; set; }

    /// <summary>How a search moves on: 0 stops after the first archive, 1 follows the previous links, any other value follows them and wraps to the head, skipping the active archive.</summary>
    // orig: DS:9DC6 (1 after gff_init)
    public int TraversalMode { get; set; } = 1;

    /// <summary>The code of the last error; 0 after a call that began cleanly.</summary>
    // orig: DS:9DC4 (read by gff_error sub_34A24 exe 0x29E24)
    public int LastError { get; private set; }

    /// <summary>The archive a search goes to after one.</summary>
    /// <returns>the next archive, or null when the search ends</returns>
    // orig: gff_next_archive sub_351E9 exe 0x2A5E9 matched
    // C: in the wrapping mode a search that reaches the end of the list goes to the head, and stops when that is the active archive or when the next archive is.
    public OpenGffArchive? NextArchive(OpenGffArchive? cursor)
    {
        if (cursor is null || TraversalMode == 0)
        {
            return null;
        }
        if (TraversalMode == 1)
        {
            return cursor.Previous;
        }
        if (cursor.Previous is not null)
        {
            return cursor.Previous != Active ? cursor.Previous : null;
        }
        return Head != Active ? Head : null;
    }

    /// <summary>
    /// Deletes a chunk from the active archive's directory: its file range goes back to the free list, the record leaves the directory, the type holds one chunk
    /// fewer, and the archive is written back at once when it is a write-through archive.
    /// </summary>
    /// <returns>0; -1 with <see cref="LastError"/> set to <see cref="ErrorNoActiveArchive"/>, <see cref="ErrorReadOnly"/>, <see cref="ErrorNoType"/>,
    /// <see cref="ErrorSegmentedType"/>, <see cref="ErrorNoChunk"/>, <see cref="ErrorRangeRelease"/>, or 21 when the write-back fails</returns>
    // orig: sub_33BA0 exe 0x28FA0 matched (the directory moves with the replaced memmove sub_34433)
    // C: the file range is released before the record is taken out, and a failed release leaves the directory as it was; the type's count falls by one whatever
    // the other cells say; an emptied type stays in the directory with count 0.
    // DIVERGENCE: the original returns the flush's result unchanged; the code 21 is set by the flush.
    public int DeleteChunk(GffTag tag, int id)
    {
        LastError = 0;
        var archive = Active;
        if (archive is null)
        {
            return Fail(ErrorNoActiveArchive);
        }
        if ((archive.Flags & OpenGffArchive.Writable) == 0)
        {
            return Fail(ErrorReadOnly);
        }
        var type = archive.FindType(tag);
        if (type < 0)
        {
            return Fail(ErrorNoType);
        }
        if (archive.IsSegmentedType(type))
        {
            return Fail(ErrorSegmentedType);
        }
        var chunk = archive.FindChunk(type, id);
        if (chunk < 0)
        {
            return Fail(ErrorNoChunk);
        }
        var (offset, size) = archive.ChunkRecord(chunk);
        if (archive.ReleaseRange(offset, size) != 0)
        {
            return Fail(ErrorRangeRelease);
        }
        archive.RemoveChunkRecord(type, chunk);
        if ((archive.Header.Flags & OpenGffArchive.WriteThrough) != 0)
        {
            return archive.Flush() ? 0 : Fail(ErrorWrite);
        }
        return 0;
    }

    /// <summary>
    /// Writes a chunk into the active archive: room is found for the bytes (a free range of that size, the smallest larger one, or the end of the data), a record
    /// goes into the directory (a new type record at the head of the type list, or a chunk record in id order), the bytes are written to the file, the range leaves
    /// the free space, and the archive is written back at once when it is a write-through archive.
    /// </summary>
    /// <returns>0; -1 with <see cref="LastError"/> set to <see cref="ErrorNoActiveArchive"/>, <see cref="ErrorReadOnly"/>, <see cref="ErrorSegmentedType"/>,
    /// <see cref="ErrorNoDirectoryRoom"/> (the directory has to be reloaded and cannot be), <see cref="ErrorNoRoom"/>, <see cref="ErrorDuplicateId"/>, or 21 when
    /// the file write or the write-back fails</returns>
    // orig: sub_336C4 exe 0x28AC4 asm (gff_write_chunk; its callers pass the buffer, the size, the type and the id)
    // C: the directory needs 12 spare bytes, 20 for a type the archive lacks; when it has fewer it is reloaded (0x300 spare bytes) and the type looked up again,
    // and the 8 for a lacking type are counted once more for each reload. A failed reload ends the call with the directory marked changed, nothing else done.
    // C: a failed file write does not undo the record: the directory keeps it, is marked changed, and the free space is not touched. The record goes in before the
    // write, the free-space change after it.
    // C: a new type goes first in the type list, not in tag order.
    // DIVERGENCE: the original answers its size argument as the 32-bit word the caller pushed; a span cannot exceed 2 GiB here. The original compares the stream
    // position the seek answers with the offset; a seek on a stream does not fail, so only the write can.
    // DIVERGENCE: a directory move that would end outside the directory buffer throws (see OpenGffArchive.InsertChunkRecord).
    public int WriteChunk(GffTag tag, int id, ReadOnlySpan<byte> bytes)
    {
        LastError = 0;
        var archive = Active;
        if (archive is null)
        {
            return Fail(ErrorNoActiveArchive);
        }
        if ((archive.Flags & OpenGffArchive.Writable) == 0)
        {
            return Fail(ErrorReadOnly);
        }
        var size = (uint)bytes.Length;
        uint required = OpenGffArchive.ChunkRecordSize;
        int type;
        while (true)
        {
            type = archive.FindType(tag);
            if (type < 0)
            {
                required += OpenGffArchive.TypeRecordSize;
            }
            else if (archive.IsSegmentedType(type))
            {
                return Fail(ErrorSegmentedType);
            }
            if ((uint)archive.Capacity >= required)
            {
                break;
            }
            if (ReloadDirectory(archive) != 0)
            {
                archive.MarkChanged();
                return Fail(ErrorNoDirectoryRoom);
            }
        }
        var fit = archive.FindFreeRange(size);
        if (fit.Offset == 0)
        {
            return Fail(ErrorNoRoom);
        }
        if (type < 0)
        {
            archive.InsertTypeRecord(tag, id, fit.Offset, size);
        }
        else
        {
            var index = archive.FindInsertPosition(type, id);
            if (index < 0)
            {
                return Fail(ErrorDuplicateId);
            }
            archive.InsertChunkRecord(type, index, id, fit.Offset, size);
        }
        archive.MarkChanged();
        if (!archive.WriteData(fit.Offset, bytes))
        {
            return Fail(ErrorWrite);
        }
        archive.TakeRange(fit, size);
        if ((archive.Header.Flags & OpenGffArchive.WriteThrough) != 0)
        {
            return archive.Flush() ? 0 : Fail(ErrorWrite);
        }
        return 0;
    }

    /// <summary>
    /// Reads an archive's directory again from its file into a new buffer with 0x300 spare bytes (the archive is written back first), so that the directory has room to grow.
    /// </summary>
    /// <returns>0; -1 with <see cref="LastError"/> 10 when the directory buffer was supplied by the caller, 21 when the write-back fails, 14 when the directory cannot be read</returns>
    // orig: sub_33D56 exe 0x29156 matched
    public int ReloadDirectory(OpenGffArchive archive)
    {
        var error = archive.Reload();
        return error == 0 ? 0 : Fail(error);
    }

    /// <summary>Writes an archive back to its file when it is dirty (the header, then the directory, then a commit) and clears its dirty mark.</summary>
    /// <returns>0; -1 with <see cref="LastError"/> 21 when a seek, a write or the commit fails (the archive then stays dirty)</returns>
    // orig: gff_flush sub_33ED5 exe 0x292D5 matched (the unpublished byte-exact C reconstruction)
    public int Flush(OpenGffArchive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        return archive.Flush() ? 0 : Fail(ErrorWrite);
    }

    private int Fail(int error)
    {
        LastError = error;
        return -1;
    }
}
