using DarkSun.Content.Gff;
using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Gui;

/// <summary>
/// The pictures the cursor selector reads: a resource of RESOURCE.GFF, else of the object archives the game has open (SEGOBJEX.GFF, then the region's), where the items'
/// pictures are. Mode 3 of the input control shows the held item's picture as the cursor (sub_29C89: sub_7BEF3's BMP id, kind 0), which only SEGOBJEX.GFF has.
/// </summary>
// the routines it stands for: the resource lookups behind vm_resource_size and vm_resource_read, which search the archives the game has open (GameResources is their port)
// UNCERTAIN: the order of the search (RESOURCE.GFF first) is not traced, as for RegionResources; evidence: the screen witness of
// oracle/contracts/sweeps/screens/cr16-screen-inventory-exit-held-x4 shows the held item's picture at the pointer after the inventory's EXIT
internal sealed class GuiCursorImages(GuiGameResources resources, Func<IReadOnlyList<GffArchive>?> objects) : ICursorImages<GuiBitmap>
{
    private const string BitmapTag = "BMP ";

    public long? Size(bool icon, int resource)
    {
        var size = resources.Size(icon, resource);
        if (size is not null || icon)
        {
            return size;
        }
        return Objects().Select(a => a.TryFind(GffTag.Parse(BitmapTag), resource, out var chunk) ? chunk.Length : (long?)null).FirstOrDefault(s => s is not null);
    }

    public GuiBitmap? Read(bool icon, int resource)
    {
        var bitmap = resources.Read(icon, resource);
        if (bitmap is not null || icon)
        {
            return bitmap;
        }
        return Objects().Select(a => a.ReadChunk(GffTag.Parse(BitmapTag), resource)).Where(b => b is not null).Select(b => new GuiBitmap(b!)).FirstOrDefault();
    }

    private IReadOnlyList<GffArchive> Objects() => objects() ?? [];
}
