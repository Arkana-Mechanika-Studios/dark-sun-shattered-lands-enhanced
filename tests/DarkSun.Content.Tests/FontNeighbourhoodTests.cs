using DarkSun.Content.Graphics;

namespace DarkSun.Content.Tests;

/// <summary>
/// The explicit neighbourhood past a font record (differential font-tail, verification-followup answer 6): an authored font and the loaded FONT/100 are the same
/// record type, and a lookup that leaves the record reads the owned words instead of clamping.
/// </summary>
public sealed class FontNeighbourhoodTests
{
    /// <summary>The font-tail harness: 128 zero-height glyphs of width 0x308, the word at +8 = 0x308, sixteen tail words from the end of the record (0x308).</summary>
    private static Font Authored(ushort[] tail)
    {
        var map = new byte[256];
        map[0] = 0x08;
        map[1] = 0x03;
        var font = new Font(0, 0, 0, map, Enumerable.Range(0, 128).Select(_ => new Glyph(0x308, [])).ToArray());
        Assert.Equal(0x308, font.Resource().Length);
        return font with { Neighbourhood = font.Neighbourhood.WithWords(0x308, tail) };
    }

    [Fact]
    public void ADirectGlyphPastTheCountReadsTheFirstTailWord()
    {
        var font = Authored([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        Assert.Equal(1, font.Width(128));       // the offset word at +0x208 is 0x308, the width word there is the tail's first
        Assert.Equal(0x308, font.Width(127));
    }

    [Fact]
    public void ASignedTextByteReadsTheOffsetAtPlus8AndTheTailWidthTheSumWrapsIn16Bits()
    {
        var font = Authored([0xFFFF, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        Assert.Equal(-1, (short)font.TextWidth([0x80, 0]));
        // two bytes of 0x80 sum 0xFFFF + 0xFFFF = 0x1FFFE: 16-bit wrap gives 0xFFFE
        Assert.Equal(-2, (short)font.TextWidth([0x80, 0x80, 0]));
        // the original's tail profile: 64 high bytes then NUL; 64 * 0xFFFF wraps to 0xFFC0
        Assert.Equal(-64, (short)font.TextWidth([.. Enumerable.Repeat((byte)0x80, 64), (byte)0]));
    }

    [Fact]
    public void AnOffsetNeitherTheRecordNorTheNeighbourhoodOwnsAnswersZero()
    {
        var font = Authored([5]);
        Assert.Equal(5, font.Width(128));
        Assert.Equal(0, font.Neighbourhood.WordAt(font.Resource(), 0x30A));    // past the one owned word
        Assert.Equal(5, font.Neighbourhood.WordAt(font.Resource(), 0x308));
    }

    [Fact]
    public void TheMaximumTakesTheSuppliedCountSignedAndLeavesTheErrorWordUnlessTheCountIsZero()
    {
        var font = Authored([1, 2]);
        var error = 0;
        Assert.Equal(-1, font.MaxGlyphWidth(0, ref error));
        Assert.Equal(9, error);
        error = 4;
        Assert.Equal(0x308, font.MaxGlyphWidth(3, ref error));
        Assert.Equal(4, error);                                   // not reset by a successful call
        Assert.Equal(0, font.MaxGlyphWidth(short.MinValue, ref error));    // count 32768: no iteration
        Assert.Equal(0, font.MaxGlyphWidth(-1, ref error));                // count 65535
        // a count past the glyph table reads the offset words as offsets; glyph 128 is the first tail word
        Assert.Equal(0x308, font.MaxGlyphWidth(129, ref error));
    }

    [Fact]
    public void TheUiFontViewOfTheSameBytesAgreesWithTheFont()
    {
        var font = Authored([0x1234]);
        var ui = new UiFont(font.Resource(), font.Neighbourhood);
        Assert.Equal(0x1234, (ushort)ui.GlyphWidth(-128));
        Assert.Equal(0x1234, ui.WordAt(0x308));
        Assert.Equal(font.Width(128), ui.WordAt(0x308));
    }
}
