using System.Text;
using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The text box key handler and click (src/DarkSun.Core/Frontend/GuiEbox.Input.cs): sub_3CCE3, sub_3D012 and sub_3CFA9 from their assembly.</summary>
public sealed class GuiEboxInputTests
{
    private static readonly FixedFont Font = new(9, 5);

    private sealed class Rig
    {
        public Rig(string text = "ab\rcd\ref", ushort flags = GuiEbox.SelectableFlag)
        {
            (Box, Window) = GuiEboxDrawTests.Make(text);
            Box.Flags = flags;
            Draw = new DrawRig();
            Highlight = new GuiEboxHighlight(new LoggingSurfaces(Draw.Log), Draw.Cursor);
            Errors = new GuiErrorState();
        }

        public GuiEbox Box { get; }

        public GuiOpenWindow Window { get; }

        public DrawRig Draw { get; }

        public GuiEboxHighlight Highlight { get; }

        public GuiErrorState Errors { get; }

        public int Key(int key) => Box.HandleKey(key, Font, Draw.Services, Highlight, 3, Errors);

        public string Text()
        {
            var bytes = new byte[300];
            Box.GetText(bytes, 299);
            return Encoding.Latin1.GetString(bytes, 0, Array.IndexOf(bytes, (byte)0));
        }

        public bool Drew => Draw.Log.Contains("cursor-erase-agree");
    }

    [Theory]
    [InlineData(0x0001)]
    [InlineData(0x0040)]
    [InlineData(0x0080)]
    [InlineData(0x011B)]
    [InlineData(0x0801)]
    [InlineData(0x0880)]
    public void TheModifierCodesAndEscapeDoNothingAndAnswerZero(int key)
    {
        var rig = new Rig();
        rig.Highlight.PendingCommand = 5;
        Assert.Equal(0, rig.Key(key));
        Assert.Empty(rig.Draw.Log);
        Assert.Equal(0, rig.Highlight.PendingCommand);
        Assert.Equal("ab\rcd\ref", rig.Text());
    }

    [Fact]
    public void ACharacterIsInsertedAtTheCaretAndTheBoxIsLaidOutAndDrawnAgain()
    {
        var rig = new Rig();
        Assert.Equal(0, rig.Key('X'));
        Assert.Equal("Xab\rcd\ref", rig.Text());
        Assert.True(rig.Drew);
        Assert.Equal(1, rig.Box.Text.First);
        Assert.Equal(1, rig.Box.CaretPosition);
        Assert.Equal(3, rig.Box.LineStarts.Count);
    }

    [Fact]
    public void TheHighScanCodeIsIgnoredForACharacterOnlyItsLowByteCounts()
    {
        var rig = new Rig();
        Assert.Equal(0, rig.Key(0x1E61));                 // 'a' with its scan code
        Assert.Equal("aab\rcd\ref", rig.Text());
    }

    [Theory]
    [InlineData(0x1F)]
    [InlineData(0x7F)]
    [InlineData(0xE9)]
    [InlineData(0x0000)]
    public void ACharacterThatIsNotPrintableIsNotTakenAndNothingIsDrawn(int key)
    {
        var rig = new Rig();
        Assert.Equal(1, rig.Key(key));
        Assert.Equal("ab\rcd\ref", rig.Text());
        Assert.Empty(rig.Draw.Log);
    }

    [Fact]
    public void TheBareCodeOfTheLetterRIsATableKeyThatEditsNothing()
    {
        var rig = new Rig();
        Assert.Equal(0, rig.Key(0x0052));
        Assert.Equal("ab\rcd\ref", rig.Text());
        Assert.True(rig.Drew);                            // it goes on to the redraw step
    }

    [Fact]
    public void LineFeedAndCarriageReturnAreCharactersOfTheText()
    {
        var rig = new Rig("x");
        Assert.Equal(0, rig.Key(0x000A));
        Assert.Equal(0, rig.Key(0x000D));
        Assert.Equal("\n\rx", rig.Text());
    }

    [Fact]
    public void TheFirstKeyAfterTheBoxWasCreatedEmptiesTheTextAndOnlyTheFirst()
    {
        var rig = new Rig();
        rig.Box.ScrollCache.ReplaceOnNextKey = true;
        rig.Key('Q');
        Assert.Equal("Q", rig.Text());
        Assert.False(rig.Box.ScrollCache.ReplaceOnNextKey);
        rig.Key(0x1352);                                  // 'R' with its scan code (the bare code 0x0052 is a key of the table)
        Assert.Equal("QR", rig.Text());
    }

