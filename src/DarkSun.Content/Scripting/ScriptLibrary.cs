using System.Buffers.Binary;
using DarkSun.Content.Gff;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Content.Scripting;

/// <summary>The game's scripts in GPLDATA.GFF: GPL chunks (type 1) and MAS chunks (type 2), by chunk number.</summary>
// orig: vm_cache_chunk exe 0x9D25 matched (tags "GPL " and "MAS "; chunk -1 and other types are not found)
public sealed class ScriptLibrary(GffArchive archive) : IScriptLibrary
{
    public static readonly GffTag GplType = GffTag.Parse("GPL ");
    public static readonly GffTag MasType = GffTag.Parse("MAS ");
    public static readonly GffTag ExtraType = GffTag.Parse("GPLX");
    private const int FieldTypesOffset = 0x3DE;
    private const int StridesOffset = 0x441;
    private const int EdgesOffset = 0x44B;

    public byte[]? Load(int chunk, int type) => chunk == -1 ? null : type switch
    {
        ScriptMachine.Gpl => archive.ReadChunk(GplType, chunk),
        ScriptMachine.Mas => archive.ReadChunk(MasType, chunk),
        _ => null,
    };

    /// <summary>The object field type table (the 99 type bytes of GPLX/1), which decides Search's operands.</summary>
    public byte[] FieldTypes() => [.. Enumerable.Range(0, ObjectLayout.FieldCount).Select(ReadObjectLayout().Type)];

    /// <summary>
    /// The object layout in GPLX/1: 5 x 99 little-endian field offsets (kind 1 first), 99 type codes, 5 record
    /// strides, 5 object traversal descriptors; the game copies it to DS:4D7A, DS:537A and 4356:53F7 at start.
    /// </summary>
    // orig: exe 0x6A3B0 (GPLX/1: 0x3DE bytes to DS:4D7A, 0x63 to DS:537A, 10 to 4356:53F7, 0xAA to DS:517A)
    public ObjectLayout ReadObjectLayout()
    {
        var extra = archive.ReadChunk(ExtraType, 1);
        if (extra is null || extra.Length < EdgesOffset + 2 * ObjectLayout.Kinds * ObjectLayout.EdgeWords)
        {
            throw new InvalidDataException("GPLDATA.GFF has no complete GPLX/1 object layout.");
        }
        var offsets = new short[ObjectLayout.Kinds * ObjectLayout.FieldCount];
        for (var i = 0; i < offsets.Length; i++)
        {
            offsets[i] = BinaryPrimitives.ReadInt16LittleEndian(extra.AsSpan(2 * i));
        }
        var strides = new int[ObjectLayout.Kinds];
        for (var k = 0; k < strides.Length; k++)
        {
            strides[k] = BinaryPrimitives.ReadInt16LittleEndian(extra.AsSpan(StridesOffset + 2 * k));
        }
        var edges = new short[ObjectLayout.Kinds * ObjectLayout.EdgeWords];
        for (var i = 0; i < edges.Length; i++)
        {
            edges[i] = BinaryPrimitives.ReadInt16LittleEndian(extra.AsSpan(EdgesOffset + 2 * i));
        }
        return new ObjectLayout(offsets, extra.AsSpan(FieldTypesOffset, ObjectLayout.FieldCount).ToArray(), strides, edges);
    }
}
