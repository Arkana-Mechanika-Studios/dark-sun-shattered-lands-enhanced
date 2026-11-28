using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>A font of one height whose characters all have one width, with exceptions by character.</summary>
internal sealed class FixedFont(int height, int width, params (char Character, int Width)[] exceptions) : IGuiFontMetrics
{
    public int FontHeight { get; set; } = height;

    public int GlyphWidth(sbyte character)
    {
        foreach (var (c, w) in exceptions)
        {
            if (c == (char)(byte)character)
            {
                return w;
            }
        }
        return width;
    }
}

/// <summary>The text box layout and the text routines around it (src/DarkSun.Core/Frontend/GuiEbox.Layout.cs, GuiEbox.Text.cs): ebox_layout sub_3C1E2 and its callers' helpers from their assembly.</summary>
public sealed class GuiEboxLayoutTests
{
    // a box whose wrap width is the argument (right - left - 1), with an empty editor of 300 characters
    internal static GuiEbox Box(int wrapWidth)
    {
        WordList.Create(out var starts, 64);
        GuiLists.CreatePairList(out var pairs, 64);
        var box = new GuiEbox(starts!, pairs!) { Left = 0, Right = wrapWidth + 1, Text = new GapBuffer(new byte[300]) };
        box.Text.Command((int)GapOperation.Reset);
        return box;
    }

    private static byte[] Bytes(string text) => Encoding.ASCII.GetBytes(text);

    private static short[] Starts(GuiEbox box) => [.. Enumerable.Range(0, box.LineStarts.Count).Select(i => box.LineStarts[i])];

    private static short[] Heights(GuiEbox box) => [.. Enumerable.Range(0, box.LineHeights.Count).Select(i => box.LineHeights[i].X)];

    [Fact]
    public void ALineBreaksBeforeTheWordThatDoesNotFitWhenAWholeWordPrecedesIt()
    {
        var box = Box(20);                                  // four five-pixel characters per line, spaces counted
        var font = new FixedFont(9, 5);
        Assert.Equal(0, box.SetText(font, Bytes("ab cd ef gh")));
        // "ab " | "cd e" | "f gh": the break before 'd' moves the word "c" to the next line, but the break before 'f' has lost the previous word and breaks before the character
        Assert.Equal([0, 3, 7], Starts(box));
        Assert.Equal([9, 9, 9], Heights(box));
    }

    [Fact]
    public void AWordWithoutAPrecedingWordBreaksBeforeTheCharacter()
    {
        var box = Box(20);
        Assert.Equal(0, box.SetText(new FixedFont(9, 5), Bytes("abcdefgh")));
        Assert.Equal([0, 4], Starts(box));
        Assert.Equal([9, 9], Heights(box));
    }

    [Fact]
    public void ATextThatFitsIsOneLine()
    {
        var box = Box(100);
        Assert.Equal(0, box.SetText(new FixedFont(9, 5), Bytes("hello")));
        Assert.Equal([0], Starts(box));
        Assert.Equal([9], Heights(box));
    }

    [Fact]
    public void TheWidthTestIsUnsignedAndSpacesCount()
    {
        var box = Box(10);
        Assert.Equal(0, box.SetText(new FixedFont(9, 5), Bytes("a  b")));    // a, space: 10 fits exactly; the second space overflows
        Assert.Equal([0, 2], Starts(box));
    }

    [Fact]
    public void ReturnAndLineFeedBreakAndStartTheNextLineWithThemselves()
    {
        var box = Box(100);
        Assert.Equal(0, box.SetText(new FixedFont(9, 5), Bytes("ab\ncd")));
        Assert.Equal([0, 2], Starts(box));
        Assert.Equal([9, 9], Heights(box));
    }

    [Fact]
    public void AnEmptyLineHasTheHeightSeven()
    {
        var box = Box(100);
        Assert.Equal(0, box.SetText(new FixedFont(9, 5), Bytes("a\n\nb")));
        Assert.Equal([0, 1, 2], Starts(box));
        Assert.Equal([9, 7, 9], Heights(box));
    }

    [Fact]
    public void AnEmptyTextIsOneLineOfHeightSeven()
    {
        var box = Box(100);
        Assert.Equal(0, box.SetText(new FixedFont(9, 5), []));
        Assert.Equal([0], Starts(box));
        Assert.Equal([7], Heights(box));
        Assert.Equal(0, box.SelectedLine);
        Assert.Equal(0, box.CaretPosition);
    }

