namespace DarkSun.Core.Frontend;

/// <summary>
/// The resources the widget code loads while it sets itself up: a bitmap by tag and id, a menu by id, and the gate every loaded bitmap passes. The host implements
/// it over the game's archives (<c>GameResources</c>) and the recolour gate (<c>GuiBitmapRecolor</c>).
/// </summary>
// the routines it stands for: vm_resource_get sub_34A33 exe 0x29E33 (GameResources.Read; the size out-pointer is always null here) and sub_35C3F exe 0x2B03F (GuiBitmapRecolor.Apply)
public interface IGuiResources
{
    /// <summary>Loads a bitmap resource ("BMP " or "ICON") by its id, or answers null when the game has none.</summary>
    object? LoadBitmap(string tag, uint id);

    /// <summary>Loads a menu resource ("MENU") by its id, or answers null when the game has none.</summary>
    GuiMenu? LoadMenu(uint id);

    /// <summary>Passes a loaded bitmap through the recolour gate; 0, or -1 when there is no bitmap.</summary>
    int Prepare(object bitmap);
}

/// <summary>The measures of the GUI font and of bitmaps that the menu layout takes.</summary>
// the routines it stands for: gfx_glyph_width sub_1F19E exe 0x1459E (IGuiFontMetrics.GlyphWidth), sub_38473 exe 0x2D873 (Font.Height), sub_38529 exe 0x2D929 (Font.TextWidth), sub_3848A exe 0x2D88A
// (Font.MaxGlyphWidth), gfx_bitmap_width sub_20EC2 exe 0x162C2 and gfx_bitmap_height sub_20F1C exe 0x1631C (-1 for a frame the bitmap does not have)
public interface IGuiMenuMetrics : IGuiFontMetrics
{
    /// <summary>The advance of a text in the GUI font: the sum of its glyph widths up to the first NUL.</summary>
    int TextWidth(ReadOnlySpan<byte> text);

    /// <summary>The widest glyph of the GUI font.</summary>
    int MaxGlyphWidth();

    /// <summary>The width of a frame of a bitmap, or -1 when it has no such frame.</summary>
    int BitmapWidth(object bitmap, uint frame);

    /// <summary>The height of a frame of a bitmap, or -1 when it has no such frame.</summary>
    int BitmapHeight(object bitmap, uint frame);
}
