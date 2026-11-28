namespace DarkSun.Core.Frontend;

/// <summary>The cursor images the selector reads: the ICON and BMP resources of the game's archives, decoded for the host's cursor.</summary>
/// <typeparam name="TBitmap">the host's bitmap type</typeparam>
// the routines it stands for (replaced.csv: GffArchive): vm_resource_size sub_34BAB exe 0x29FAB and vm_resource_read sub_34AA4 exe 0x29EA4, called with the tags 'ICON' and 'BMP '
public interface ICursorImages<TBitmap>
    where TBitmap : class
{
    /// <summary>The size in bytes of a resource, or null when the lookup fails (vm_resource_size answers -1).</summary>
    /// <param name="icon">true for the ICON resource, false for the BMP resource</param>
    /// <param name="resource">the resource id</param>
    long? Size(bool icon, int resource);

    /// <summary>The resource as a bitmap, or null when it cannot be read (vm_resource_read answers an error and leaves the buffer alone).</summary>
    /// <param name="icon">true for the ICON resource, false for the BMP resource</param>
    /// <param name="resource">the resource id</param>
    TBitmap? Read(bool icon, int resource);
}

/// <summary>
/// The mouse cursor's image: the picture named by a resource id is read and becomes the cursor's bitmap, and the choice is remembered so that the same choice made
/// again does nothing.
/// </summary>
/// <typeparam name="TBitmap">the host's bitmap type</typeparam>
/// <param name="cursor">the software cursor that takes the bitmap</param>
/// <param name="images">the resources</param>
// orig: sub_6C103 exe 0x625B3 (matched C, overlay 166, read against the disassembly); tests: CursorSelectorTests
public sealed class CursorSelector<TBitmap>(GuiCursor<TBitmap> cursor, ICursorImages<TBitmap> images)
    where TBitmap : class
{
    /// <summary>The largest resource, in bytes, that is read when its size is known: a larger image is not made the cursor.</summary>
    // orig: the constant 0x800 of sub_6C103's size test
    public const long LargestImage = 0x800;

    private readonly GuiCursor<TBitmap> _cursor = cursor ?? throw new ArgumentNullException(nameof(cursor));
    private readonly ICursorImages<TBitmap> _images = images ?? throw new ArgumentNullException(nameof(images));

    /// <summary>The resource id of the image last chosen; -1 until one is, and what the item-use code sets to -1 to make the next choice read again.</summary>
    // orig: word DS:0D98 (initially -1)
    // DUPLICATE: ItemUse.CursorLine models the same word for the code that clears it; that class lies where this work may not edit
    public short Resource { get; set; } = -1;

    /// <summary>Whether the image last chosen was an ICON (true) or a BMP (false).</summary>
    // orig: word DS:0DA8 (initially 0)
    public short Service { get; set; }

    /// <summary>The bitmap the last successful read produced, which a failed read leaves as the cursor's next bitmap.</summary>
    // orig: the far pointer DS:4C37 (initially null) that vm_resource_read fills in; a read that fails leaves it as it was
    public TBitmap? Buffer { get; private set; }

    /// <summary>
    /// Makes a resource the cursor's image. The same resource and kind as the last choice do nothing. A resource whose size is known and above
    /// <see cref="LargestImage"/> is left alone and the choice is not remembered; otherwise the resource is read, handed to the cursor (frame 0) and remembered.
    /// </summary>
    /// <param name="resource">the resource id (a word)</param>
    /// <param name="service">nonzero for an ICON resource, zero for a BMP resource (a word)</param>
    // orig: sub_6C103 exe 0x625B3, called with the resource and the kind
    // the body: the tag ICON for a nonzero kind, BMP for zero; vm_resource_size answers 0 when it found the resource, and only then is the size tested
    // (signed, above 0x800 gives up); sub_2849C (the display hold, replaced.csv: not modelled); vm_resource_read into DS:4C37, its result ignored;
    // sub_39FF8(DS:4C37, 0) (GuiCursor.SetBitmap); sub_284BD(0) (the release, replaced.csv); then the two words are remembered
    // C: the kind compared with the remembered one is the whole word, so 1 and 2 are different choices that read the same ICON.
    // C: a resource that cannot be found fails the size lookup, which is not a reason to give up: the read is tried, fails, and the cursor takes the bitmap the
    // buffer held before (null the first time, which gives the default cursor); the choice is remembered as if it had worked.
    // DIVERGENCE: the display hold and release around the read belong to the host (replaced.csv: the host presents whole frames).
    public void Select(int resource, int service)
    {
        var (id, kind) = ((short)resource, (short)service);
        if (id == Resource && Service == kind)
        {
            return;
        }
        var icon = kind != 0;
        if (_images.Size(icon, (ushort)id) is { } size && size > LargestImage)
        {
            return;
        }
        Buffer = _images.Read(icon, (ushort)id) ?? Buffer;
        _cursor.SetBitmap(Buffer, 0);
        Resource = id;
        Service = kind;
    }
}
