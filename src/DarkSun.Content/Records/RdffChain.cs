using System.Buffers.Binary;

namespace DarkSun.Content.Records;

/// <summary>
/// One record of an RDFF chain: a ten-byte header (action, block, type, index, source, length) and its bytes.
/// Type 1 is an item (21 bytes), 2 a combatant (58), 4 a character (71); action -1 ends the chain.
/// </summary>
/// <param name="EndLength">the length field of an end record, which has no payload: SEGOBJEX.GFF end records often
/// carry a stale length (21), kept so the chain writes back exactly</param>
// UNCERTAIN: the header field names other than length are descriptive: the original's reader is not yet traced, only the 10-byte layout and the chain end are seen in the data.
public sealed record RdffRecord(sbyte Action, sbyte Block, short Type, short Index, short Source, byte[] Payload, short EndLength = 0)
{
    public const int HeaderSize = 10;
    public const sbyte EndAction = -1;
    public const short ItemType = 1;
    public const short CombatantType = 2;
    public const short CharacterType = 4;
}

/// <summary>A CHAR chunk of CHARSAVE.GFF: a chain of RDFF records ending with an action -1 record.</summary>
// orig: CHAR chain layout; tests: CharacterSaveTests
public static class RdffChain
{
    public static IReadOnlyList<RdffRecord> Parse(ReadOnlySpan<byte> bytes)
    {
        var records = new List<RdffRecord>();
        var at = 0;
        while (true)
        {
            if (at + RdffRecord.HeaderSize > bytes.Length)
            {
                throw new InvalidDataException("RDFF chain ends without an end record.");
            }
            var header = bytes[at..];
            var length = BinaryPrimitives.ReadInt16LittleEndian(header[8..]);
            if ((sbyte)header[0] == RdffRecord.EndAction)
            {
                // the end record has no payload, whatever its length field says
                records.Add(new RdffRecord(RdffRecord.EndAction, (sbyte)header[1], BinaryPrimitives.ReadInt16LittleEndian(header[2..]),
                    BinaryPrimitives.ReadInt16LittleEndian(header[4..]), BinaryPrimitives.ReadInt16LittleEndian(header[6..]), [], length));
                at += RdffRecord.HeaderSize;
                break;
            }
            if (length < 0 || at + RdffRecord.HeaderSize + length > bytes.Length)
            {
                throw new InvalidDataException($"RDFF record at {at} has an invalid length {length}.");
            }
            var record = new RdffRecord((sbyte)header[0], (sbyte)header[1],
                BinaryPrimitives.ReadInt16LittleEndian(header[2..]), BinaryPrimitives.ReadInt16LittleEndian(header[4..]),
                BinaryPrimitives.ReadInt16LittleEndian(header[6..]),
                bytes.Slice(at + RdffRecord.HeaderSize, length).ToArray());
            records.Add(record);
            at += RdffRecord.HeaderSize + length;
        }
        if (at != bytes.Length)
        {
            throw new InvalidDataException($"{bytes.Length - at} bytes follow the RDFF end record.");
        }
        return records;
    }

    public static byte[] Encode(IEnumerable<RdffRecord> records)
    {
        using var stream = new MemoryStream();
        Span<byte> header = stackalloc byte[RdffRecord.HeaderSize];
        foreach (var r in records)
        {
            header[0] = (byte)r.Action;
            header[1] = (byte)r.Block;
            BinaryPrimitives.WriteInt16LittleEndian(header[2..], r.Type);
            BinaryPrimitives.WriteInt16LittleEndian(header[4..], r.Index);
            BinaryPrimitives.WriteInt16LittleEndian(header[6..], r.Source);
            BinaryPrimitives.WriteInt16LittleEndian(header[8..], r.Action == RdffRecord.EndAction ? r.EndLength : checked((short)r.Payload.Length));
            stream.Write(header);
            stream.Write(r.Payload);
        }
        return stream.ToArray();
    }
}
