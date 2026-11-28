using DarkSun.Content.Gff;
using DarkSun.Content.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Presentation.Gui.Inventory;

/// <summary>
/// A decoded BMP of the interface's table of pictures drawn on the stack's page: a frame at a point, or through a sub-surface that holds the box the picture may show in.
/// </summary>
/// <param name="kit">the kit whose page and surface drawing the bitmap draws with</param>
/// <param name="bitmap">the resource</param>
/// <param name="frames">how many frames the bitmap keeps (all of them, or 1 after the removal of the others)</param>
// orig: gfx_bitmap_width sub_20EC2 exe 0x162C2 and gfx_bitmap_height sub_20F1C exe 0x1631C (frame), gfx_draw_bitmap_checked sub_2D220 exe 0x22620 on the screen surface (Draw), and for
// DrawClipped sub_1C02D exe 0x1142D (the sub-surface of the box), sub_2D220 on it and sub_2D205 exe 0x22605 (Release), as the portrait box makes them; sub_51ACF removes the frames after
// the first (the third group of the interface table); tests: GuiInventoryCanvasTests
// DIVERGENCE: the removal of frames only hides them (the resource bytes are kept); a frame the bitmap does not keep measures -1 and draws nothing, as a missing frame does
public sealed class GuiPieceBitmap(GuiInventoryKit kit, GuiBitmap bitmap, int frames) : IPieceBitmap
{
    private readonly GuiInventoryKit _kit = kit ?? throw new ArgumentNullException(nameof(kit));

    /// <summary>The resource.</summary>
    public GuiBitmap Bitmap { get; } = bitmap ?? throw new ArgumentNullException(nameof(bitmap));

    /// <summary>The frames the bitmap keeps.</summary>
    public int Frames { get; } = frames;

    /// <inheritdoc />
    public int Width(int frame) => (uint)frame < (uint)Frames ? Bitmap.Width((uint)frame) : -1;

    /// <inheritdoc />
    public int Height(int frame) => (uint)frame < (uint)Frames ? Bitmap.Height((uint)frame) : -1;

    /// <inheritdoc />
    public void Draw(int x, int y, int frame)
    {
        if ((uint)frame < (uint)Frames)
        {
            _kit.Stack.Drawing.DrawBitmap(_kit.Page, x, y, 0, Bitmap, (uint)frame);
        }
    }

    /// <inheritdoc />
    public void DrawClipped(int x, int y, int frame, int left, int top, int right, int bottom)
    {
        var drawing = _kit.Stack.Drawing;
        var surface = drawing.CreateSubSurface(_kit.Page, left, top, right, bottom);
        if (surface < 0)
        {
            Draw(x, y, frame);
            return;
        }
        if ((uint)frame < (uint)Frames)
        {
            drawing.DrawBitmap(surface, x, y, 0, Bitmap, (uint)frame);
        }
        drawing.DeleteSurface(surface);
    }
}

/// <summary>Where the bitmaps of the interface's table of pictures come from: BMP resources of RESOURCE.GFF, then of the object archives.</summary>
/// <param name="kit">the kit the bitmaps draw with</param>
// orig: vm_resource_read('BMP ', id) sub_34AA4 exe 0x29EA4 (the archives the game opened, searched in order) with sub_1FF06 exe 0x15306 (the frame count) and sub_51ACF (removing a
// frame), and sub_31735 exe 0x26B35 (the OJFF definition of an object: the bitmap id, the word at +12); tests: GuiInventoryCanvasTests
public sealed class GuiPieceResources(GuiInventoryKit kit) : IPieceBitmapResources
{
    private const int BitmapWord = 12;
    private const int NoBitmap = -1;
    private static readonly GffTag Definition = GffTag.Parse("OJFF");

    private readonly GuiInventoryKit _kit = kit ?? throw new ArgumentNullException(nameof(kit));
    private IReadOnlyList<GffArchive> Objects => _kit.Objects;

    /// <inheritdoc />
    public IPieceBitmap? Read(int resourceId, bool firstFrameOnly) => ReadBitmap(resourceId, firstFrameOnly);

    /// <summary>Reads a BMP resource of RESOURCE.GFF, or failing that of the object archives.</summary>
    public GuiPieceBitmap? ReadBitmap(int resourceId, bool firstFrameOnly)
    {
        var bytes = _kit.Stack.Resources.Chunk("BMP ", resourceId);
        for (var at = 0; bytes is null && at < Objects.Count; at++)
        {
            bytes = Objects[at].ReadChunk(DarkSun.Content.Graphics.Bitmap.BitmapType, resourceId);
        }
        if (bytes is null)
        {
            return null;
        }
        var bitmap = new GuiBitmap(bytes);
        return new GuiPieceBitmap(_kit, bitmap, firstFrameOnly ? Math.Min(1, bitmap.FrameCount) : bitmap.FrameCount);
    }

    /// <inheritdoc />
    public int ObjectBitmap(int objectId)
    {
        foreach (var archive in Objects)
        {
            if (archive.ReadChunk(Definition, objectId) is { Length: ObjectDefinition.Size } definition)
            {
                return definition[BitmapWord] | definition[BitmapWord + 1] << 8;
            }
        }
        return NoBitmap;
    }
}
