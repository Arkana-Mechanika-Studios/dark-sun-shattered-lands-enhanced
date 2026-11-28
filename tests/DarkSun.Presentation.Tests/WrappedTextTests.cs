namespace DarkSun.Presentation.Tests;

/// <summary>
/// The word-wrapped text (sub_1FB9B exe 0x14F9B and its four alignment routines), worked out by hand from the disassembly: letters are 5 pixels wide, the space 3, the
/// font 8 high; the original has no captured case for it.
/// </summary>
public sealed class WrappedTextTests
{
    private static TextRig Rig(string text, int alignment = 0, int width = 40, int height = 40)
    {
        var rig = new TextRig(width, height);
        rig.Context.Source = new TextPointer(TextRig.Bytes(text + "\0"), 0);
        rig.Context.Alignment = (ushort)alignment;
        return rig;
    }

    private static string Cells(TextRig rig) => string.Join(" ", rig.Sink.Drawn.Select(d => $"{d.Character}{d.X},{d.Y}"));

    [Fact]
    public void AWordIsKeptOnTheLineItFitsAndTheNextLineStartsAtTheLeftEdgeAfterTheSpaces()
    {
        var rig = Rig("ab cd ef gh ij");
        rig.Engine.DrawWrappedText(0);
        // the window is 40 wide (x 10..49): "ab cd ef" is 36, a ninth character would pass the edge
        Assert.Equal("a10,30 b15,30  20,30 c23,30 d28,30  33,30 e36,30 f41,30 g10,38 h15,38  20,38 i23,38 j28,38", Cells(rig));
        Assert.Equal(1, rig.Sink.LineFeeds);
        Assert.Equal((ushort)0, rig.Engine.ScrollDeferred);
    }

    [Fact]
    public void ALineFeedInTheTextBreaksTheLineAndSpacesAfterItAreKept()
    {
        var rig = Rig("ab\n  cd");
        rig.Engine.DrawWrappedText(0);
        Assert.Equal("a10,30 b15,30  10,38  13,38 c16,38 d21,38", Cells(rig));
        Assert.Equal(1, rig.Sink.LineFeeds);
    }

    [Fact]
    public void ARightAlignedLineEndsAtTheRightEdge()
    {
        var rig = Rig("ab cd ef gh ij", 1);
        rig.Engine.DrawWrappedText(0);
        // line 1 is 36 wide: x = 49 - 36 + 1 = 14; line 2 is 23 wide: x = 27
        Assert.Equal(("a", 14, 30), (rig.Sink.Drawn[0].Character.ToString(), rig.Sink.Drawn[0].X, rig.Sink.Drawn[0].Y));
        Assert.Equal(('g', 27, 38), rig.Sink.Drawn[8]);
    }

    [Fact]
    public void ACentredLineGetsHalfTheSpareRoomRoundedUp()
    {
        var rig = Rig("ab cd ef gh ij", 2);
        rig.Engine.DrawWrappedText(0);
        // room 40: line 1 spare 4 -> 2; line 2 spare 17 -> 9
        Assert.Equal(('a', 12, 30), rig.Sink.Drawn[0]);
        Assert.Equal(('g', 19, 38), rig.Sink.Drawn[8]);
    }

    [Fact]
    public void ALineWiderThanTheRoomIsPlacedAtTheLeftEdgeWhateverTheAlignment()
    {
        // the next line "kl" (10 wide) is placed by the alignment: right at 49 - 10 + 1, centred at 10 + (30 + 1 >> 1), justified (the last line) as it is
        foreach (var (alignment, second) in new[] { (1, 40), (2, 25), (3, 10) })
        {
            var rig = Rig("abcdefghij kl", alignment);
            rig.Engine.DrawWrappedText(0);
            Assert.Equal(('a', 10, 30), rig.Sink.Drawn[0]);
            Assert.Equal(('j', 55, 30), rig.Sink.Drawn[9]);                      // a word wider than the room stands on a line of its own and passes the edge
            Assert.Equal(('k', second, 38), rig.Sink.Drawn[10]);
        }
    }

    [Fact]
    public void AJustifiedLineSpreadsTheRoomOverItsSpaces()
    {
        var rig = Rig("ab cd ef gh ij", 3);
        rig.Engine.DrawWrappedText(0);
        // line 1: after "ab" the cursor is at 20 with 26 pixels of line left and 49 - 20 + 1 = 30 of room: 4 over 2 spaces, 2 each
        Assert.StartsWith("a10,30 b15,30  20,30 c25,30 d30,30  35,30 e40,30 f45,30", Cells(rig), StringComparison.Ordinal);
        // the last line is drawn as it is
        Assert.Equal(('g', 10, 38), rig.Sink.Drawn[8]);
        Assert.Equal(('j', 28, 38), rig.Sink.Drawn[12]);
    }

