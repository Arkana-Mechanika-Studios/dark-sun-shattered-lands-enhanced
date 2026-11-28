using System.Buffers.Binary;
using DarkSun.Core;

namespace DarkSun.Content.Gff;

/// <summary>The 28-byte archive header.</summary>
// UNCERTAIN: Flags (+20) and Extra (+24) are kept as read; their roles are not established
// (0 / 1 in most installed archives, 8 / 7 in CHARSAVE.GFF, 0 / 3 in the RGNxx.GFF regions).
public readonly record struct GffHeader(GffTag Magic, uint Version, uint DataStart, uint DirectoryOffset,
    uint DirectoryLength, uint Flags, uint Extra)
{
    public const int Size = 28;
    public static readonly GffTag ArchiveMagic = GffTag.Parse("GFFI");

    public static GffHeader Read(ReadOnlySpan<byte> bytes) => new(
        GffTag.Read(bytes),
        BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]),
        BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]),
        BinaryPrimitives.ReadUInt32LittleEndian(bytes[12..]),
        BinaryPrimitives.ReadUInt32LittleEndian(bytes[16..]),
        BinaryPrimitives.ReadUInt32LittleEndian(bytes[20..]),
        BinaryPrimitives.ReadUInt32LittleEndian(bytes[24..]));

    public void Write(Span<byte> bytes)
    {
        Magic.Write(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[4..], Version);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[8..], DataStart);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[12..], DirectoryOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[16..], DirectoryLength);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[20..], Flags);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[24..], Extra);
    }
}

/// <summary>
/// A GFF archive (RESOURCE.GFF, RGNxx.GFF, DARKSAVE.GFF ...): header, directory and payload.
/// Parsing keeps every byte, so <see cref="ToBytes"/> gives back the file it was read from; the directory
/// itself is rebuilt from the parsed model, so that equality checks the model, not a copy.
/// the maintainers' notes (not published) ("GFF directory and file roles") and the maintainers' notes (not published) describe the format.
/// </summary>
// orig: gff_find_type sub_350D6 exe 0x2A4D6 matched; gff_find_chunk sub_3524E exe 0x2A64E matched; tests: GffArchiveTests, InstalledArchiveTests
// DIVERGENCE: the original trusts the header and directory; parsing rejects archives whose directory or chunks lie
// outside the file (InvalidDataException) instead of reading past them.
// orig: sub_34ACE exe 0x29ECE (mapped by the gap audit: this reproduces it)
public sealed class GffArchive
{
    private readonly byte[] _file;
    private readonly GffDirectory _directory;

    private GffArchive(byte[] file, GffHeader header, GffDirectory directory)
    {
        _file = file;
        Header = header;
        _directory = directory;
    }

    public GffHeader Header { get; }

    public IReadOnlyList<GffType> Types => _directory.Types;

