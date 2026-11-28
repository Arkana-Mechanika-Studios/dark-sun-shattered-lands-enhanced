namespace DarkSun.Core.Objects;

/// <summary>The five kinds of record an object handle can name.</summary>
public enum ObjectKind : byte
{
    None = 0,
    Item = 1,
    Combatant = 2,
    Name = 3,
    Character = 4,
    ItemTemplate = 5,
}

/// <summary>
/// Where each of the 99 object fields lies in each kind's record, and its type code: the table the game loads from
/// GPLX/1. Type codes below 0x10 are references (a record index of that kind), 0x10/0x11 signed bytes, 0x12, 0x13,
/// 0x15 and 0x16 signed words, 0x14 a signed long, and 0x80 + n an inline field of n bytes.
/// </summary>
// orig: GPLX/1 copied at start (exe 0x6A3B0): 5 x 99 word offsets to DS:4D7A, 99 type codes to DS:537A, 5 strides
// to 4356:53F7; the offset lookup exe 0x1F6D4; widths by type code DS:01C2
public sealed class ObjectLayout
{
    /// <summary>The number of object fields (0 to 98).</summary>
    public const int FieldCount = 99;

    /// <summary>The number of record kinds with a layout (items, combatants, characters, the other two pools).</summary>
    public const int Kinds = 5;

    /// <summary>The offset a kind returns for a field it does not have.</summary>
    public const int Unavailable = -1;

    /// <summary>The type-code bit that marks an inline field; the low bits are its length in bytes.</summary>
    public const byte Inline = 0x80;

    /// <summary>The words of one object traversal descriptor: 16 field ids, then the highest index in use.</summary>
    public const int EdgeWords = 17;

    private const int EdgeSlots = EdgeWords - 1;

    private readonly short[] _offsets;
    private readonly byte[] _types;
    private readonly int[] _strides;
    private readonly short[] _edges;

    /// <param name="offsets">5 x 99 field offsets, kind 1 first (-1: the kind has no such field)</param>
    /// <param name="types">the 99 type codes</param>
    /// <param name="strides">the 5 record sizes, kind 1 first</param>
    /// <param name="edges">the 5 traversal descriptors, kind 1 first (16 field ids and the highest index in use each);
    /// none when omitted</param>
    public ObjectLayout(short[] offsets, byte[] types, int[] strides, short[]? edges = null)
    {
        ArgumentNullException.ThrowIfNull(offsets);
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(strides);
        if (offsets.Length != Kinds * FieldCount || types.Length != FieldCount || strides.Length != Kinds)
        {
            throw new ArgumentException("An object layout has 5 x 99 offsets, 99 types and 5 strides.");
        }
        if (edges is not null && edges.Length != Kinds * EdgeWords)
        {
            throw new ArgumentException("An object layout has 5 traversal descriptors of 17 words.", nameof(edges));
        }
        (_offsets, _types, _strides) = (offsets, types, strides);
        _edges = edges ?? new short[Kinds * EdgeWords];
    }

    /// <summary>A field's offset in a kind's record, or -1.</summary>
    // orig: sub_2A2D4 exe 0x1F6D4
    public int Offset(ObjectKind kind, int field) => kind is >= ObjectKind.Item and <= ObjectKind.ItemTemplate && field is >= 0 and < FieldCount
        ? _offsets[((int)kind - 1) * FieldCount + field]
        : Unavailable;

    /// <summary>A field's type code.</summary>
    // DIVERGENCE: the original indexes its type table with any field number; one past the 99 entries is refused here.
    public byte Type(int field) => field is >= 0 and < FieldCount ? _types[field]
        : throw new ArgumentOutOfRangeException(nameof(field), field, "Object fields are numbered 0 to 98.");

    /// <summary>The size in bytes of one record of a kind.</summary>
    public int Stride(ObjectKind kind) => _strides[(int)kind - 1];

    /// <summary>
    /// The field of a kind's traversal descriptor at an index (0..15): the field whose value names another object
    /// the graph walk follows from this one; 0 for none. The "no object" kind has no descriptor.
    /// </summary>
    // orig: DS:517A + (kind - 1) * 34 + 2 * index (the walker exe 0xDC15 uses kind * 34 + 0x5158)
    // UNCERTAIN: the original also indexes kind 0, whose row is the 34 bytes before the descriptors (not in GPLX/1);
    // no edges are assumed for it
    public int Edge(ObjectKind kind, int index) => kind is >= ObjectKind.Item and <= ObjectKind.ItemTemplate && index is >= 0 and < EdgeSlots
        ? _edges[((int)kind - 1) * EdgeWords + index]
        : 0;

    /// <summary>The highest index of a kind's traversal descriptor in use (0 for the "no object" kind).</summary>
    // orig: DS:517A + (kind - 1) * 34 + 32 (exe 0xDC15 reads kind * 34 + 0x5178)
    public int HighestEdge(ObjectKind kind) => kind is >= ObjectKind.Item and <= ObjectKind.ItemTemplate
        ? _edges[((int)kind - 1) * EdgeWords + EdgeSlots]
        : 0;

    /// <summary>Whether a type code is a reference: a record index of the kind the code names (codes below 0x10).</summary>
    public static bool IsReference(byte type) => type < FirstValueType;

    /// <summary>The first type code that is a plain value, not a reference.</summary>
    public const byte FirstValueType = 0x10;

    /// <summary>How many bytes a type code reads and writes (inline fields: their length).</summary>
    // orig: the width table DS:01C2
    // UNCERTAIN: codes 0x17..0x7F have no established width and occur in no installed field; read as one byte here
    public static int Width(byte type) => type switch
    {
        >= Inline => type - Inline,
        < FirstValueType or 0x12 or 0x13 or 0x15 or 0x16 => 2,
        0x14 => 4,
        _ => 1,
    };
}
