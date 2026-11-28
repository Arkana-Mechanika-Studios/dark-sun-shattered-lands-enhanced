using DarkSun.Content.Gff;
using DarkSun.Core.World;

namespace DarkSun.Content.Graphics;

/// <summary>The frame counts and frame sizes of the BMP resources of some archives, read once each (the first archive that has the resource wins); also their bytes.</summary>
// orig: the bitmap header words read by sub_1FF06 exe 0x1F306, sub_20EC2 exe 0x202C2 and sub_20F1C exe 0x2031C
public sealed class BitmapSizes(params GffArchive[] archives) : IBitmapSizes, IBitmapData
{
    private readonly Dictionary<int, Bitmap?> _bitmaps = [];
    private readonly Dictionary<int, byte[]?> _bytes = [];

    public int? FrameCount(int bitmap) => Find(bitmap)?.Frames.Count;

    public (int Width, int Height)? FrameSize(int bitmap, int frame) => Find(bitmap)?.Frame(frame) is { } f ? (f.Width, f.Height) : null;

    public int? ResourceSize(int bitmap) => Resource(bitmap)?.Length;

    public int? WallSize(int wall) => archives.Select(a => a.ReadChunk(Bitmap.WallType, wall)).FirstOrDefault(b => b is not null)?.Length;

    /// <summary>The bytes of the resource, for the pixel test of the object under a point.</summary>
    public byte[]? Resource(int bitmap)
    {
        Find(bitmap);
        return _bytes[bitmap];
    }

    private Bitmap? Find(int id)
    {
        if (!_bitmaps.TryGetValue(id, out var bitmap))
        {
            var bytes = archives.Select(a => a.ReadChunk(Bitmap.BitmapType, id)).FirstOrDefault(b => b is not null);
            _bytes[id] = bytes;
            _bitmaps[id] = bitmap = bytes is null ? null : Bitmap.Read(bytes);
        }
        return bitmap;
    }
}