    [Fact]
    public void TheLayoutRebuildsTheListsFromScratch()
    {
        var box = Box(10);
        var font = new FixedFont(9, 5);
        box.SetText(font, Bytes("abcdefghij"));
        Assert.Equal(5, box.LineHeights.Count);
        box.SetText(font, Bytes("ab"));
        Assert.Equal([0], Starts(box));
        Assert.Equal([9], Heights(box));
    }

    [Fact]
    public void TheLayoutInvalidatesTheScrollCache()
    {
        var box = Box(100);
        box.ScrollCache.FirstLine = 3;
        box.SetText(new FixedFont(9, 5), Bytes("x"));
        Assert.Equal(-1, box.ScrollCache.FirstLine);
    }

    [Fact]
    public void AFontWithoutHeightOrWidthFailsTheLayout()
    {
        var noHeight = Box(100);
        Assert.Equal(-1, noHeight.SetText(new FixedFont(0, 5), Bytes("a")));
        var noWidth = Box(100);
        Assert.Equal(-1, noWidth.SetText(new FixedFont(9, 5, ('b', 0)), Bytes("ab")));
        // CR and LF are never measured, so a font that cannot measure them does not matter
        var lineFeed = Box(100);
        Assert.Equal(0, lineFeed.SetText(new FixedFont(9, 5, ('\n', 0)), Bytes("a\nb")));
    }

    [Fact]
    public void AThousandLinesFailBecauseTheListsHoldSixtyFour()
    {
        var box = Box(100);
        Assert.Equal(-1, box.SetText(new FixedFont(9, 5), Bytes(new string('\n', 70))));
        var fits = Box(100);
        Assert.Equal(0, fits.SetText(new FixedFont(9, 5), Bytes(new string('\n', 62))));
        Assert.Equal(63, fits.LineStarts.Count);
    }

    [Fact]
    public void TheCaretCellsFollowTheCaretThroughAWrap()
    {
        var box = Box(20);
        var font = new FixedFont(9, 5);
        box.SetText(font, Bytes("abcdefgh"));
        Assert.Equal(0, box.MoveCaretWhenEqual(font, 4, 4));                  // the caret moves before 'e', which starts the second line
        Assert.Equal(1, box.SelectedLine);
        Assert.Equal(4, box.CaretLineStart);
        Assert.Equal(4, box.CaretPosition);
        Assert.Equal(0, box.MoveCaretWhenEqual(font, 2, 2));
        Assert.Equal(0, box.SelectedLine);
        Assert.Equal(0, box.CaretLineStart);
        Assert.Equal(2, box.CaretPosition);
    }

    [Fact]
    public void TheCaretAtTheEndOfTheTextIsOnTheLastLine()
    {
        var box = Box(20);
        var font = new FixedFont(9, 5);
        box.SetText(font, Bytes("abcdefgh"));
        box.MoveCaretWhenEqual(font, 8, 8);
        Assert.Equal(1, box.SelectedLine);
        Assert.Equal(4, box.CaretLineStart);
        Assert.Equal(8, box.CaretPosition);
    }

    [Fact]
    public void TheCaretMovesWithAMovedWord()
    {
        var box = Box(20);
        var font = new FixedFont(9, 5);
        box.SetText(font, Bytes("ab cde"));                   // 'e' overflows: the word "cd" (from 3) moves to the second line
        Assert.Equal([0, 3], Starts(box));
        box.MoveCaretWhenEqual(font, 4, 4);                   // the caret is inside the moved word
        Assert.Equal(1, box.SelectedLine);
        Assert.Equal(3, box.CaretLineStart);
        Assert.Equal(4, box.CaretPosition);
    }

    [Fact]
    public void TheCaretMoveHappensOnlyWhenTheTwoWordsAreEqual()
    {
        var box = Box(100);
        var font = new FixedFont(9, 5);
        box.SetText(font, Bytes("abcd"));
        Assert.Equal(0, box.MoveCaretWhenEqual(font, 3, 4));
        Assert.Equal(0, box.CaretPosition);
        Assert.Equal(0, box.MoveCaretWhenEqual(font, 3, 3));
        Assert.Equal(3, box.CaretPosition);
        Assert.Equal((short)3, box.Text.First);
    }

