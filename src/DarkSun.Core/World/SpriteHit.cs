using System.Buffers.Binary;

namespace DarkSun.Core.World;

/// <summary>The sprite bitmap resources' own bytes, which the pixel test of the object under a point reads; the host supplies them from the game's files.</summary>
// orig: the bitmap cache's data pointer (dword at +0x0A of a 16-byte slot of 3E60:0000) that sub_30752 hands to sub_24936
public interface IBitmapData
{
    /// <summary>The bytes of a bitmap resource as the game's files hold them, or null when there is no such resource.</summary>
    byte[]? Resource(int bitmap);
}

/// <summary>Whether a point lies on an opaque pixel of a sprite frame.</summary>
public static class SpriteHit
{
    private const int FrameCountAt = 4;
    private const int FrameOffsetsAt = 6;
    private const int FrameHeaderSize = 4;
    private const byte EndOfFrame = 0xFF;
    private const int LastSpanFlag = 0x8000;
    private const int SpanStartMask = 0x7FFF;
    private const int SpanWidthAt = 2;
    private const int SpanDataLengthAt = 3;
    private const int SpanHeaderSize = 4;

    /// <summary>
    /// Whether the point is on a run of the frame's row: the frame is a list of rows (the row's y, a byte), each a list of spans (the
    /// start x with a flag for the row's last span in its top bit, the width, the length of the span's pixel data, the data); the
    /// frame ends with a row number of FF. A frame that does not exist, or a row the point is not on, gives false.
    /// </summary>
    /// <param name="bitmap">the bitmap resource: the frame count (a word at +4) and each frame's offset (a dword from +6)</param>
    /// <param name="originX">the screen x of the frame's left edge</param>
    /// <param name="originY">the screen y of the frame's top edge</param>
    // orig: sub_24936 exe 0x19D36 (named symbolic assembly, 147D:0166); the original answers FFFF for a hit and 0 for none
    // C: the rows are matched on the low byte of the point's y only; the first span that starts after the point's x ends the search, and
    // a span covers one pixel more than its width (the test is the point's x <= start + width)
    // DIVERGENCE: a frame whose rows run past the end of the resource ends the search (the original reads on into memory)
    public static bool Test(ReadOnlySpan<byte> bitmap, int frame, int originX, int originY, int x, int y)
    {
        if ((ushort)frame >= Word(bitmap, FrameCountAt))
        {
            return false;
        }
        var offset = BinaryPrimitives.ReadUInt32LittleEndian(bitmap[(FrameOffsetsAt + 4 * (ushort)frame)..]);
        var relativeX = (short)(x - originX);
        var relativeY = (byte)(y - originY);
        var at = (long)offset + FrameHeaderSize;
        while (at < bitmap.Length)
        {
            var row = bitmap[(int)at++];
            if (row == EndOfFrame)
            {
                return false;
            }
            int run = 0;
            while (run < LastSpanFlag)
            {
                if (at + SpanHeaderSize > bitmap.Length)
                {
                    return false;
                }
                run = Word(bitmap, (int)at);
                var start = run & SpanStartMask;
                var width = bitmap[(int)at + SpanWidthAt];
                var next = at + SpanHeaderSize + bitmap[(int)at + SpanDataLengthAt];
                if (row == relativeY)
                {
                    if (start > relativeX)
                    {
                        return false;
                    }
                    if (start + width >= relativeX)
                    {
                        return true;
                    }
                }
                at = next;
            }
        }
        return false;
    }

    private static int Word(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadUInt16LittleEndian(bytes[at..]);
}
