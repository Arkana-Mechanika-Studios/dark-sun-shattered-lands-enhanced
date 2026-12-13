using System.Buffers.Binary;

namespace DarkSun.Content.Graphics;

/// <summary>A bitmap container as the movie player keeps it (its chunk buffer, a still): a size dword, a u16 frame count at +4 and a u32 offset per frame from +6.</summary>
public static class BitmapContainer
{
    /// <summary>
    /// One frame of a bitmap container (the movie's chunk buffer, a still): the frame table is a u16 count at +4 and a u32 offset per frame from +6, as the original's draw routine reads it.
    /// </summary>
    /// <returns>the frame as an image, or null when the container has no such frame or the frame does not decode</returns>
    // orig: gfx_draw_bitmap sub_1FF2A exe 0x1532A (the frame selection at exe 0x153DA); Bitmap.Read decodes every frame of a container, but a movie chunk holds dozens and one is drawn
    // at a time, so only the frame asked for is decoded
    // DIVERGENCE: a frame that does not decode is not drawn (the original draws what it can read)
    public static IndexedImage? Frame(byte[] container, int frame)
    {
        if (container.Length < 6)
        {
            return null;
        }
        var count = BinaryPrimitives.ReadUInt16LittleEndian(container.AsSpan(4));
        var at = 6 + 4L * (ushort)frame;
        if ((uint)frame >= count || at + 4 > container.Length)
        {
            return null;
        }
        var offset = BinaryPrimitives.ReadUInt32LittleEndian(container.AsSpan((int)at));
        if (offset >= container.Length)
        {
            return null;
        }
        BitmapFrame decoded;
        try
        {
            decoded = BitmapFrame.Read(container.AsSpan((int)offset));
        }
        catch (InvalidDataException)
        {
            return null;
        }
        var image = new IndexedImage(decoded.Width, decoded.Height);
        foreach (var span in decoded.Spans)
        {
            image.Draw(span);
        }
        return image;
    }
}