    [Fact]
    public void TheMoveAnswersTheLayoutsFailure()
    {
        var box = Box(100);
        box.SetText(new FixedFont(9, 5), Bytes("abcd"));
        Assert.Equal(-1, box.MoveCaretWhenEqual(new FixedFont(0, 5), 2, 2));
    }

    [Fact]
    public void GetTextCopiesTheTextOutWithItsTerminator()
    {
        var box = Box(100);
        box.SetText(new FixedFont(9, 5), Bytes("hello world"));
        var buffer = new byte[20];
        Assert.Equal(0, box.GetText(buffer, 5));
        Assert.Equal("hello", Encoding.ASCII.GetString(buffer, 0, 5));
        Assert.Equal(0, buffer[5]);
        var all = new byte[20];
        box.GetText(all, 19);
        Assert.Equal("hello world", Encoding.ASCII.GetString(all, 0, 11));
        Assert.Equal(0, all[11]);
    }

    [Fact]
    public void SetTextStopsAtTheFirstZeroByte()
    {
        var box = Box(100);
        box.SetText(new FixedFont(9, 5), [(byte)'h', (byte)'i', 0, (byte)'x']);
        var buffer = new byte[10];
        box.GetText(buffer, 9);
        Assert.Equal("hi", Encoding.ASCII.GetString(buffer, 0, 2));
        Assert.Equal(0, buffer[2]);
        Assert.Equal((short)0, box.Text.First);                                // the load puts the gap at the start
    }

    // lines "ab " | "cd e" | "f gh" at 9 pixels each, everything visible
    private static GuiEbox PositionedBox()
    {
        var box = Box(20);
        box.SetText(new FixedFont(9, 5), Bytes("ab cd ef gh"));
        box.TextBottom = 100;
        box.SelectedLine = 0;
        box.TextTop = 2;
        box.Top = 10;
        box.TextLeft = 5;
        return box;
    }

    [Fact]
    public void ACharacterIsPlacedByTheHeightsAboveItAndTheWidthsBeforeIt()
    {
        var box = PositionedBox();
        var font = new FixedFont(9, 5);
        Assert.Equal(0, box.CharacterPosition(font, 5, out var x, out var y));
        Assert.Equal((15, 28), (x, y));                       // line 1 starts at 3: "cd" is 10 pixels from the text's left edge 5; two lines of 9 plus the top 10
        Assert.Equal(0, box.CharacterPosition(font, 0, out x, out y));
        Assert.Equal((5, 19), (x, y));
        Assert.Equal(0, box.CharacterPosition(font, 3, out x, out y));
        Assert.Equal((5, 28), (x, y));                        // the first character of a line: the line start is not a wide step
    }

    [Fact]
    public void AnOffsetBeyondTheLastLineStartIsOnTheLastLine()
    {
        var box = PositionedBox();
        Assert.Equal(0, box.CharacterPosition(new FixedFont(9, 5), 10, out var x, out var y));
        Assert.Equal((5 + 3 * 5, 37), (x, y));                // "f gh" starts at 7: three characters before offset 10
    }

    [Fact]
    public void OnlyPrintableCharactersAddToTheX()
    {
        var box = Box(100);
        var font = new FixedFont(9, 5);
        box.SetText(font, [(byte)'a', 0x80, 0x1F, (byte)'b']);
        box.TextLeft = 0;
        box.CharacterPosition(font, 3, out var x, out _);
        Assert.Equal(5, x);                                   // 'a' counts; the signed bytes 0x80 and 0x1F do not
    }

    [Fact]
    public void ALineThatIsNotVisibleLeavesTheSumInY()
    {
        var box = PositionedBox();
        box.TextBottom = 10;                                      // only the selected line 0 fits
        Assert.Equal(0, box.CharacterPosition(new FixedFont(9, 5), 5, out var x, out var y));
        Assert.Equal((0, 18), (x, y));
    }

    [Fact]
    public void AZeroSumIsTheFontHeightAndAZeroWidthFailsThePlacement()
    {
        var box = Box(100);
        var font = new FixedFont(9, 5);
        box.SetText(font, Bytes("ab"));
        box.LineHeights.Set(0, 0);
        box.TextBottom = 100;
        box.Top = 4;
        box.TextTop = 1;
        Assert.Equal(0, box.CharacterPosition(font, 0, out _, out var y));
        Assert.Equal(9 + 4, y);
        Assert.Equal(-1, box.CharacterPosition(new FixedFont(9, 0), 2, out _, out _));
    }
}
