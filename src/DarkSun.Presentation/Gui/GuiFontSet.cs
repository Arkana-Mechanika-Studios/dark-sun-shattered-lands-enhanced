using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Gui;

/// <summary>
/// The resident GUI font (FONT/100) in the two shapes the drawing code reads it in: <see cref="Ui"/>, the raw bytes the clipped text and the measures use (it is the font of
/// <see cref="DrawContext.ActiveFont"/>), and <see cref="Text"/>, the parsed font of the text context the glyph draw and the line feed use. The original has one font in memory
/// that both read; the colour map and the remap count are kept equal here by changing them through this class.
/// </summary>
/// <param name="image">the FONT/100 resource bytes (copied)</param>
// orig: the resident font record at DS:246305 (the pointer sub_3F040 / sub_3F08C / sub_3F0A4 / sub_3EF20 read through DS:A378 and the text context's font pointer gfx_set_text_context
// exe 0x14545 points at); the colour map is the 256 bytes at +8, the remap count the word at +6; tests: GuiFontSetTests
// DIVERGENCE: a colour changed through DrawContext.SetFontColor or the format escapes of ClippedText reaches only <see cref="Ui"/>, one changed through TextEngine.FormatText's %C
// only <see cref="Text"/>; the GUI's own paths (GuiTextPainters) go through <see cref="SetColor"/> and change both
public sealed class GuiFontSet(byte[] image) : IGuiMenuMetrics
{
    private readonly byte[] _image = (byte[])(image ?? throw new ArgumentNullException(nameof(image))).Clone();

    /// <summary>The font as raw bytes (colour changes are written into the bytes).</summary>
    public UiFont Ui { get; } = new((byte[])image.Clone());

    /// <summary>The parsed font of the text context (replaced by <see cref="SetColor"/> and by the text engine's own remap).</summary>
    public Font Text { get; set; } = Font.Read(image);

    /// <summary>The height of a line.</summary>
    public int FontHeight => Ui.Height;

    /// <inheritdoc />
    public int GlyphWidth(sbyte character) => Ui.GlyphWidth(character);

    /// <inheritdoc />
    // orig: sub_38529 exe 0x2D929 (Font.TextWidth): the sum of the glyph widths up to the first NUL, a 16-bit sum
    public int TextWidth(ReadOnlySpan<byte> text)
    {
        short width = 0;
        foreach (var character in text)
        {
            if (character == 0)
            {
                break;
            }
            width = (short)(width + Ui.GlyphWidth((sbyte)character));
        }
        return width;
    }

    /// <inheritdoc />
    // orig: sub_3848A exe 0x2D88A (Font.MaxGlyphWidth)
    public int MaxGlyphWidth() => Text.MaxGlyphWidth(out _);

    /// <inheritdoc />
    public int BitmapWidth(object bitmap, uint frame) => ((GuiBitmap)bitmap).Width(frame);

    /// <inheritdoc />
    public int BitmapHeight(object bitmap, uint frame) => ((GuiBitmap)bitmap).Height(frame);

    /// <summary>Stores one entry of the font's colour map in both shapes without touching the remap count.</summary>
    /// <param name="index">the colour index whose entry changes</param>
    /// <param name="colour">the entry</param>
    // orig: sub_3F0A4 exe 0x344A4 (DrawContext.SetFontColor): the byte at font + index + 8 is written, the remap count is not looked at
    public void StoreColor(int index, byte colour)
    {
        Ui.SetColor(index, colour);
        if ((uint)index < Font.ColorMapSize)
        {
            Text.ColorMap[index] = colour;
        }
    }

    /// <summary>Sets one entry of the font's colour map in both shapes, with the remap count kept as the remap routine keeps it.</summary>
    /// <param name="source">the colour index whose entry changes</param>
    /// <param name="destination">the colour it becomes</param>
    // orig: gfx_remap_font_color sub_1F156 exe 0x14556 (Font.Remap, which also keeps the count of the entries that differ from the identity) and sub_3F0A4 exe 0x344A4 (the bare store)
    public void SetColor(int source, int destination)
    {
        Text = Text.Remap((byte)source, (byte)destination);
        Ui.SetColor(source, (byte)destination);
        var count = (ushort)Text.RemapCount;
        WriteRemapCount(count);
    }

    // the remap count lives at +6 of the resource; UiFont has no setter for it, so the bytes it owns are reached through SetColor's index arithmetic (index -2 is +6)
    private void WriteRemapCount(ushort count)
    {
        Ui.SetColor(-2, (byte)count);
        Ui.SetColor(-1, (byte)(count >> 8));
    }

    /// <summary>Makes the parsed font the font of both shapes: its colour map and remap count are copied into the raw bytes (for code that remaps the text context's font on its own).</summary>
    /// <param name="font">a font with the glyphs of this one</param>
    public void Adopt(Font font)
    {
        ArgumentNullException.ThrowIfNull(font);
        Text = font;
        for (var colour = 0; colour < Font.ColorMapSize; colour++)
        {
            Ui.SetColor(colour, font.ColorMap[colour]);
        }
        WriteRemapCount((ushort)font.RemapCount);
    }

    /// <summary>The colour map entry of the raw font.</summary>
    public byte ColorOf(int source) => Ui.ByteAt(8 + source);

    /// <summary>Restores both shapes to the font as loaded.</summary>
    public void Reset()
    {
        Text = Font.Read(_image);
        for (var colour = 0; colour < Font.ColorMapSize; colour++)
        {
            Ui.SetColor(colour, _image[8 + colour]);
        }
        WriteRemapCount((ushort)(_image[6] | _image[7] << 8));
    }
}
