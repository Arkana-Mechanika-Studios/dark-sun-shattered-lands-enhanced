using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Presentation;

namespace DarkSun.Host.Headless;

/// <summary>Writes one decoded image frame as a PNG, coloured with a palette (6-bit VGA values scaled to 8 bits).</summary>
internal static class ImageCommand
{
    public static int Run(string[] a)
    {
        var folder = GameDirectory.Locate() ?? "";
        var archive = GameFiles.Open(folder, a[0]);
        var bitmap = Bitmap.Read(archive.ReadChunk(GffTag.Parse(a[1].PadRight(4)), int.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture))
            ?? throw new InvalidDataException($"{a[0]} has no {a[1]}/{a[2]}."));
        var frame = bitmap.Frame(int.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture))
            ?? throw new InvalidDataException($"{a[1]}/{a[2]} has no frame {a[3]}.");
        var palettes = GameFiles.Open(folder, a[4]);
        var palette = Palette.Read(palettes.ReadChunk(Palette.PaletteType, int.Parse(a[5], System.Globalization.CultureInfo.InvariantCulture))
            ?? throw new InvalidDataException($"{a[4]} has no palette {a[5]}."));
        var image = frame.ToImage();
        var canvas = new IndexedCanvas(image.Width, image.Height);
        canvas.Draw(image, 0, 0, mirrored: false);
        PngWriter.WriteArgb(a[6], image.Width, image.Height, canvas.ToArgb(palette));
        Console.WriteLine($"{a[6]}: {image.Width}x{image.Height}");
        return 0;
    }

}
