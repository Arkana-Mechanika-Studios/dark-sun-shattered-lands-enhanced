using System.Buffers.Binary;
using DarkSun.Content.Graphics;

namespace DarkSun.Content.Tests;

/// <summary>The text measurement over a font and the UI font's raw addressing.</summary>
public sealed class FontMeasureTests
{
    /// <summary>A font of height 2 with glyph widths 0, 2, 5 at the offsets the table at 0x108 names.</summary>
    private static byte[] Widths()
    {
        var font = new byte[0x108 + 6 + 3 * 2 + 24];
        BinaryPrimitives.WriteUInt16LittleEndian(font, 3);
        BinaryPrimitives.WriteUInt16LittleEndian(font.AsSpan(2), 2);
        var glyphs = 0x108 + 6;
        for (var c = 0; c < 3; c++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(font.AsSpan(0x108 + 2 * c), (ushort)(glyphs + 2 * c));
        }
        BinaryPrimitives.WriteUInt16LittleEndian(font.AsSpan(glyphs + 2), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(font.AsSpan(glyphs + 4), 5);
        return font;
    }

    [Fact]
    public void TextWidthSumsTheGlyphWidthsUpToTheTerminator()
    {
        var font = Font.Read(Widths());
        Assert.Equal(2 + 5 + 5, font.TextWidth([1, 2, 2, 0, 2]));
        Assert.Equal(0, font.TextWidth([]));
        Assert.Equal(0, font.TextWidth([0, 1]));
    }

    [Fact]
    public void TheWidestGlyphStartsFromZeroAndAnEmptyFontIsAnError()
    {
        Assert.Equal(5, Font.Read(Widths()).MaxGlyphWidth(out var error));
        Assert.Equal(0, error);
        var empty = new byte[0x108];
        Assert.Equal(-1, Font.Read(empty).MaxGlyphWidth(out error));
        Assert.Equal(9, error);
    }

    [Fact]
    public void TheUiFontReadsWidthsThroughTheWordTableWithSignedCharacters()
    {
        var resource = Widths();
        var ui = new UiFont(resource);
        Assert.Equal(2, ui.Height);
        Assert.Equal(5, ui.GlyphWidth(2));
        Assert.Equal(0, ui.GlyphWidth(0));
        // a negative character indexes below the table (the colour map at +8) instead of being rejected: the word found there is a glyph offset
        resource[0x108 - 2] = 0x20;
        resource[0x108 - 1] = 0x00;
        Assert.Equal(BinaryPrimitives.ReadInt16LittleEndian(resource.AsSpan(0x20)), ui.GlyphWidth(-1));
    }

    [Fact]
    public void TheUiFontColourIsWrittenInPlaceAtEightPlusTheCharacterWithA16BitAddress()
    {
        var resource = Widths();
        var ui = new UiFont(resource);

        ui.SetColor(3, 0x40);
        ui.SetColor(-2, 0x41);                 // 16-bit address 6, below the colour map's first entry for character 0
        ui.SetColor(0x4000, 0x42);             // outside the loaded bytes: dropped

        Assert.Equal(0x40, resource[8 + 3]);
        Assert.Equal(0x41, resource[6]);
        Assert.DoesNotContain((byte)0x42, resource);
    }
}
