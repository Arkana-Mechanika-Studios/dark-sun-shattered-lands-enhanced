using System.Buffers.Binary;
using DarkSun.Content.Gff;

namespace DarkSun.Content.Graphics;

/// <summary>
/// An image resource (BMP, ICON, TILE, WALL, PORT, BMA chunks): a leading dword, a u16 frame count and one u32
/// offset per frame, relative to the resource start. Despite the BMP tag this is not a Windows bitmap.
/// the maintainers' notes (not published) ("Bitmap/sprite decode and surfaces") describes the format.
/// </summary>
// orig: gfx_draw_bitmap sub_1FF2A exe 0x1532A asm (frame selection at exe 0x153DA); tests: BitmapTests
// UNCERTAIN: the leading dword (+0) is not read by the frame selection; its role is not established.
public sealed class Bitmap
{
    public static readonly GffTag BitmapType = GffTag.Parse("BMP ");
    public static readonly GffTag IconType = GffTag.Parse("ICON");
    public static readonly GffTag TileType = GffTag.Parse("TILE");
    public static readonly GffTag WallType = GffTag.Parse("WALL");
    public static readonly GffTag PortraitType = GffTag.Parse("PORT");
    public static readonly GffTag AnimationType = GffTag.Parse("BMA ");

    /// <summary>Every chunk type that holds images in this format.</summary>
    public static IReadOnlyList<GffTag> ImageTypes { get; } =
        [BitmapType, IconType, TileType, WallType, PortraitType, AnimationType];

    private Bitmap(uint leading, IReadOnlyList<BitmapFrame> frames)
    {
        Leading = leading;
        Frames = frames;
    }

    /// <summary>The dword at +0 of the resource.</summary>
    // orig: sub_1FF17 exe 0x15317 asm: returns the dword at +0 of a far bitmap; its one caller, the bitmap cache loader, takes it as the length to copy and to
    // advance the cache by, which the managed loading does not need
    public uint Leading { get; }

    public IReadOnlyList<BitmapFrame> Frames { get; }

    public static Bitmap Read(ReadOnlySpan<byte> resource)
    {
        if (resource.Length < 6)
        {
            throw new InvalidDataException("An image resource has at least 6 bytes.");
        }
        var count = BinaryPrimitives.ReadUInt16LittleEndian(resource[4..]);
        if (6 + 4L * count > resource.Length)
        {
            throw new InvalidDataException($"The frame table of {count} frames does not fit the resource.");
        }
        var frames = new BitmapFrame[count];
        for (var f = 0; f < count; f++)
        {
            var offset = BinaryPrimitives.ReadUInt32LittleEndian(resource[(6 + 4 * f)..]);
            if (offset >= resource.Length)
            {
                throw new InvalidDataException($"Frame {f} starts outside the resource.");
            }
            frames[f] = ReadFrame(resource[(int)offset..], f);
        }
        return new Bitmap(BinaryPrimitives.ReadUInt32LittleEndian(resource), frames);
    }

    /// <summary>
    /// Told of a frame that cannot be decoded (a damaged or wrongly packed picture, as a mod may bring); the frame is then empty, so the picture is not
    /// drawn and the game goes on. Null: nobody is told. The installed game's pictures all decode.
    /// </summary>
    // DIVERGENCE: the original draws whatever a damaged span stream makes of the screen (noise, or a write past the surface); this program draws nothing
    public static Action<string>? Damaged { get; set; }

    private static BitmapFrame ReadFrame(ReadOnlySpan<byte> frame, int index)
    {
        try
        {
            return BitmapFrame.Read(frame);
        }
        catch (InvalidDataException e)
        {
            var width = frame.Length >= 4 ? BinaryPrimitives.ReadUInt16LittleEndian(frame) : 0;
            var height = frame.Length >= 4 ? BinaryPrimitives.ReadUInt16LittleEndian(frame[2..]) : 0;
            Damaged?.Invoke($"a {width}x{height} picture (frame {index}) cannot be decoded and is not drawn: {e.Message}");
            return new BitmapFrame(width, height, []);
        }
    }

    /// <summary>The frame with this index, or null where the original's dimension readers answer FFFF.</summary>
    // orig: gfx_bitmap_width sub_20EC2 exe 0x162C2 asm; gfx_bitmap_height sub_20F1C exe 0x1631C asm; tests: BitmapTests
    // C: the index is compared unsigned with the frame count (jae), so a negative index is invalid too.
    public BitmapFrame? Frame(int index) => (uint)index < (uint)Frames.Count ? Frames[index] : null;
}
