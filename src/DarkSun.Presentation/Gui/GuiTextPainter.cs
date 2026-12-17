using System.Text;
using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Gui;

/// <summary>
/// The text drawing of the GUI: the caption and label draw (<see cref="IGuiTextPainter"/>, the clipped text with the font's colour map set for one ink) and the glyph-level window
/// text (<see cref="IGuiGlyphPainter"/>, the text context's pen, glyph and number formats). Both draw the resident UI font, which this class makes the active font.
/// </summary>
/// <param name="fonts">the UI font in its two shapes</param>
/// <param name="context">the drawing context whose active font and clip list the clipped text uses</param>
/// <param name="engine">the text engine whose active context the glyph-level text draws with</param>
/// <param name="textContext">the text context the engine is given (its surface is the page the window text prints on)</param>
/// <param name="text">the clipped text draw</param>
/// <param name="glyphs">the glyph draw the engine prints through</param>
/// <param name="display">the dirty rectangle of the display exchange</param>
// orig: gfx_set_text_context sub_1F145 exe 0x14545 with the resident font (SelectUiFont), sub_38529 exe 0x2D929 (TextWidth), sub_3F0A4 exe 0x344A4 and sub_3F0C4 exe 0x344C4
// (DrawText: the two colour-map stores, then the clipped format), gfx_set_text_position exe 0x14A2E, gfx_glyph_width exe 0x1459E, gfx_draw_glyph exe 0x145C1 (GuiGlyphSink),
// gfx_format_text exe 0x14D2C (TextEngine.FormatText), gfx_remap_font_color exe 0x14556 and sub_3F440 exe 0x34840; tests: GuiTextPainterTests
// DIVERGENCE: the original's text context is the one global the routines share; the engine's active context is set to <paramref name="textContext"/> by SelectUiFont and the
// window text is not cut by the clip list (the original's glyph draw is not either; only the clipped text of captions is)
public sealed class GuiTextPainter(GuiFontSet fonts, DrawContext context, TextEngine engine, TextContext textContext, ClippedText<GuiBitmap> text, GuiGlyphSink glyphs,
    DisplayDirtyRegion<GuiBitmap> display) : IGuiTextPainter, IGuiGlyphPainter
{
    private readonly GuiFontSet _fonts = fonts ?? throw new ArgumentNullException(nameof(fonts));
    private readonly DrawContext _context = context ?? throw new ArgumentNullException(nameof(context));
    private readonly TextEngine _engine = engine ?? throw new ArgumentNullException(nameof(engine));
    private readonly TextContext _textContext = textContext ?? throw new ArgumentNullException(nameof(textContext));
    private readonly ClippedText<GuiBitmap> _text = text ?? throw new ArgumentNullException(nameof(text));
    private readonly GuiGlyphSink _glyphs = glyphs ?? throw new ArgumentNullException(nameof(glyphs));
    private readonly DisplayDirtyRegion<GuiBitmap> _display = display ?? throw new ArgumentNullException(nameof(display));

    /// <inheritdoc />
    public void SelectUiFont()
    {
        _context.ActiveFont = _fonts.Ui;
        _textContext.Font = _fonts.Text;
        _engine.SetContext(_textContext);
    }

    /// <inheritdoc />
    public int TextWidth(ReadOnlySpan<byte> text) => _fonts.TextWidth(text);

    /// <summary>The glyphs' body colour: the font entry the start-up makes the captions' ink entry.</summary>
    public const int GlyphBody = 0xFE;

    /// <summary>The font colour-map entry the captions' ink goes in: what the callers' <see cref="GuiControls.CaptionInkIndex"/> (the program image's 0xFD) stands for. The game's start-up sets it to the glyphs' body colour 0xFE
    /// (<see cref="GuiStack"/> does so when it is built).</summary>
    // orig: the word DS:3C02: the image holds 0x00FD; the start-up sub_6AA78 (exe 0x61104) stores 0xFE after the interface colours, before the title, and the interface reload sub_60CF5 (exe 0x56856) again;
    // no routine stores another value. Every caption, label and text box line draws with %C(0, 0)%C(DS:3C02, ink)
    public int CaptionInk { get; set; } = GuiControls.CaptionInkIndex;

    /// <inheritdoc />
    public void DrawText(int x, int y, int inkIndex, short ink, ReadOnlySpan<byte> text)
    {
        _context.ActiveFont = _fonts.Ui;
        _fonts.StoreColor(0, 0);
        _fonts.StoreColor(inkIndex == GuiControls.CaptionInkIndex ? CaptionInk : inkIndex, (byte)ink);
        _text.Format(x, y, text);
    }

    /// <inheritdoc />
    public void SetTextPosition(int x, int y) => _engine.SetPosition((short)x, (short)y);

    /// <inheritdoc />
    public int GlyphWidth(int character) => _fonts.GlyphWidth((sbyte)character);

    /// <inheritdoc />
    public void DrawGlyph(int character) => _glyphs.Draw((ushort)character);

    /// <inheritdoc />
    // orig: gfx_format_text exe 0x14D2C with mode 0 (the glyph draw): the value is the next word(s) of the call; the first argument of the original call is 0
    public void DrawFormatted(string format, object? value) =>
        _engine.FormatText(0, Encoding.Latin1.GetBytes(format), value is null ? new FormatArguments() : new FormatArguments(value));

    /// <inheritdoc />
    public void RemapFontColor(int source, int destination)
    {
        _fonts.SetColor(source, destination);
        _textContext.Font = _fonts.Text;
    }

    /// <inheritdoc />
    public void MarkDirty(int left, int top, int right, int bottom) => _display.Present(left, top, right, bottom);
}
