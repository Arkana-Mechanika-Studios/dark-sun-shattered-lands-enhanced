using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Gui;

/// <summary>
/// The GUI's resources from the player's RESOURCE.GFF: the bitmaps (BMP and ICON), the control, text box and accelerator resources the window builder loads, the WIND window
/// templates, the cursor images and the UI font. One class serves every resource seam of the ported GUI (<see cref="IGuiResources"/>, <see cref="IGuiWindowResources"/>,
/// <see cref="IWindowTemplates"/>, <see cref="ICursorImages{TBitmap}"/>) so every screen of the GUI can load its own pictures and windows through it.
/// </summary>
// orig: vm_resource_get sub_34A33 exe 0x29E33 (replaced.csv: GameResources.Read / GffArchive.ReadChunk), vm_resource_size sub_34BAB exe 0x29FAB and vm_resource_read sub_34AA4
// exe 0x29EA4 (the cursor images), the template read sub_6BC2B exe 0x620DB, the recolour gate sub_35C3F exe 0x2B03F (GuiBitmapRecolor), the UI font load sub_3531B exe 0x2A71B;
// tests: GuiGameResourcesTests
// DIVERGENCE: the original keeps the loaded resources in its resource cache and a loaded bitmap is recoloured in place; every load here is a fresh copy of the chunk, so a recolour
// never compounds. The game has no MENU resource (RESOURCE.GFF holds ACCL, APFM, BMP, BUTN, EBOX, ICON and WIND), so LoadMenu answers null as the original's lookup would.
public sealed class GuiGameResources : IGuiResources, IGuiWindowResources, IWindowTemplates, ICursorImages<GuiBitmap>
{
    private const string BitmapTag = "BMP ";

    private readonly GffArchive _archive;
    private readonly Func<int> _guiFlags;

    /// <summary>The resources of an opened RESOURCE.GFF.</summary>
    /// <param name="archive">RESOURCE.GFF</param>
    /// <param name="guiFlags">the GUI flag word (DS:9E18) the recolour gate reads; none means 0</param>
    public GuiGameResources(GffArchive archive, Func<int>? guiFlags = null)
    {
        _archive = archive ?? throw new ArgumentNullException(nameof(archive));
        _guiFlags = guiFlags ?? (() => 0);
        FontImage = archive.ReadChunk(Font.FontType, Font.UiFontId) ?? throw new InvalidDataException("RESOURCE.GFF has no FONT/100.");
    }

    /// <summary>Opens RESOURCE.GFF of an installed game.</summary>
    public static GuiGameResources Open(string gameFolder, Func<int>? guiFlags = null) =>
        new(GameFiles.Open(gameFolder, "RESOURCE.GFF"), guiFlags);

    /// <summary>The archive.</summary>
    public GffArchive Archive => _archive;

    /// <summary>The FONT/100 resource as loaded (the UI font); the stack's font set owns the copy it draws with.</summary>
    public byte[] FontImage { get; }

    /// <summary>The 256-byte translation table the recolour gate applies when the GUI flag word has the recolour bit (the bytes at DS:200628); none until the GUI sets one.</summary>
    // C: nothing sets DS:9E18 bit 8, so the original never recolours either; the gate does nothing until a host sets both
    public byte[]? RecolourTable { get; set; }

    /// <summary>The bytes of a chunk, or null when the archive has none.</summary>
    public byte[]? Chunk(string tag, int id) => _archive.ReadChunk(GffTag.Parse(tag), id);

    /// <inheritdoc />
    public object? LoadBitmap(string tag, uint id) => LoadGuiBitmap(tag, id);

    /// <summary>A BMP or ICON resource as a bitmap (a fresh copy), or null when the game has none or the tag is not an image tag.</summary>
    public GuiBitmap? LoadGuiBitmap(string tag, uint id) =>
        tag is BitmapTag or GuiControlTag.Icon && Chunk(tag, (int)id) is { } bytes ? new GuiBitmap(bytes) : null;

    /// <inheritdoc />
    public GuiMenu? LoadMenu(uint id) => null;

    /// <inheritdoc />
    // orig: sub_35C3F exe 0x2B03F matched (GuiBitmapRecolor.Apply): the recolour only when the flag word has bit 8
    public int Prepare(object bitmap)
    {
        if (bitmap is not GuiBitmap image)
        {
            return -1;
        }
        var table = RecolourTable;
        if (table is null || (_guiFlags() & GuiBitmapRecolor.RecolorFlag) == 0)
        {
            return 0;
        }
        var result = GuiBitmapRecolor.Apply(image.Resource, _guiFlags(), table);
        image.Recoloured();
        return result;
    }

    /// <inheritdoc />
    public object? Read(string tag, uint id)
    {
        if (Chunk(tag, (int)id) is not { } bytes)
        {
            return null;
        }
        return tag switch
        {
            GuiControlTag.Button or GuiControlTag.Apfm => GuiResourceRecords.Control(bytes),
            GuiControlTag.Ebox => GuiResourceRecords.Ebox(bytes),
            "ACCL" => GuiResourceRecords.Accelerators(bytes),
            _ => null,
        };
    }

    /// <inheritdoc />
    // orig: sub_6BC2B exe 0x620DB: vm_resource_read('WIND', id)
    public GuiOpenWindow? Read(int id) => Chunk(GuiControlTag.Window, (ushort)id) is { } bytes ? GuiResourceRecords.Window(bytes) : null;

    /// <inheritdoc />
    // orig: vm_resource_size sub_34BAB exe 0x29FAB: the chunk's length, the lookup failing for a resource the archive does not hold
    public long? Size(bool icon, int resource) => _archive.TryFind(GffTag.Parse(icon ? GuiControlTag.Icon : BitmapTag), resource, out var chunk) ? chunk.Length : null;

    /// <inheritdoc />
    public GuiBitmap? Read(bool icon, int resource) => LoadGuiBitmap(icon ? GuiControlTag.Icon : BitmapTag, (uint)resource);
}