    public static GffArchive Parse(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file.Length < GffHeader.Size)
        {
            throw new InvalidDataException("Shorter than a GFF header.");
        }
        var span = file.AsSpan();
        var header = GffHeader.Read(span);
        if (header.Magic != GffHeader.ArchiveMagic)
        {
            throw new InvalidDataException($"Not a GFF archive (magic {header.Magic}).");
        }
        if ((ulong)header.DirectoryOffset + header.DirectoryLength > (ulong)file.Length)
        {
            throw new InvalidDataException("The directory lies outside the file.");
        }
        var directory = GffDirectory.Decode(span.Slice((int)header.DirectoryOffset, (int)header.DirectoryLength));
        return new GffArchive(file, header, directory);
    }

    /// <summary>The file again: header and directory encoded from the model, every other byte as read.</summary>
    public byte[] ToBytes()
    {
        var bytes = (byte[])_file.Clone();
        var span = bytes.AsSpan();
        Header.Write(span);
        var directory = _directory.Encode();
        if (directory.Length != Header.DirectoryLength)
        {
            throw new InvalidOperationException("The directory model does not encode to its original length.");
        }
        directory.CopyTo(span[(int)Header.DirectoryOffset..]);
        return bytes;
    }

    /// <summary>Every chunk of a type, in directory order (segmented types: run by run).</summary>
    public IEnumerable<GffChunk> Chunks(GffTag type)
    {
        foreach (var t in Types)
        {
            if (t.Tag != type)
            {
                continue;
            }
            switch (t)
            {
                case OrdinaryGffType ordinary:
                    foreach (var e in ordinary.Entries)
                    {
                        yield return new GffChunk(type, e.Id, e.Offset, e.Length);
                    }
                    break;
                case SegmentedGffType segmented:
                    foreach (var run in segmented.Runs)
                    {
                        for (var k = 0u; k < run.Count; k++)
                        {
                            if (TryFind(type, run.FirstId + (int)k, out var chunk))
                            {
                                yield return chunk;
                            }
                        }
                    }
                    break;
            }
        }
    }

    // orig: gff_find_chunk sub_3524E exe 0x2A64E matched; tests: GffArchiveTests
    public bool TryFind(GffTag type, int id, out GffChunk chunk)
    {
        foreach (var t in Types)
        {
            if (t.Tag != type)
            {
                continue;
            }
            if (t is OrdinaryGffType ordinary)
            {
                foreach (var e in ordinary.Entries)
                {
                    if (e.Id == id)
                    {
                        chunk = new GffChunk(type, id, e.Offset, e.Length);
                        return true;
                    }
                }
            }
            else if (t is SegmentedGffType segmented && TryResolve(segmented, id, out chunk))
            {
                return true;
            }
        }
        chunk = default;
        return false;
    }

    /// <summary>
    /// A segmented id: the runs before it give its position k in the type's index chunk, whose
    /// (offset, length) pair sits at index offset + 4 + 8k. Runs are searched in order and the search
    /// stops at the first run that starts after the id, as the original does.
    /// </summary>
    // orig: gff_segment_chunk sub_34C09 exe 0x2A009 matched; tests: GffArchiveTests (SegmentedIdsResolveThroughTheIndexChunk)
    // C: the run search is signed (ids are int32) and stops at the first run that starts after the id.
    private bool TryResolve(SegmentedGffType type, int id, out GffChunk chunk)
    {
        chunk = default;
        var preceding = 0L;
        foreach (var run in type.Runs)
        {
            if (id < run.FirstId)
            {
                return false;
            }
            if (id - (long)run.FirstId < run.Count)
            {
                if (!TryFind(GffTag.Index, type.IndexChunkId, out var index))
                {
                    return false;
                }
                var at = index.Offset + 4L + 8L * (preceding + id - run.FirstId);
                if (at + 8 > _file.Length)
                {
                    throw new InvalidDataException($"Index chunk of {type.Tag} is shorter than its runs.");
                }
                var pair = _file.AsSpan((int)at, 8);
                chunk = new GffChunk(type.Tag, id, BinaryPrimitives.ReadUInt32LittleEndian(pair),
                    BinaryPrimitives.ReadUInt32LittleEndian(pair[4..]));
                return true;
            }
            preceding += run.Count;
        }
        return false;
    }

    // orig: gff_read_range sub_34DA6 exe 0x2A1A6 matched (whole-chunk read); tests: InstalledArchiveTests
    // DIVERGENCE: only whole chunks are read; the original's start/length range, its -1 "whole chunk" sentinel and
    // its allocate-or-reuse destination belong to the callers that need them and are reproduced there.
    public ReadOnlySpan<byte> Read(GffChunk chunk)
    {
        // test-only observation (a tool of the maintainers (not published)); a null check when nothing observes
        if (Exercise.Observer is { } observe)
        {
            observe("gff", $"{Header.DataStart:x}.{Header.DirectoryOffset:x}.{Header.DirectoryLength:x}.{Header.Flags}.{Header.Extra}|{chunk.Type}|{chunk.Id}");
        }
        if ((ulong)chunk.Offset + chunk.Length > (ulong)_file.Length)
        {
            throw new InvalidDataException($"Chunk {chunk.Type}/{chunk.Id} lies outside the file.");
        }
        return _file.AsSpan((int)chunk.Offset, (int)chunk.Length);
    }

    public byte[]? ReadChunk(GffTag type, int id) => TryFind(type, id, out var chunk) ? Read(chunk).ToArray() : null;
}
