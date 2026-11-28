using System.Buffers.Binary;

namespace DarkSun.Content.Graphics;

/// <summary>
/// Recolours an image resource in place: every pixel byte of every frame goes through a 256-byte translation table. Only the pixel bytes of the
/// spans change; row numbers, columns, counts and run controls are left alone.
/// </summary>
public static class BitmapRecolor
{
    /// <summary>The size of a translation table.</summary>
    public const int TableSize = 256;

    private const int FrameCountAt = 4;
    private const int FrameTableAt = 6;
    private const int FrameHeader = 4;
    private const byte EndOfFrame = 0xFF;
    private const ushort LastSpanInRow = 0x8000;

    /// <summary>
    /// Translates the pixels of all the frames of an image resource. The first frame is found through the frame table; the next frames are taken
    /// to follow it, each starting where the previous one's row stream ended.
    /// </summary>
    /// <param name="resource">the image resource (the leading dword, the u16 frame count, the u32 frame offsets, the frames); changed in place</param>
    /// <param name="table">the translation table: the new colour of each old colour</param>
    // orig: sub_20FA4 exe 0x163A4 asm (its frame count is the word at +4, which the frame-count routine sub_1FF06 returns); tests: BitmapRecolorTests
    // C: a frame is a width and height word, then rows up to a 0xFF row byte; a row is its row byte, then spans (an x word whose high bit ends the row,
    // the pixel count, the encoded count, the runs). A run control c is (c >> 1) + 1 literal bytes when its bit 0 is clear, otherwise
    // one repeated byte follows (the INC of the original keeps the carry of the SHR, so the repeat run translates a single byte).
    // The frames after the first are not looked up in the frame table; the code relies on them being contiguous, which they are in every installed image.
    // DIVERGENCE: the original runs on whatever follows a truncated or inconsistent stream (a span whose runs overshoot its encoded count never ends);
    // here a stream that leaves the resource or overshoots a span throws InvalidDataException.
    public static void Apply(Span<byte> resource, ReadOnlySpan<byte> table)
    {
        if (table.Length < TableSize)
        {
            throw new ArgumentException("A translation table has 256 entries.", nameof(table));
        }
        Need(resource, FrameCountAt, 2);
        var frames = BinaryPrimitives.ReadUInt16LittleEndian(resource[FrameCountAt..]);
        if (frames == 0)
        {
            return;
        }
        Need(resource, FrameTableAt, 4);
        var at = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(resource[FrameTableAt..]));
        for (var frame = 0; frame < frames; frame++)
        {
            at += FrameHeader;
            while (true)
            {
                Need(resource, at, 1);
                if (resource[at++] == EndOfFrame)
                {
                    break;
                }
                ushort x;
                do
                {
                    Need(resource, at, 4);
                    x = BinaryPrimitives.ReadUInt16LittleEndian(resource[at..]);
                    var end = at + 4 + resource[at + 3];
                    at += 4;
                    do
                    {
                        Need(resource, at, 1);
                        var control = resource[at++];
                        var count = (control & 1) == 0 ? (control >> 1) + 1 : 1;
                        Need(resource, at, count);
                        for (var k = 0; k < count; k++, at++)
                        {
                            resource[at] = table[resource[at]];
                        }
                    }
                    while (at < end);
                    if (at != end)
                    {
                        throw new InvalidDataException("A span's runs overshoot its encoded byte count.");
                    }
                }
                while (x < LastSpanInRow);
            }
        }
    }

    private static void Need(ReadOnlySpan<byte> resource, int at, int count)
    {
        if (at < 0 || at + count > resource.Length)
        {
            throw new InvalidDataException("An image resource ends inside its frame data.");
        }
    }
}
