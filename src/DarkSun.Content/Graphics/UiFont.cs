using System.Buffers.Binary;
using DarkSun.Core.Frontend;

namespace DarkSun.Content.Graphics;

/// <summary>
/// The resident GUI font as the control and text-field code measures it: the loaded FONT/100 resource addressed the way the original addresses it
/// (a word offset table at +0x108 indexed by the signed character, the glyph width word at that offset, the height word at +2). The scene renderer's
/// text context is a different object (<see cref="Font"/> is the typed reader the renderer uses).
/// </summary>
// orig: ui_glyph_width sub_3C193 exe 0x31593 matched; ui_font_height sub_3C1CA exe 0x315CA matched; sub_3F0A4 exe 0x344A4 matched (SetColor);
// tests: PrimitivesReplayTests, PrimitivesTests, FontMeasureTests
public sealed class UiFont : IGuiFontMetrics
{
    private const int TableOffset = 0x108;
    private const int ColorMapOffset = 8;
    private readonly byte[] _resource;
    private readonly FontNeighbourhood _neighbourhood;

    /// <param name="resource">the FONT/100 chunk, as loaded</param>
    /// <param name="neighbourhood">the bytes past the record the unchecked lookups can reach (<see cref="Font.Neighbourhood"/>); unknown when omitted</param>
    public UiFont(byte[] resource, FontNeighbourhood? neighbourhood = null)
    {
        ArgumentNullException.ThrowIfNull(resource);
        _resource = resource;
        _neighbourhood = neighbourhood ?? FontNeighbourhood.Unknown;
    }

    /// <summary>The font height: the word at +2.</summary>
    // orig: ui_font_height sub_3C1CA exe 0x315CA matched; tests: PrimitivesReplayTests
    public int Height => Word(2);

    /// <inheritdoc />
    int IGuiFontMetrics.FontHeight => Height;

    /// <summary>
    /// The width of a character: the signed byte indexes the word table at +0x108, the word found there is added to the font's offset (16 bits, no
    /// normalisation) and the signed word at that address is the width.
    /// </summary>
    // orig: ui_glyph_width sub_3C193 exe 0x31593 matched; tests: PrimitivesReplayTests
    // C: the character is a signed byte (cwde), so 0x80..0xFF index below the table (the colour map) and the original overreads rather than rejecting them;
    // the address arithmetic is 16-bit throughout (add bx,ax; [bx+0x108]; add dx,word), so a large glyph offset wraps inside the 64 KiB segment.
    // DIVERGENCE: a read outside the resource bytes (the original would read whatever lies in the segment) answers 0.
    public int GlyphWidth(sbyte character)
    {
        var slot = (ushort)(2 * character);
        return (short)Word(Word((ushort)(slot + TableOffset)));
    }

    /// <summary>
    /// Sets the colour a character is plotted with: the byte at +8 + index of the resource (the colour map that precedes the glyph table). A colour of 0 makes
    /// the character's pixels transparent for the text drawing. The resource is changed in place, as the original changes its loaded font.
    /// </summary>
    /// <param name="index">the character (a word; the address arithmetic is 16-bit, so a negative index reaches below the map)</param>
    /// <param name="color">the colour byte</param>
    // orig: sub_3F0A4 exe 0x344A4 matched (the active font's byte at font + index + 8)
    // C: the address is font offset + index + 8 with the offset a 16-bit word, so it wraps inside the 64 KiB segment and the index is not checked against 256.
    // DIVERGENCE: a write outside the loaded bytes (the original writes into whatever lies in the segment) is dropped.
    public void SetColor(int index, byte color)
    {
        var at = (ushort)(index + ColorMapOffset);
        if (at < _resource.Length)
        {
            _resource[at] = color;
        }
    }

    /// <summary>The word at a 16-bit offset of the font's segment, for the glyph drawing; 0 where the offset lies outside the loaded bytes.</summary>
    // orig: sub_3EF20 exe 0x34320 reads the glyph offset (+0x108 + 2 * character), the width (the word at the glyph) and the height (+2) through the far pointer to the font
    public int WordAt(int offset) => Word((ushort)offset);

    /// <summary>The byte at a 16-bit offset of the font's segment, for the glyph drawing; 0 where the offset lies outside the loaded bytes.</summary>
    // orig: sub_3EF20 exe 0x34320 reads a glyph's pixel bytes and the colour map entry (+8 + the pixel byte) through the far pointer to the font
    public byte ByteAt(int offset) => _neighbourhood.ByteAt(_resource, offset);

    /// <summary>A little-endian word at a 16-bit offset of the resource; 0 where the offset lies outside the loaded bytes.</summary>
    private int Word(int offset) => _neighbourhood.WordAt(_resource, offset);
}
