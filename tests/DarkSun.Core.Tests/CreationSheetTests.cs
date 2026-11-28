using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>
/// The label with a number of the ability rows (sub_6EC37) and the bullets beside them (sub_6EA3F), worked out by hand from the matched C and the
/// disassembly. The original has no captured case for them.
/// </summary>
public sealed class CreationSheetTests
{
    // the original writes the label's terminator one byte early (3931:004A + length for a label copied to 3931:004B), so the label loses its last character
    [Theory]
    [InlineData("STR: ", 7, "STR: 7")]
    [InlineData("STR: ", 0, "STR: 0")]
    [InlineData("STR: ", 10, "STR:10")]
    [InlineData("STR: ", 18, "STR:18")]
    [InlineData("", 3, " 3")]
    [InlineData("A", 0, " 0")]
    public void ALabelLosesItsLastCharacterThenGetsASpaceFirstBelowTen(string label, int value, string expected) =>
        Assert.Equal(expected, CreationSheet.Labelled(label, value));

    [Fact]
    public void ANegativeNumberIsNotBelowTenAsAnUnsignedValue()
    {
        Assert.Equal("MOD:-3", CreationSheet.Labelled("MOD: ", -3));
    }

    [Fact]
    public void ALongLabelIsCutAtEightyCharactersLessTheLastAndNothingMoreFits()
    {
        var label = new string('x', 100);
        Assert.Equal(new string('x', 79), CreationSheet.Labelled(label, 12));
        Assert.Equal(new string('x', 79), CreationSheet.Labelled(new string('x', 80), 5));
    }

    [Fact]
    public void ANumberIsCutSoTheTextStaysWithinSeventyNineCharacters()
    {
        var label = new string('y', 79);
        // 78 characters remain of the label: room for one more
        Assert.Equal(new string('y', 78) + "1", CreationSheet.Labelled(label, 12));
        Assert.Equal(new string('y', 79), CreationSheet.Labelled(new string('y', 80), 12));
        // the space for a number below ten takes the room first
        Assert.Equal(new string('y', 78) + " ", CreationSheet.Labelled(label, 3));
    }

    [Fact]
    public void TheBulletsAreSixPairsOfSquaresSevenRowsApart()
    {
        var rects = new List<(short, short, short, short, short)>();
        CreationSheet.Bullets(10, 20, 1, 0x5A, (a, b, c, d, e) => rects.Add((a, b, c, d, e)));
        Assert.Equal(12, rects.Count);
        Assert.Equal((10, 20, 13, 23, 0x5A), rects[0]);
        Assert.Equal((11, 21, 14, 24, 0x1F), rects[1]);
        Assert.Equal((10, 27, 13, 30, 0x5A), rects[2]);
        Assert.Equal((11, 56, 14, 59, 0x1F), rects[11]);
    }

    [Fact]
    public void TheShadowOffsetMovesTheSecondSquareInBothDirections()
    {
        var rects = new List<(short, short, short, short, short)>();
        CreationSheet.Bullets(0x1F, 8, 5, 3, (a, b, c, d, e) => rects.Add((a, b, c, d, e)));
        Assert.Equal((0x1F, 8, 0x22, 11, 3), rects[0]);
        Assert.Equal((0x24, 13, 0x27, 16, 0x1F), rects[1]);
    }
}
