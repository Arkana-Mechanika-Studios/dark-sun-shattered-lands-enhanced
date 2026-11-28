namespace DarkSun.Content.Graphics;

/// <summary>One VGA DAC colour: red, green and blue, each 0..63.</summary>
public readonly record struct VgaColor(byte Red, byte Green, byte Blue)
{
    public const byte Max = 63;
}

/// <summary>
/// A 256-colour VGA palette, as stored in "PAL " and CPAL chunks: 768 bytes, three 6-bit values per colour.
/// </summary>
// orig: format (the maintainers' notes (not published) types); every installed palette (12) is 768 bytes with values 0..63; tests: PaletteTests
// orig: region N is drawn with GPLDATA.GFF "PAL "/N: sub_31ADB reads PAL/region and keeps the palette on a miss (WorldRenderer)
public sealed class Palette
{
    public const int Colors = 256;
    public const int Size = Colors * 3;
    public static readonly Gff.GffTag PaletteType = Gff.GffTag.Parse("PAL ");
    public static readonly Gff.GffTag StillPaletteType = Gff.GffTag.Parse("CPAL");
    public const int ResourcePaletteId = 1000;

    private readonly VgaColor[] _colors;

    private Palette(VgaColor[] colors) => _colors = colors;

    public IReadOnlyList<VgaColor> Entries => _colors;

    public VgaColor this[int index] => _colors[index];

    public static Palette Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != Size)
        {
            throw new InvalidDataException($"A palette has {Size} bytes, not {bytes.Length}.");
        }
        var colors = new VgaColor[Colors];
        for (var i = 0; i < Colors; i++)
        {
            var (r, g, b) = (bytes[3 * i], bytes[3 * i + 1], bytes[3 * i + 2]);
            if (r > VgaColor.Max || g > VgaColor.Max || b > VgaColor.Max)
            {
                throw new InvalidDataException($"Palette colour {i} is outside the VGA range 0..63.");
            }
            colors[i] = new VgaColor(r, g, b);
        }
        return new Palette(colors);
    }

    public byte[] ToBytes()
    {
        var bytes = new byte[Size];
        for (var i = 0; i < Colors; i++)
        {
            (bytes[3 * i], bytes[3 * i + 1], bytes[3 * i + 2]) = (_colors[i].Red, _colors[i].Green, _colors[i].Blue);
        }
        return bytes;
    }
}
