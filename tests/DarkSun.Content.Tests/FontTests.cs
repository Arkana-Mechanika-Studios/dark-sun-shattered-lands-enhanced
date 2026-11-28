using System.Buffers.Binary;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;

namespace DarkSun.Content.Tests;

public sealed class FontTests
{
    /// <summary>A two-glyph font of height 2: glyph 0 has width 0, glyph 1 width 2.</summary>
    private static byte[] TwoGlyphs()
    {
        var font = new byte[0x108 + 4 + 2 + 2 + 4];
        BinaryPrimitives.WriteUInt16LittleEndian(font, 2);
        BinaryPrimitives.WriteUInt16LittleEndian(font.AsSpan(2), 2);
        for (var i = 0; i < 256; i++)
        {
            font[8 + i] = (byte)i;
        }
        BinaryPrimitives.WriteUInt16LittleEndian(font.AsSpan(0x108), 0x10C);
        BinaryPrimitives.WriteUInt16LittleEndian(font.AsSpan(0x10A), 0x10E);
        BinaryPrimitives.WriteUInt16LittleEndian(font.AsSpan(0x10E), 2);
        new byte[] { 1, 2, 3, 4 }.CopyTo(font, 0x110);
        return font;
    }

    [Fact]
    public void GlyphsAreReadByOffsetWithTheirWidths()
    {
        var font = Font.Read(TwoGlyphs());
        Assert.Equal(2, font.Height);
        Assert.Equal(2, font.Width(1));
        Assert.Equal([1, 2, 3, 4], font.Glyphs[1].Pixels);
        Assert.Null(font.Drawn(0));                     // zero width: not drawn
        Assert.Null(font.Drawn(2));                     // past the table
        Assert.Equal(2, font.Width(200));               // unchecked: the offset slot lies outside the resource (read as 0), so the width is the word at +0, the glyph count
    }

    [Fact]
    public void RemappingCountsEntriesAwayFromIdentity()
    {
        var font = Font.Read(TwoGlyphs());
        Assert.Equal((byte?)5, font.Paint(5));          // no remap: raw colours

        var red = font.Remap(5, 40);
        Assert.Equal(1, red.RemapCount);
        Assert.Equal((byte?)40, red.Paint(5));
        Assert.Equal(1, red.Remap(5, 41).RemapCount);   // already remapped: the count stays
        Assert.Equal(0, red.Remap(5, 5).RemapCount);    // back to identity

        var hidden = font.Remap(7, Font.Transparent);
        Assert.Null(hidden.Paint(7));                   // mapped FF is transparent
        Assert.Equal((byte?)8, hidden.Paint(8));
    }

    /// <summary>The player's UI font (RESOURCE.GFF FONT/100, only read): 256 glyphs of height 9 that fit the resource.</summary>
    [Fact]
    public void TheInstalledUiFontReads()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var archive = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "RESOURCE.GFF")));
        var font = Font.Read(archive.ReadChunk(Font.FontType, Font.UiFontId)!);
        Assert.Equal(256, font.Glyphs.Count);
        Assert.Equal(9, font.Height);
        Assert.NotNull(font.Drawn((byte)'A'));
        Assert.True(font.Width((byte)'A') > 0);
    }
}
