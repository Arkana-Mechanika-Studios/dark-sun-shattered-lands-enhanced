namespace DarkSun.Core.Frontend;

/// <summary>
/// The measures of the active font that the text box layout takes: the height of a line and the advance of a character. <c>UiFont</c> (the loaded FONT/100) is the
/// implementation the game uses.
/// </summary>
// the routines it stands for: ui_glyph_width sub_3C193 exe 0x31593 (the near helper 2BF9:0203 of the layout) and ui_font_height sub_3C1CA exe 0x315CA (2BF9:023A)
public interface IGuiFontMetrics
{
    /// <summary>The height of the font.</summary>
    int FontHeight { get; }

    /// <summary>The advance of a character; the character is a signed byte as the original takes it.</summary>
    int GlyphWidth(sbyte character);
}