    [Fact]
    public void ACursorKeyDoesNotEmptyTheTextButClearsTheReplaceWord()
    {
        var rig = new Rig();
        rig.Box.ScrollCache.ReplaceOnNextKey = true;
        rig.Key(0x4D00);
        Assert.Equal("ab\rcd\ref", rig.Text());
        Assert.False(rig.Box.ScrollCache.ReplaceOnNextKey);
    }

    [Fact]
    public void RightAndLeftMoveTheCaretOneCharacter()
    {
        var rig = new Rig();
        Assert.Equal(0, rig.Key(0x4D00));
        Assert.Equal(1, rig.Box.CaretPosition);
        Assert.Equal(0, rig.Key(0x4D00));
        Assert.Equal(2, rig.Box.CaretPosition);
        Assert.Equal(0, rig.Key(0x4B00));
        Assert.Equal(1, rig.Box.CaretPosition);
        Assert.Equal("ab\rcd\ref", rig.Text());
    }

    [Fact]
    public void BackspaceAndDeleteRemoveTheCharacterBeforeAndAfterTheCaret()
    {
        var rig = new Rig();
        rig.Key(0x4D00);
        rig.Key(0x4D00);                                  // caret after "ab"
        rig.Key(0x0E08);
        Assert.Equal("a\rcd\ref", rig.Text());
        rig.Key(0x5300);
        Assert.Equal("acd\ref", rig.Text());
    }

    [Fact]
    public void HomeAndEndMoveTheCaretToTheEndsOfTheText()
    {
        var rig = new Rig();
        Assert.Equal(0, rig.Key(0x4F00));
        Assert.Equal(8, rig.Box.CaretPosition);
        Assert.Equal(0, rig.Key(0x4700));
        Assert.Equal(0, rig.Box.CaretPosition);
    }

    [Fact]
    public void UpAndDownMoveTheCaretToTheStartOfTheNeighbouringLine()
    {
        var rig = new Rig();
        Assert.Equal(0, rig.Key(0x5000));
        Assert.Equal((1, 2), (rig.Box.SelectedLine, rig.Box.CaretPosition));
        Assert.Equal(0, rig.Key(0x5000));
        Assert.Equal((2, 5), (rig.Box.SelectedLine, rig.Box.CaretPosition));
        Assert.Equal(0, rig.Key(0x4800));
        Assert.Equal((1, 2), (rig.Box.SelectedLine, rig.Box.CaretPosition));
    }

    [Fact]
    public void UpOnTheFirstLineAndDownOnTheLastAnswerOneAndDoNothing()
    {
        var rig = new Rig();
        Assert.Equal(1, rig.Key(0x4800));
        Assert.Empty(rig.Draw.Log);
        rig.Key(0x5000);
        rig.Key(0x5000);
        rig.Draw.Log.Clear();
        Assert.Equal(1, rig.Key(0x5000));
        Assert.Empty(rig.Draw.Log);
        Assert.Equal(2, rig.Box.SelectedLine);
    }

    [Fact]
    public void EnterInABoxWithACommandEndsTheHighlightAndSendsTheCommand()
    {
        var rig = new Rig(flags: GuiEbox.SelectableFlag | GuiEbox.EnterCommandFlag);
        rig.Box.EnterCommand = 0x42;
        rig.Highlight.Activate(rig.Box, Font, rig.Draw.Services, 3, rig.Errors);
        rig.Draw.Log.Clear();
        Assert.Equal(0, rig.Key(0x1C0D));
        Assert.Equal(0x42, rig.Highlight.PendingCommand);
        Assert.Equal(0, rig.Highlight.Mode);
        Assert.Equal(0, rig.Box.Flags & GuiEbox.ActiveFlag);
        Assert.Equal("ab\rcd\ref", rig.Text());
        Assert.Contains("copy 6>5", rig.Draw.Log);          // the pixels under the caret are put back
    }

    [Fact]
    public void EnterInABoxOfOneLineWithoutACommandDoesNothing()
    {
        var rig = new Rig();
        Assert.Equal(0, rig.Key(0x1C0D));
        Assert.Equal("ab\rcd\ref", rig.Text());
        Assert.Empty(rig.Draw.Log);
        Assert.Equal(0, rig.Highlight.PendingCommand);
    }

    [Fact]
    public void EnterWithTheCommandFlagButNoCommandIsTheMultiLineRuleOrNothing()
    {
        var one = new Rig(flags: GuiEbox.EnterCommandFlag);
        Assert.Equal(0, one.Key(0x1C0D));
        Assert.Equal("ab\rcd\ref", one.Text());
        var many = new Rig(flags: GuiEbox.EnterCommandFlag | GuiEbox.MultiLineFlag);
        Assert.Equal(0, many.Key(0x1C0D));
        Assert.Equal("\rab\rcd\ref", many.Text());
    }

