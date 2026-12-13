using DarkSun.Content.Graphics;

namespace DarkSun.Presentation;

/// <summary>A canvas of palette indices with a coverage mask, drawn into with indexed images.</summary>
public sealed class IndexedCanvas(int width, int height)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public byte[] Pixels { get; } = new byte[width * height];
    public bool[] Covered { get; } = new bool[width * height];

    /// <summary>Draws an image's covered pixels with its top-left corner at (left, top), clipped to the canvas.</summary>
    public void Draw(IndexedImage image, int left, int top, bool mirrored) => Draw(image, left, top, mirrored, 0, 0, Width - 1, Height - 1);

    /// <summary>Draws an image's covered pixels with its top-left corner at (left, top), clipped to the canvas and to a rectangle of it (edges included).</summary>
    public void Draw(IndexedImage image, int left, int top, bool mirrored, int clipLeft, int clipTop, int clipRight, int clipBottom)
    {
        ArgumentNullException.ThrowIfNull(image);
        for (var y = 0; y < image.Height; y++)
        {
            var cy = top + y;
            if (cy < 0 || cy >= Height || cy < clipTop || cy > clipBottom)
            {
                continue;
            }
            for (var x = 0; x < image.Width; x++)
            {
                var cx = left + x;
                var source = y * image.Width + (mirrored ? image.Width - 1 - x : x);
                if (cx < 0 || cx >= Width || cx < clipLeft || cx > clipRight || !image.Covered[source])
                {
                    continue;
                }
                Pixels[cy * Width + cx] = image.Pixels[source];
                Covered[cy * Width + cx] = true;
            }
        }
    }

    /// <summary>Fills a rectangle (clipped to the canvas) with one colour.</summary>
    public void Fill(int left, int top, int width, int height, byte color)
    {
        for (var y = Math.Max(0, top); y < Math.Min(Height, top + height); y++)
        {
            for (var x = Math.Max(0, left); x < Math.Min(Width, left + width); x++)
            {
                Pixels[y * Width + x] = color;
                Covered[y * Width + x] = true;
            }
        }
    }

    /// <summary>Draws text with a font, glyph after glyph from (left, top); returns the width drawn.</summary>
    public int DrawText(Font font, ReadOnlySpan<byte> text, int left, int top)
    {
        ArgumentNullException.ThrowIfNull(font);
        var x = left;
        foreach (var c in text)
        {
            if (font.Drawn(c) is { } glyph)
            {
                for (var gy = 0; gy < font.Height; gy++)
                {
                    for (var gx = 0; gx < glyph.Width; gx++)
                    {
                        var (cx, cy) = (x + gx, top + gy);
                        if (cx >= 0 && cx < Width && cy >= 0 && cy < Height && font.Paint(glyph.Pixels[gy * glyph.Width + gx]) is { } color)
                        {
                            Pixels[cy * Width + cx] = color;
                            Covered[cy * Width + cx] = true;
                        }
                    }
                }
            }
            x += font.Width(c);
        }
        return x - left;
    }

    /// <summary>The canvas as 0xAARRGGBB words through a palette; uncovered pixels are transparent black.</summary>
    public uint[] ToArgb(Palette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);
        var argb = new uint[Pixels.Length];
        for (var i = 0; i < argb.Length; i++)
        {
            if (Covered[i])
            {
                var c = palette[Pixels[i]];
                argb[i] = 0xFF00_0000u | (uint)Expand(c.Red) << 16 | (uint)Expand(c.Green) << 8 | Expand(c.Blue);
            }
        }
        return argb;
    }

    /// <summary>A 6-bit VGA DAC value as 8 bits: the top bits repeated into the bottom, as DOSBox and the port's
    /// runtime show the original (a tool of the maintainers (not published)), so screens compare exactly with captures.</summary>
    public static byte Expand(byte six) => (byte)((six << 2) | (six >> 4));
}
