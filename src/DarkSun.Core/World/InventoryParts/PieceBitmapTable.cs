namespace DarkSun.Core.World.Inventory;

/// <summary>Where the bitmap resources of the interface's table of pictures come from.</summary>
// orig: vm_resource_read('BMP ', id) with sub_1FF06 (the frame count) and sub_51ACF (removing a frame), and sub_31735 exe 0x26B35 (the OJFF definition of an
// object: its bitmap id, the word at +12)
public interface IPieceBitmapResources
{
    /// <summary>Reads and decodes a BMP resource; when <paramref name="firstFrameOnly"/> is set only its first frame is kept. Null when it cannot be read.</summary>
    IPieceBitmap? Read(int resourceId, bool firstFrameOnly);

    /// <summary>The bitmap resource an object's definition names, or -1 when the definition cannot be read.</summary>
    int ObjectBitmap(int objectId);
}

/// <summary>The pictures <see cref="PieceBitmapTable"/> loaded, by table index.</summary>
public sealed class PreloadedPieceBitmaps : IPieceBitmapSource
{
    private readonly IPieceBitmap?[] _bitmaps = new IPieceBitmap?[PieceBitmaps.Count];

    /// <summary>The bitmap of a table index, or null when it was not loaded.</summary>
    public IPieceBitmap? Read(int index) => (uint)index < (uint)_bitmaps.Length ? _bitmaps[index] : null;

    internal void Set(int index, IPieceBitmap bitmap) => _bitmaps[index] = bitmap;
}

/// <summary>The interface's table of 46 pictures: which resource each index stands for, and the loading of all of them.</summary>
// orig: overlay 176 sub_7BAB7 exe 0x72DC7 (matched); tests: InterfaceWindowTests
public sealed class PieceBitmapTable(PartsData data)
{
    /// <summary>The first group: indices 0..17, the BMP ids of the word table at DS:1A5B.</summary>
    public const int FirstGroup = 18;

    /// <summary>The second group: indices 18..31, the BMP ids 20000 + n.</summary>
    public const int SecondGroup = 14;

    /// <summary>The third group: indices 32..45, the bitmaps of the objects 300 + n, one frame each.</summary>
    public const int ThirdGroup = 14;

    private const int IdWords = 0x1A5B;
    private const int SecondBase = 20000;
    private const int ObjectBase = 300;
    private const int NoBitmap = -1;

    private readonly PartsData _data = data ?? throw new ArgumentNullException(nameof(data));

    /// <summary>The BMP resource id of a table index of the first or second group (the third group's ids come from the objects' definitions).</summary>
    /// <returns>the id, or -1 for an index of the third group or outside the table</returns>
    // orig: sub_7BAB7: the first loop reads the unsigned word DS:1A5B + 2 * n, the second 20000 + n
    public int ResourceId(int index)
    {
        if ((uint)index < FirstGroup)
        {
            return _data.Word(IdWords + index * 2);
        }
        return (uint)(index - FirstGroup) < SecondGroup ? SecondBase + index - FirstGroup : NoBitmap;
    }

    /// <summary>Loads the 46 pictures in the order of the three groups.</summary>
    /// <param name="resources">where the bitmaps come from</param>
    /// <returns>the table; an index whose resource could not be had stays empty</returns>
    // orig: sub_7BAB7 exe 0x72DC7: each picture that reads is copied into the scratch file after the previous one, and the table of offsets (DS:4C2405, 47
    // words) records where it starts; the third group takes the object's bitmap id (sub_31735 of 300 + n; -1 skips it) and trims the picture to its
    // first frame
    // DIVERGENCE: the scratch file of the EMS/XMS handle and its offsets are not needed: the bitmaps are kept as they are read. A picture that cannot be
    // read leaves its offset entry unwritten in the original, so the slice the index later names is wrong; here the index stays empty
    public PreloadedPieceBitmaps Load(IPieceBitmapResources resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        var table = new PreloadedPieceBitmaps();
        for (var index = 0; index < PieceBitmaps.Count; index++)
        {
            var third = index >= FirstGroup + SecondGroup;
            var id = third ? resources.ObjectBitmap(ObjectBase + index - FirstGroup - SecondGroup) : ResourceId(index);
            if (id == NoBitmap)
            {
                continue;
            }
            if (resources.Read(id, third) is { } bitmap)
            {
                table.Set(index, bitmap);
            }
        }
        return table;
    }
}
