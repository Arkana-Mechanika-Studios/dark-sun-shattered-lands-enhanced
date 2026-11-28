using System.Buffers.Binary;

namespace DarkSun.Content.Graphics;

/// <summary>One decoded run of pixels on a row: its row, first column and colour indices.</summary>
public readonly record struct BitmapSpan(int Row, int Column, byte[] Pixels);

/// <summary>
/// One frame of an image resource: u16 width and height, then rows of compressed spans. Pixels no span covers are
/// transparent.
/// </summary>
// orig: gfx_draw_bitmap sub_1FF2A exe 0x1532A asm (span stream at exe 0x15452, run controls at exe 0x15535);
// tests: BitmapTests
// DIVERGENCE: the original decodes straight into the four VGA planes of a surface, clipping and reflecting
// (flag bits 0 and 1) as it goes; here a frame decodes to its spans, and drawing (clipping, reflection, planes) is
// left to the renderer.
public sealed record BitmapFrame(int Width, int Height, IReadOnlyList<BitmapSpan> Spans)
{
    private const byte EndOfFrame = 0xFF;
    private const ushort LastSpanInRow = 0x8000;

    /// <summary>
    /// The span stream: a row byte (FF ends the frame), then spans: an x word (high bit: the last span of the row),
    /// the decoded pixel count, the encoded byte count and the encoded bytes.
    /// </summary>
    public static BitmapFrame Read(ReadOnlySpan<byte> frame)
    {
        Need(frame, 0, 4);
        var width = BinaryPrimitives.ReadUInt16LittleEndian(frame);
        var height = BinaryPrimitives.ReadUInt16LittleEndian(frame[2..]);
        var spans = new List<BitmapSpan>();
        var at = 4;
        while (true)
        {
            Need(frame, at, 1);
            var row = frame[at++];
            if (row == EndOfFrame)
            {
                break;
            }
            ushort x;
            do
            {
                Need(frame, at, 4);
                x = BinaryPrimitives.ReadUInt16LittleEndian(frame[at..]);
                var pixels = frame[at + 2];
                var encoded = frame[at + 3];
                at += 4;
                Need(frame, at, encoded);
                var column = x & ~LastSpanInRow;
                var decoded = Expand(frame.Slice(at, encoded), pixels);
                if (row >= height || column + decoded.Length > width)
                {
                    throw new InvalidDataException($"Span at row {row}, column {column} lies outside the {width}x{height} frame.");
                }
                spans.Add(new BitmapSpan(row, column, decoded));
                at += encoded;
            }
            while ((x & LastSpanInRow) == 0);
        }
        return new BitmapFrame(width, height, spans);
    }

    /// <summary>
    /// Run controls: (control >> 1) + 1 pixels; low bit 0 copies that many literal bytes, low bit 1 repeats the next byte.
    /// </summary>
    // DIVERGENCE: the encoded and decoded counts must agree (they do in every installed frame); the original trusts them.
    private static byte[] Expand(ReadOnlySpan<byte> encoded, int pixelCount)
    {
        var pixels = new byte[pixelCount];
        var written = 0;
        var at = 0;
        while (at < encoded.Length)
        {
            var control = encoded[at++];
            var run = (control >> 1) + 1;
            if (written + run > pixelCount)
            {
                throw new InvalidDataException("A span decodes to more pixels than it declares.");
            }
            if ((control & 1) != 0)
            {
                Need(encoded, at, 1);
                pixels.AsSpan(written, run).Fill(encoded[at++]);
            }
            else
            {
                Need(encoded, at, run);
                encoded.Slice(at, run).CopyTo(pixels.AsSpan(written));
                at += run;
            }
            written += run;
        }
        if (written != pixelCount)
        {
            throw new InvalidDataException("A span decodes to fewer pixels than it declares.");
        }
        return pixels;
    }

    /// <summary>The frame as an image: colour indices and which pixels a span covers.</summary>
    public IndexedImage ToImage()
    {
        var image = new IndexedImage(Width, Height);
        foreach (var span in Spans)
        {
            image.Draw(span);
        }
        return image;
    }

    private static void Need(ReadOnlySpan<byte> bytes, int at, int length)
    {
        if (at + length > bytes.Length)
        {
            throw new InvalidDataException("Frame stream truncated.");
        }
    }
}
