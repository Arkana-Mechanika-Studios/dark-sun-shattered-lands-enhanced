using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The window text writer (src/DarkSun.Core/Frontend/GuiWindowText.cs): window_format_text sub_3B90D from its C.</summary>
public sealed class GuiWindowTextTests
{
    // 'H' is 7 wide, so the pen moves by 8 per glyph
    private sealed class Glyphs : IGuiGlyphPainter
    {
        public List<string> Calls { get; } = [];

        public void SelectUiFont() => Calls.Add("font");

        public void SetTextPosition(int x, int y) => Calls.Add($"pen {x},{y}");

        public int GlyphWidth(int character) => character == 'H' ? 7 : 3;

        public void DrawGlyph(int character) => Calls.Add($"glyph {character}");

        public void DrawFormatted(string format, object? value) => Calls.Add($"format {format} {value ?? "-"} ({value?.GetType().Name})");

        public void RemapFontColor(int source, int destination) => Calls.Add($"remap {source}->{destination}");

        public void MarkDirty(int left, int top, int right, int bottom) => Calls.Add($"dirty {left},{top} {right},{bottom}");
    }

    private static GuiOpenWindow At(int x, int y) => new(new GuiControls([])) { X = x, Y = y };

    [Fact]
    public void PlainCharactersAreGlyphsAndTheDirtyRectangleCoversThem()
    {
        var painter = new Glyphs();
        Assert.Equal(0, GuiWindowText.Write(At(100, 50), 3, 4, "Hi", painter));
        Assert.Equal(["font", "pen 103,54", "glyph 72", "glyph 105", "dirty 103,54 119,64"], painter.Calls);
    }

    [Fact]
    public void WithoutAWindowNothingIsDrawn()
    {
        var painter = new Glyphs();
        Assert.Equal(-1, GuiWindowText.Write(null, 3, 4, "Hi", painter));
        Assert.Empty(painter.Calls);
    }

    [Fact]
    public void AnEmptyTextStillMarksAnEmptyRectangleDirty()
    {
        var painter = new Glyphs();
        GuiWindowText.Write(At(0, 0), 5, 6, "", painter);
        Assert.Equal(["font", "pen 5,6", "dirty 5,6 5,16"], painter.Calls);
    }

    [Fact]
    public void NumbersGoThroughTheGamesFormatsAndAdvanceByFixedWidths()
    {
        var painter = new Glyphs();
        GuiWindowText.Write(At(0, 0), 0, 0, "%d%u%D%U%H%V", painter, -5, -1, 100000L, 0xFFFFFFFFu, 7, 9);
        Assert.Equal(
        [
            "font", "pen 0,0",
            "format %d -5 (Int16)",
            "format %u 65535 (UInt16)",
            "format %D 100000 (Int32)",
            "format %U 4294967295 (UInt32)",
            "format %H 7 (Int16)",
            "format %V 9 (Int16)",
            // 8 * (6 + 6 + 11 + 11 + 2 + 2) = 304
            "dirty 0,0 304,10",
        ], painter.Calls);
    }

    [Fact]
    public void ACharacterIsAGlyphOfTheSignedByte()
    {
        var painter = new Glyphs();
        GuiWindowText.Write(At(0, 0), 0, 0, "%c%c", painter, 65, 200);
        Assert.Equal(["glyph 65", "glyph -56"], painter.Calls.Skip(2).Take(2));
        Assert.Equal("dirty 0,0 16,10", painter.Calls[^1]);
    }

    [Fact]
    public void AStringIsOneGlyphPerCharacter()
    {
        var painter = new Glyphs();
        GuiWindowText.Write(At(0, 0), 0, 0, "<%s>", painter, "ab");
        Assert.Equal(["glyph 60", "glyph 97", "glyph 98", "glyph 62"], painter.Calls.Skip(2).Take(4));
        Assert.Equal("dirty 0,0 32,10", painter.Calls[^1]);
    }

    [Fact]
    public void AColourRemapTakesTwoArgumentsAndDoesNotMoveThePen()
    {
        var painter = new Glyphs();
        GuiWindowText.Write(At(0, 0), 0, 0, "%C!", painter, 3, 4);
        Assert.Equal(["remap 3->4", "glyph 33", "dirty 0,0 8,10"], painter.Calls.Skip(2));
    }

    [Fact]
    public void TheFixedTextFormatTakesNoArgumentAndDoesNotMoveThePen()
    {
        var painter = new Glyphs();
        GuiWindowText.Write(At(0, 0), 0, 0, "%P", painter);
        Assert.Equal(["format %P - ()", "dirty 0,0 0,10"], painter.Calls.Skip(2));
    }

    [Fact]
    public void AnUnknownFormatCharacterDrawsNothing()
    {
        var painter = new Glyphs();
        GuiWindowText.Write(At(0, 0), 0, 0, "%zA", painter);
        Assert.Equal(["glyph 65", "dirty 0,0 8,10"], painter.Calls.Skip(2));
    }

    [Fact]
    public void APercentSignAtTheEndEndsTheText()
    {
        var painter = new Glyphs();
        Assert.Equal(0, GuiWindowText.Write(At(0, 0), 0, 0, "A%", painter));
        Assert.Equal(["glyph 65", "dirty 0,0 8,10"], painter.Calls.Skip(2));
    }

    [Fact]
    public void ACharacterAboveSevenFHasANegativeGlyphNumber()
    {
        var painter = new Glyphs();
        GuiWindowText.Write(At(0, 0), 0, 0, "é", painter);
        Assert.Equal("glyph -23", painter.Calls[2]);
    }

    [Fact]
    public void ThePositionIsASixteenBitSumWithTheWindowOrigin()
    {
        var painter = new Glyphs();
        GuiWindowText.Write(At(0x7FFF, 0), 2, 0, "", painter);
        Assert.Equal("pen -32767,0", painter.Calls[1]);
        Assert.Equal("dirty -32767,0 -32767,10", painter.Calls[2]);
    }
}