    [Fact]
    public void TheRemainderOfAJustifiedLineGoesToTheFirstSpaces()
    {
        var rig = Rig("ab cd ef gh ij", 3, width: 41);
        rig.Engine.DrawWrappedText(0);
        // 5 over 2 spaces: quotient 2, remainder 1: the first space is 3 wide more, the second 2
        Assert.StartsWith("a10,30 b15,30  20,30 c26,30 d31,30  36,30 e41,30 f46,30", Cells(rig), StringComparison.Ordinal);
    }

    [Fact]
    public void ALineEndedByALineFeedIsNotJustified()
    {
        var rig = Rig("ab cd\nef", 3);
        rig.Engine.DrawWrappedText(0);
        Assert.Equal("a10,30 b15,30  20,30 c23,30 d28,30 e10,38 f15,38", Cells(rig));
    }

    [Fact]
    public void AJustifiedSpaceThatWouldGetMoreThanAByteOfRoomRaisesTheDivideErrorOfTheOriginal()
    {
        // "a b" followed by a word too long for the rest of a 300-wide line: 287 pixels of room over one space
        var rig = Rig("a b " + new string('c', 60), 3, width: 300);
        Assert.Throws<InvalidOperationException>(() => rig.Engine.DrawWrappedText(0));
    }

    [Fact]
    public void FromTheFirstLineThePagePausesWhereTheNextLineWouldScrollAndTheCountIsKept()
    {
        // a 24-row window holds three 8-row lines: the third line feed would scroll
        var rig = Rig("aa bb cc dd ee ff gg hh", width: 20, height: 24);
        rig.Engine.DrawWrappedText(1);
        Assert.Equal("a10,30 a15,30 b10,38 b15,38 c10,46 c15,46", Cells(rig));
        Assert.Equal((ushort)1, rig.Engine.ScrollPending);
        Assert.Equal((ushort)0, rig.Engine.ScrollDeferred);                      // the page mode is over
        Assert.Equal(3, rig.Sink.LineFeeds);
    }

    [Fact]
    public void AStartLineSkipsTheLinesBeforeItWithoutDrawingThem()
    {
        var rig = Rig("aa bb cc dd ee ff gg hh", width: 20, height: 24);
        rig.Engine.DrawWrappedText(3);
        Assert.Equal("c10,30 c15,30 d10,38 d15,38 e10,46 e15,46", Cells(rig));
        Assert.Equal((ushort)1, rig.Engine.ScrollPending);
    }

    [Fact]
    public void WithoutAStartLineTheSurfaceScrollsWhenItIsFull()
    {
        var rig = Rig("aa bb cc dd ee ff gg hh", width: 20, height: 24);
        var before = (byte[])rig.Page.Pixels.Clone();
        rig.Engine.DrawWrappedText(0);
        Assert.Equal(8, rig.Sink.Drawn.Count / 2);
        Assert.Equal(new[] { 30, 38, 46, 46, 46, 46, 46, 46 }, rig.Sink.Drawn.Where((_, k) => k % 2 == 0).Select(d => d.Y).ToArray());
        Assert.Equal((ushort)0, rig.Engine.ScrollPending);
        Assert.NotEqual(before, rig.Page.Pixels);
    }

    [Fact]
    public void AnEmptyTextDrawsNothing()
    {
        var rig = Rig("");
        rig.Engine.DrawWrappedText(0);
        Assert.Empty(rig.Sink.Drawn);
        Assert.Equal(0, rig.Sink.LineFeeds);
    }

    [Fact]
    public void ATextWithoutATerminatingZeroEndsAtTheEndOfItsBuffer()
    {
        var rig = new TextRig();
        rig.Context.Source = new TextPointer(TextRig.Bytes("ab"), 0);
        rig.Engine.DrawWrappedText(0);
        Assert.Equal("ab", rig.Sink.Text);
    }

    [Fact]
    public void TheTextIsDrawnFromTheOffsetOfItsPointer()
    {
        var rig = new TextRig();
        rig.Context.Source = new TextPointer(TextRig.Bytes("xxab\0"), 2);
        rig.Engine.DrawWrappedText(0);
        Assert.Equal("ab", rig.Sink.Text);
    }

    [Fact]
    public void ASurfaceTooNarrowForACharacterStopsInsteadOfLoopingForEver()
    {
        var rig = Rig(" ab", width: 2, height: 40);
        rig.Engine.DrawWrappedText(0);
        Assert.True(rig.Sink.Drawn.Count < 10);
    }
}
