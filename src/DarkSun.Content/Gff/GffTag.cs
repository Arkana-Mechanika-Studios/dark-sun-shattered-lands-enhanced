using System.Buffers.Binary;
using System.Text;

namespace DarkSun.Content.Gff;

/// <summary>A four-character GFF type tag ("TEXT", "SAVE", "PAL "), stored in file order.</summary>
public readonly record struct GffTag(uint Value)
{
    public static GffTag Parse(string name)
    {
        if (name.Length != 4)
        {
            throw new ArgumentException("A GFF tag has four characters.", nameof(name));
        }
        return new GffTag(BinaryPrimitives.ReadUInt32LittleEndian(Encoding.Latin1.GetBytes(name)));
    }

    public static GffTag Read(ReadOnlySpan<byte> bytes) => new(BinaryPrimitives.ReadUInt32LittleEndian(bytes));

    public void Write(Span<byte> bytes) => BinaryPrimitives.WriteUInt32LittleEndian(bytes, Value);

    public override string ToString()
    {
        Span<byte> bytes = stackalloc byte[4];
        Write(bytes);
        return Encoding.Latin1.GetString(bytes);
    }

    /// <summary>The archive's own index chunks, which locate the chunks of segmented types.</summary>
    public static readonly GffTag Index = Parse("GFFI");
}
