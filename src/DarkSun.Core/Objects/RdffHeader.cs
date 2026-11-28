using System.Buffers.Binary;

namespace DarkSun.Core.Objects;

/// <summary>
/// The ten-byte header in front of every record of an RDFF resource (and of the object graph the game builds before it
/// releases one): operation, parent entry, pool kind, pool index, the property that attaches the record to its parent and
/// the payload length. A view over the bytes, so a writer changes the buffer it was made on.
/// </summary>
// orig: the maintainers' notes (not published); the header the record copier sub_71CA2 exe 0x68732 updates
// at +4 and the graph collector sub_2BACD exe 0x20ECD writes
public readonly ref struct RdffHeader
{
    public const int Size = 10;

    private readonly Span<byte> _bytes;

    public RdffHeader(Span<byte> bytes) => _bytes = bytes;

    /// <summary>The operation value that ends a resource's record list.</summary>
    public const byte EndOperation = 0xFF;

    /// <summary>The operation: 1 root, 2 allocated child, 3 reference child, 4 item-chain insertion, 0xFF the end.</summary>
    public byte Operation
    {
        get => _bytes[0];
        set => _bytes[0] = value;
    }

    /// <summary>The entry of the temporary creation map (or graph) this record hangs from.</summary>
    public sbyte Parent
    {
        get => (sbyte)_bytes[1];
        set => _bytes[1] = (byte)value;
    }

    /// <summary>The pool kind as the one byte catalog entries keep.</summary>
    public byte KindByte => _bytes[2];

    /// <summary>The pool kind as the header's word; a character record is told from a bare reference by the whole word.</summary>
    public ushort Kind
    {
        get => BinaryPrimitives.ReadUInt16LittleEndian(_bytes[2..]);
        set => BinaryPrimitives.WriteUInt16LittleEndian(_bytes[2..], value);
    }

    /// <summary>The record's pool index: the source's before it is copied, the new record's after.</summary>
    public short Index
    {
        get => BinaryPrimitives.ReadInt16LittleEndian(_bytes[4..]);
        set => BinaryPrimitives.WriteInt16LittleEndian(_bytes[4..], value);
    }

    /// <summary>The object property (a GPLX field) that attaches the record to its parent.</summary>
    public short Property
    {
        get => BinaryPrimitives.ReadInt16LittleEndian(_bytes[6..]);
        set => BinaryPrimitives.WriteInt16LittleEndian(_bytes[6..], value);
    }

    /// <summary>The payload bytes that follow the header.</summary>
    public ushort PayloadSize
    {
        get => BinaryPrimitives.ReadUInt16LittleEndian(_bytes[8..]);
        set => BinaryPrimitives.WriteUInt16LittleEndian(_bytes[8..], value);
    }
}
