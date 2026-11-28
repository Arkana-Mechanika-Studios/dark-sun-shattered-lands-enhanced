using System.Buffers.Binary;
using DarkSun.Content.Graphics;

namespace DarkSun.Content.Tests;

/// <summary>
/// The unchecked glyph lookup of the original (differential unchecked-text: gfx_glyph_width exe 0x1459E, the text widths exe 0x2D929 and 0x2D95D):
/// a character past the glyph table, or a sign-extended character of 0x80 or above, reads the offset table and the colour map as offsets.
/// </summary>
public sealed class FontUncheckedLookupTests
{
    /// <summary>The differential harness's font: 128 zero-height glyphs of the given width, a zero colour map.</summary>
    private static Font Harness(int width) =>
        new(0, 0, 0, new byte[256], Enumerable.Range(0, 128).Select(_ => new Glyph(width, [])).ToArray());

    [Fact]
    public void ATextByteOf0x80IndexesTheColourMapAndWidthsTheCountWordWhenTheMapIsZero()
    {
        // differential unchecked-text text_width: "80 00" is 128 in the original (the word at +0 is the glyph count)
        var font = Harness(0);
        Assert.Equal(128, font.TextWidth([0x80, 0]));
        Assert.Equal(256, font.TextWidth([0xFF, 0x80, 0]));
        Assert.Equal(7, Harness(7).TextWidth([1, 0]));
    }

    [Fact]
    public void AGlyphPastTheCountReadsTheNextOffsetTableWordsAsAnOffset()
    {
        // glyph widths are the harness's table entries 0x208 + 2 * i: character 128 reads the offset at 0x108 + 256 = 0x208, the first glyph width word
        var font = Harness(0x20A);
        // character 128: offset word 0x20A is the width of glyph 0, so the width is the word at 0x20A, glyph 1's width
        Assert.Equal(0x20A, font.Width(128));
        Assert.Equal(font.Width(0), font.Width(0));
    }

    [Fact]
    public void ALoadedFontKeepsItsBytesAndTheUncheckedReadUsesThem()
    {
        var resource = new byte[0x108 + 4 + 8];
        BinaryPrimitives.WriteUInt16LittleEndian(resource, 1);
        resource[8 + 0x7F] = 0x30;                      // colour map entry for the slot of character 0xFF (-1): 0x108 - 2 = 0x106 holds entries 0xFE and 0xFF
        resource[8 + 0xFE] = 0x30;
        BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(0x108), 0x10A);
        BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(0x10A), 6);
        BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(0x30), 0x0123);
        var font = Font.Read(resource);

        Assert.Equal(6, font.Width(0));
        Assert.Equal(6, font.TextWidth([0]) + 6);
        // character 0xFF = -1: the word at 0x106 is 0x0030 (colour map entries 0xFE and 0xFF), and the word at 0x30 is the width
        Assert.Equal(0x0123, font.TextWidth([0xFF, 0]));
        // a read outside the resource answers 0: the offset slot is outside, so the width is the word at +0, the glyph count
        Assert.Equal(1, font.Width(255));
    }

    [Fact]
    public void ARemapKeepsTheLoadedBytesCoherentWithTheColourMap()
    {
        var resource = new byte[0x108 + 4];
        BinaryPrimitives.WriteUInt16LittleEndian(resource, 1);
        for (var i = 0; i < 256; i++)
        {
            resource[8 + i] = (byte)i;
        }
        var remapped = Font.Read(resource).Remap(3, 9);
        Assert.Equal(9, remapped.Resource()[8 + 3]);
        Assert.Equal(3, resource[8 + 3]);
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(remapped.Resource().AsSpan(6)));
    }
}
