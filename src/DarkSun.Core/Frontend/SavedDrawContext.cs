namespace DarkSun.Core.Frontend;

/// <summary>
/// The part of a window's record that holds a saved drawing context: a clip region (138 bytes) followed by the origin (two words at +0x8A and +0x8C).
/// </summary>
// orig: the record sub_3E94B fills and sub_3E983 reads (DrawContext.Save and DrawContext.Restore): the region at +0, the origin x at +0x8A (138) and
// the origin y at +0x8C (140)
public sealed class SavedDrawContext
{
    /// <summary>The saved clip list.</summary>
    public GuiRegion Clip { get; } = new();

    /// <summary>The saved origin x (the word at +0x8A).</summary>
    public short OriginX { get; set; }

    /// <summary>The saved origin y (the word at +0x8C).</summary>
    public short OriginY { get; set; }
}