    [Fact]
    public void EnterInAMultiLineBoxIsACharacter()
    {
        var rig = new Rig(flags: GuiEbox.MultiLineFlag);
        Assert.Equal(0, rig.Key(0x1C0D));
        Assert.Equal("\rab\rcd\ref", rig.Text());
        Assert.Equal(4, rig.Box.LineStarts.Count);
    }

    [Fact]
    public void TheCaretIsPlacedAndDrawnAfterAKeyWithTheHeightOfItsLine()
    {
        var rig = new Rig();
        rig.Highlight.Activate(rig.Box, Font, rig.Draw.Services, 3, rig.Errors);
        rig.Draw.Log.Clear();
        rig.Draw.Recorder.Calls.Clear();
        rig.Highlight.CaretHeight = 3;
        rig.Key(0x4D00);
        Assert.Equal(7, rig.Highlight.CaretX);                    // the text area's left edge 2 plus the width of 'a'
        Assert.Equal((short)9, rig.Highlight.CaretHeight);
        Assert.Contains("line 7,1 7,9 104", rig.Draw.Recorder.Calls);
    }

    [Theory]
    [InlineData(7, 14, 1, 2, 4)]          // on line 1 ("\rcd", starts at 2), between the c and the d: x = 2 + 5, y = 18 - 4 (half the caret height)
    [InlineData(300, 14, 1, 2, 4)]        // far right of line 1: its last position (the next position belongs to line 2)
    [InlineData(0, 14, 1, 2, 2)]          // far left: the start of the line
    [InlineData(7, -40, 0, 0, 1)]         // above the box: the first line, nearest in x
    [InlineData(7, 100, 2, 5, 7)]         // below the box: the last line
    [InlineData(7, 300, 0, 0, 0)]         // too far away: no position beats the first best distance (9999 + 65000), so the caret goes to the start
    public void TheCaretGoesToTheCharacterNearestToThePoint(int x, int y, int line, int lineStart, int position)
    {
        var rig = new Rig();
        rig.Highlight.Target = rig.Window;
        rig.Highlight.CaretHeight = 8;
        Assert.Equal(0, rig.Box.PlaceCaretAt(x, y, Font, rig.Draw.Services, rig.Highlight, 3, rig.Errors, out var selected, out var start, out var at));
        Assert.Equal((line, lineStart, position), (selected, start, at));
        Assert.Equal((line, lineStart, position), (rig.Box.SelectedLine, rig.Box.CaretLineStart, rig.Box.CaretPosition));
    }

    [Fact]
    public void ThePlacementDrawsTheCaretWithTheHeightItWasGiven()
    {
        var rig = new Rig();
        rig.Highlight.Mode = 1;
        rig.Highlight.Box = rig.Box;
        rig.Highlight.Target = rig.Window;
        rig.Highlight.CaretHeight = 8;
        rig.Box.PlaceCaretAt(7, 14, Font, rig.Draw.Services, rig.Highlight, 3, rig.Errors, out _, out _, out _);
        Assert.Equal((7, 9), (rig.Highlight.CaretX, rig.Highlight.CaretY));      // the box scrolled to line 1, the first visible line
        Assert.Contains("line 7,2 7,9 104", rig.Draw.Log);
        Assert.Equal((short)8, rig.Highlight.CaretHeight);
    }

    [Fact]
    public void AClickActivatesTheBoxAndPutsTheCaretOnTheNearestCharacter()
    {
        var rig = new Rig();
        Assert.Equal(0, rig.Box.Click(7, 14, Font, rig.Draw.Services, rig.Highlight, 3, rig.Errors));
        Assert.Same(rig.Box, rig.Highlight.Box);
        Assert.Equal(1, rig.Highlight.Mode);
        Assert.Equal((1, 2, 4), (rig.Box.SelectedLine, rig.Box.CaretLineStart, rig.Box.CaretPosition));
        Assert.True(rig.Drew);
    }

    [Fact]
    public void AClickOnTheBoxThatHasTheHighlightDoesNotActivateItAgain()
    {
        var rig = new Rig();
        rig.Highlight.Activate(rig.Box, Font, rig.Draw.Services, 3, rig.Errors);
        rig.Highlight.BlinkCounter = 5;
        rig.Box.Click(7, 14, Font, rig.Draw.Services, rig.Highlight, 3, rig.Errors);
        Assert.Equal(5, rig.Highlight.BlinkCounter);
    }
}
