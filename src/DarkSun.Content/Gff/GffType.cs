namespace DarkSun.Content.Gff;

/// <summary>One chunk of an archive: where its bytes are.</summary>
public readonly record struct GffChunk(GffTag Type, int Id, uint Offset, uint Length);

/// <summary>An ordinary directory record: a chunk listed directly with its location.</summary>
public readonly record struct GffEntry(int Id, uint Offset, uint Length);

/// <summary>A run of consecutive ids in a segmented type.</summary>
public readonly record struct GffRun(int FirstId, uint Count);

/// <summary>
/// One type of the archive directory. Ordinary types list every chunk; segmented types (the high
/// bit of the count set) list runs of ids whose locations are pairs in an index chunk of type GFFI.
/// </summary>
public abstract record GffType(GffTag Tag);

/// <summary>A type whose directory lists every chunk of the type (id, offset and length) directly.</summary>
public sealed record OrdinaryGffType(GffTag Tag, IReadOnlyList<GffEntry> Entries) : GffType(Tag);

/// <summary>A type whose chunks are listed as runs of ids; each id's offset and length is a pair in the type's GFFI index chunk.</summary>
/// <param name="Count">the count field without its segmented flag</param>
/// <param name="Leading">the segmented header's first dword; the reader does not use it</param>
/// <param name="IndexChunkId">id of the GFFI chunk that holds this type's (offset, length) pairs</param>
// UNCERTAIN: the role of Leading is not established (gff_segment_chunk sub_34C09 exe 0x2A009 does not read it).
public sealed record SegmentedGffType(GffTag Tag, uint Count, uint Leading, int IndexChunkId, IReadOnlyList<GffRun> Runs)
    : GffType(Tag);
