using System.Buffers.Binary;

namespace DarkSun.Content.Gff;

/// <summary>
/// The archive directory: a u32 offset of the type list and a u32 offset of the free list (both
/// relative to the directory), the type list (u16 count, then the types), and the free list. Bytes the
/// model does not interpret (gaps, the free list) are kept verbatim so the directory encodes back exactly.
/// </summary>
// orig: gff_find_type sub_350D6 exe 0x2A4D6 matched (type walk: ordinary records 8 + 12 * count, segmented 8 + 12 + 8 * runs);
// gff_flush sub_33ED5 exe 0x292D5 matched (writes the header and the directory back); tests: InstalledArchiveTests
// UNCERTAIN: the free list is kept verbatim; every installed archive has an empty one (u16 count 0).
internal sealed class GffDirectory
{
    private const uint SegmentedFlag = 0x8000_0000;

    /// <summary>The mask of a type record's count field without the segmented flag.</summary>
    internal const uint CountMask = ~SegmentedFlag;

    /// <summary>Whether a type record's count field marks a segmented type (the flag bit is set).</summary>
    // orig: gff_is_segmented sub_34FC8 exe 0x2A3C8 matched
    // DIVERGENCE: the original also answers false for a null type header; a type is always present here.
    internal static bool IsSegmented(uint rawCount) => (rawCount & SegmentedFlag) != 0;

    private readonly byte[] _leadingGap;   // between the two offsets and the type list
    private readonly byte[] _trailingGap;  // between the type list and the free list
    private readonly byte[] _freeList;     // u16 count and its records (empty in every file seen: count 0)

    private GffDirectory(uint typeListOffset, uint freeListOffset, byte[] leadingGap, IReadOnlyList<GffType> types,
        byte[] trailingGap, byte[] freeList)
    {
        TypeListOffset = typeListOffset;
        FreeListOffset = freeListOffset;
        _leadingGap = leadingGap;
        Types = types;
        _trailingGap = trailingGap;
        _freeList = freeList;
    }

    public uint TypeListOffset { get; }
    public uint FreeListOffset { get; }
    public IReadOnlyList<GffType> Types { get; }

    public static GffDirectory Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 10)
        {
            throw new InvalidDataException("GFF directory too short.");
        }
        var typeListOffset = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        var freeListOffset = BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]);
        if (typeListOffset < 8 || freeListOffset > bytes.Length || typeListOffset + 2 > freeListOffset)
        {
            throw new InvalidDataException("GFF directory offsets out of range.");
        }
        var at = (int)typeListOffset;
        var count = BinaryPrimitives.ReadUInt16LittleEndian(bytes[at..]);
        at += 2;
        var types = new List<GffType>(count);
        for (var i = 0; i < count; i++)
        {
            Need(bytes, at, 8);
            var tag = GffTag.Read(bytes[at..]);
            var raw = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(at + 4)..]);
            at += 8;
            if (!IsSegmented(raw))
            {
                Need(bytes, at, 12L * raw);
                var entries = new GffEntry[raw];
                for (var k = 0; k < raw; k++, at += 12)
                {
                    entries[k] = new GffEntry(BinaryPrimitives.ReadInt32LittleEndian(bytes[at..]),
                        BinaryPrimitives.ReadUInt32LittleEndian(bytes[(at + 4)..]),
                        BinaryPrimitives.ReadUInt32LittleEndian(bytes[(at + 8)..]));
                }
                types.Add(new OrdinaryGffType(tag, entries));
            }
            else
            {
                Need(bytes, at, 12);
                var leading = BinaryPrimitives.ReadUInt32LittleEndian(bytes[at..]);
                var indexId = BinaryPrimitives.ReadInt32LittleEndian(bytes[(at + 4)..]);
                var runCount = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(at + 8)..]);
                at += 12;
                Need(bytes, at, 8L * runCount);
                var runs = new GffRun[runCount];
                for (var k = 0; k < runCount; k++, at += 8)
                {
                    runs[k] = new GffRun(BinaryPrimitives.ReadInt32LittleEndian(bytes[at..]),
                        BinaryPrimitives.ReadUInt32LittleEndian(bytes[(at + 4)..]));
                }
                types.Add(new SegmentedGffType(tag, raw & ~SegmentedFlag, leading, indexId, runs));
            }
        }
        if (at > freeListOffset)
        {
            throw new InvalidDataException("GFF type list overlaps the free list.");
        }
        return new GffDirectory(typeListOffset, freeListOffset, bytes[8..(int)typeListOffset].ToArray(), types,
            bytes[at..(int)freeListOffset].ToArray(), bytes[(int)freeListOffset..].ToArray());
    }

    public byte[] Encode()
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write(TypeListOffset);
        w.Write(FreeListOffset);
        w.Write(_leadingGap);
        w.Write(checked((ushort)Types.Count));
        foreach (var type in Types)
        {
            w.Write(type.Tag.Value);
            switch (type)
            {
                case OrdinaryGffType ordinary:
                    w.Write((uint)ordinary.Entries.Count);
                    foreach (var e in ordinary.Entries)
                    {
                        w.Write(e.Id);
                        w.Write(e.Offset);
                        w.Write(e.Length);
                    }
                    break;
                case SegmentedGffType segmented:
                    w.Write(segmented.Count | SegmentedFlag);
                    w.Write(segmented.Leading);
                    w.Write(segmented.IndexChunkId);
                    w.Write((uint)segmented.Runs.Count);
                    foreach (var run in segmented.Runs)
                    {
                        w.Write(run.FirstId);
                        w.Write(run.Count);
                    }
                    break;
            }
        }
        w.Write(_trailingGap);
        w.Write(_freeList);
        w.Flush();
        return stream.ToArray();
    }

    /// <summary>A directory for a new archive: ordinary types only, type list at 8, empty free list.</summary>
    public static GffDirectory Create(IReadOnlyList<GffType> types)
    {
        var typeList = 2 + types.Sum(t => t is OrdinaryGffType o ? 8 + 12 * o.Entries.Count
            : throw new ArgumentException("New archives hold ordinary types only.", nameof(types)));
        return new GffDirectory(8, (uint)(8 + typeList), [], types, [], [0, 0]);
    }

    private static void Need(ReadOnlySpan<byte> bytes, int at, long length)
    {
        if (at + length > bytes.Length)
        {
            throw new InvalidDataException("GFF directory truncated.");
        }
    }
}
