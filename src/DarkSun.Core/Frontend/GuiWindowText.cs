namespace DarkSun.Core.Frontend;

/// <summary>
/// The glyph-level text drawing the window text writer does through the graphics layer: the pen position, a glyph and its width, the game's own number
/// formats, the font colour map and the dirty rectangle. The host implements it over its font and canvas.
/// </summary>
// the routines it stands for (graphics layer, not ported here): gfx_set_text_context exe 0x14545 (SelectUiFont), gfx_set_text_position exe 0x14A2E,
// gfx_glyph_width exe 0x1459E, gfx_draw_glyph exe 0x145C1, gfx_format_text exe 0x14D2C (the game's own formatter), gfx_remap_font_color exe 0x14556 and
// sub_3F440 exe 0x34840 (the dirty rectangle)
public interface IGuiGlyphPainter
{
    /// <summary>Makes the resident GUI font the active font.</summary>
    void SelectUiFont();

    /// <summary>Moves the text pen to a point.</summary>
    void SetTextPosition(int x, int y);

    /// <summary>The advance of one glyph of the active font (the character is a signed byte widened to int).</summary>
    int GlyphWidth(int character);

    /// <summary>Draws one glyph at the pen and advances the pen by its width.</summary>
    void DrawGlyph(int character);

    /// <summary>
    /// Draws a value in one of the game's own number formats at the pen (the first argument of the original call is 0): "%d" and "%u" a 16-bit signed and
    /// unsigned number, "%D" and "%U" a 32-bit one, "%H" and "%V" a 16-bit value in the two-character forms, "%P" the format with no argument.
    /// </summary>
    /// <param name="format">the format string, as the program holds it</param>
    /// <param name="value">the value, or null for "%P"</param>
    void DrawFormatted(string format, object? value);

    /// <summary>Sets the font colour map: the entry <paramref name="source"/> to the colour <paramref name="destination"/>.</summary>
    void RemapFontColor(int source, int destination);

    /// <summary>Marks the rectangle from (left, top) to (right, bottom) as changed on screen.</summary>
    void MarkDirty(int left, int top, int right, int bottom);
}

/// <summary>The formatted text writer of the GUI windows.</summary>
public static class GuiWindowText
{
    /// <summary>
    /// Writes a formatted text at a point relative to a window in the UI font. A character other than '%' is drawn as a glyph; after '%' the next character picks
    /// what is drawn from the arguments: d (signed 16-bit) and u (unsigned 16-bit), D (signed 32-bit) and U (unsigned 32-bit) numbers, c a character, s a
    /// string, C two ints that remap the font colour (source and destination), H and V 16-bit values in the two-character forms, P the fixed text of that
    /// format; any other character draws nothing. The pen moves by 'H' + 1 pixels per drawn glyph and by a fixed number of those for a number (6 for d and u,
    /// 11 for D and U, 2 for H and V; the string, glyph and colour cases by their own widths). At the end the rectangle the text covers is marked dirty.
    /// </summary>
    /// <param name="window">the window the point is relative to, or null (nothing is drawn)</param>
    /// <param name="x">the text's left, relative to the window</param>
    /// <param name="y">the text's top, relative to the window</param>
    /// <param name="format">the format string, one char per original byte</param>
    /// <param name="painter">the glyph drawing</param>
    /// <param name="arguments">the values the formats take, in order: ints for d, u, c, C, H and V (unsigned ones may be passed as ushort or int), longs for D and U, strings for s</param>
    /// <returns>0, or -1 when there is no window</returns>
    // orig: window_format_text sub_3B90D exe 0x30D0D matched; tests: GuiWindowTextTests
    // C: x, the pen and the sum with the window's origin are 16-bit ints; the advance of a number is the width of 'H' + 1 times a constant, whatever the number's
    // own width; the dirty rectangle runs from the left to the pen at the end and from the top to the top + 10, even when nothing was drawn. A character is
    // passed as a signed char (a byte above 127 is negative). The arguments are read in the order of the format ("%C" takes two); an int argument is the low
    // 16 bits, a long the low 32 bits. The pen of the number formats is the painter's: the original does not move its own x by the formatted width.
    // DIVERGENCE: a '%' that ends the string makes the original read the byte after the terminator as the format character and go on past it; here the text ends.
    // DIVERGENCE: an argument that is missing or of a wrong type throws; the original reads whatever is on the stack.
    // UNVERIFIED: no original case.
    public static int Write(GuiOpenWindow? window, int x, int y, string format, IGuiGlyphPainter painter, params object?[] arguments)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(painter);
        ArgumentNullException.ThrowIfNull(arguments);
        if (window is null)
        {
            return -1;
        }
        painter.SelectUiFont();
        painter.SetTextPosition((short)(window.X + x), (short)(window.Y + y));
        int left = (short)(window.X + x), pen = left;
        int top = (short)(window.Y + y);
        var bottom = (short)(top + 10);
        var width = (short)(painter.GlyphWidth('H') + 1);
        var next = 0;
        for (var at = 0; at < format.Length; at++)
        {
            if (format[at] != '%')
            {
                painter.DrawGlyph(Glyph(format[at]));
                pen = (short)(pen + width);
                continue;
            }
            if (++at >= format.Length)
            {
                break;
            }
            switch (format[at])
            {
                case 'd':
                    painter.DrawFormatted("%d", (short)Int(arguments, ref next));
                    pen = (short)(pen + width * 6);
                    break;
                case 'u':
                    painter.DrawFormatted("%u", (ushort)Int(arguments, ref next));
                    pen = (short)(pen + width * 6);
                    break;
                case 'D':
                    painter.DrawFormatted("%D", Long(arguments, ref next));
                    pen = (short)(pen + width * 11);
                    break;
                case 'U':
                    painter.DrawFormatted("%U", (uint)Long(arguments, ref next));
                    pen = (short)(pen + width * 11);
                    break;
                case 'c':
                    painter.DrawGlyph((sbyte)Int(arguments, ref next));
                    pen = (short)(pen + width);
                    break;
                case 's':
                    foreach (var character in Text(arguments, ref next))
                    {
                        painter.DrawGlyph(Glyph(character));
                        pen = (short)(pen + width);
                    }
                    break;
                case 'C':
                    var source = (short)Int(arguments, ref next);
                    var destination = (short)Int(arguments, ref next);
                    painter.RemapFontColor(source, destination);
                    break;
                case 'H':
                    painter.DrawFormatted("%H", (short)Int(arguments, ref next));
                    pen = (short)(pen + width * 2);
                    break;
                case 'V':
                    painter.DrawFormatted("%V", (short)Int(arguments, ref next));
                    pen = (short)(pen + width * 2);
                    break;
                case 'P':
                    painter.DrawFormatted("%P", null);
                    break;
            }
        }
        painter.MarkDirty(left, top, pen, bottom);
        return 0;
    }

    private static int Glyph(char character) => (sbyte)(byte)character;

    private static int Int(object?[] arguments, ref int next) => Convert.ToInt32(arguments[next++] ?? 0, System.Globalization.CultureInfo.InvariantCulture) & 0xFFFF;

    private static int Long(object?[] arguments, ref int next) => unchecked((int)Convert.ToInt64(arguments[next++] ?? 0, System.Globalization.CultureInfo.InvariantCulture));

    private static string Text(object?[] arguments, ref int next) => (string?)arguments[next++] ?? "";
}
