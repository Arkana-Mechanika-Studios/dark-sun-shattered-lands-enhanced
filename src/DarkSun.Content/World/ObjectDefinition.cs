using System.Buffers.Binary;
using DarkSun.Content.Gff;

namespace DarkSun.Content.World;

/// <summary>
/// An object definition (an OJFF chunk of SEGOBJEX.GFF, 16 bytes): flags, a drawing offset, a default position, the
/// sprite (a BMP chunk of the same archive, 0: none) and the script (an SCMD chunk, 0: none). ETAB placements name
/// these by id.
/// </summary>
// orig: OJFF read by sub_31735 exe 0x26B35 and sub_2F087 exe 0x24487; tests: ObjectTests
// UNCERTAIN: the 16-byte layout is read by the two routines above, the field names are descriptive and
// checked only by their use in placement and drawing; every installed definition is 16 bytes and names an existing sprite.
public readonly record struct ObjectDefinition(ushort Flags, short XOffset, short YOffset, ushort X, ushort Y, sbyte Z,
    byte ObjectIndex, ushort BitmapId, ushort ScriptId)
{
    public static readonly GffTag DefinitionType = GffTag.Parse("OJFF");
    public const int Size = 16;

    public static ObjectDefinition Read(ReadOnlySpan<byte> b)
    {
        if (b.Length != Size)
        {
            throw new InvalidDataException($"An object definition has {Size} bytes, not {b.Length}.");
        }
        return new ObjectDefinition(BinaryPrimitives.ReadUInt16LittleEndian(b), BinaryPrimitives.ReadInt16LittleEndian(b[2..]),
            BinaryPrimitives.ReadInt16LittleEndian(b[4..]), BinaryPrimitives.ReadUInt16LittleEndian(b[6..]),
            BinaryPrimitives.ReadUInt16LittleEndian(b[8..]), (sbyte)b[10], b[11],
            BinaryPrimitives.ReadUInt16LittleEndian(b[12..]), BinaryPrimitives.ReadUInt16LittleEndian(b[14..]));
    }

    /// <summary>Every object definition of an archive, by id.</summary>
    public static IReadOnlyDictionary<int, ObjectDefinition> ReadAll(GffArchive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        return archive.Chunks(DefinitionType).ToDictionary(c => c.Id, c => Read(archive.Read(c)));
    }
}
