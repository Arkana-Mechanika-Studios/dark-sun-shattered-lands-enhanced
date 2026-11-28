using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Presentation.Gui;

namespace DarkSun.Presentation;

/// <summary>The text window's portraits from the player's game: the characters' pictures and the empty frame's.</summary>
// orig: the portrait loader sub_85EBA exe 0x7DE1A (overlay 185): vm_resource_read('PORT', n) or, for portrait 0, vm_resource_read('BMP ', 12000), whose frame 1 is the empty portrait (sub_85F7F draws it)
public sealed class TextWindowArt
{
    private const int EmptyPortraitId = 12000;

    private readonly GffArchive _resource;
    private readonly GffArchive _gplData;

    private TextWindowArt(GffArchive resource, GffArchive gplData) => (_resource, _gplData) = (resource, gplData);

    /// <param name="resource">RESOURCE.GFF</param>
    /// <param name="gplData">GPLDATA.GFF (the portraits)</param>
    public static TextWindowArt Load(GffArchive resource, GffArchive gplData)
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentNullException.ThrowIfNull(gplData);
        return new TextWindowArt(resource, gplData);
    }

    /// <summary>What the portrait frame holds with no portrait (BMP 12000, drawn at its frame 1), or null when the game has none.</summary>
    public GuiBitmap? EmptyPortrait => _resource.ReadChunk(Bitmap.BitmapType, EmptyPortraitId) is { } bytes ? new GuiBitmap(bytes) : null;

    /// <summary>Portrait n: GPLDATA.GFF PORT/n (drawn at its frame 0), or null when there is none.</summary>
    public GuiBitmap? Portrait(int number) => _gplData.ReadChunk(Bitmap.PortraitType, number) is { } bytes ? new GuiBitmap(bytes) : null;
}
