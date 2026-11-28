using System.Buffers.Binary;
using DarkSun.Content.Graphics;

namespace DarkSun.Presentation.Gui;

/// <summary>
/// A BMP or ICON resource as the GUI holds it: the resource bytes as loaded (the recolour gate changes them in place, as the original's does) and the frames decoded from
/// them on first use. It is the host bitmap type of the GUI stack (<c>TBitmap</c> of the cursor, the cursor selector and the clipped bitmap draw).
/// </summary>
/// <param name="resource">the resource bytes</param>
// orig: the far pointer to a resource that vm_resource_get hands out: the frame count is the word at +4 (sub_1FF06 exe 0x15306), the frame width and height are read by
// gfx_bitmap_width sub_20EC2 exe 0x162C2 and gfx_bitmap_height sub_20F1C exe 0x1631C (the dimension reads of oracle/contracts/presentation_gaps/primitives.json), the recolour
// sub_20FA4 exe 0x163A4 changes the bytes in place; tests: GuiBitmapTests
public sealed class GuiBitmap(byte[] resource)
{
    private const int FrameCountAt = 4;

    private readonly byte[] _resource = resource ?? throw new ArgumentNullException(nameof(resource));
    private Bitmap? _decoded;
    private readonly Dictionary<int, IndexedImage?> _images = [];

    /// <summary>The resource bytes (changed in place by the recolour gate; call <see cref="Recoloured"/> afterwards).</summary>
    public byte[] Resource => _resource;

    /// <summary>The number of frames: the word at +4 of the resource (0 for a resource too short to have it).</summary>
    // orig: sub_1FF06 exe 0x15306
    public int FrameCount => _resource.Length >= FrameCountAt + 2 ? BinaryPrimitives.ReadUInt16LittleEndian(_resource.AsSpan(FrameCountAt)) : 0;

    /// <summary>The decoded frames.</summary>
    /// <exception cref="InvalidDataException">the resource is not a well-formed image</exception>
    public Bitmap Decoded => _decoded ??= Bitmap.Read(_resource);

    /// <summary>The width of a frame, or -1 when the bitmap has no such frame.</summary>
    // orig: gfx_bitmap_width sub_20EC2 exe 0x162C2 (0xFFFF for a frame the bitmap does not have; the frame index is compared unsigned)
    public int Width(uint frame) => Decoded.Frame(checked((int)Math.Min(frame, int.MaxValue)))?.Width ?? -1;

    /// <summary>The height of a frame, or -1 when the bitmap has no such frame.</summary>
    // orig: gfx_bitmap_height sub_20F1C exe 0x1631C
    public int Height(uint frame) => Decoded.Frame(checked((int)Math.Min(frame, int.MaxValue)))?.Height ?? -1;

    /// <summary>A frame as an image whose pixels are the ones the frame covers, or null when the bitmap has no such frame.</summary>
    public IndexedImage? Image(uint frame)
    {
        var index = checked((int)Math.Min(frame, int.MaxValue));
        if (!_images.TryGetValue(index, out var image))
        {
            _images[index] = image = Decoded.Frame(index)?.ToImage();
        }
        return image;
    }

    /// <summary>Drops the decoded frames after the resource bytes were changed.</summary>
    public void Recoloured()
    {
        _decoded = null;
        _images.Clear();
    }
}
