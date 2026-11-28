using System.Text;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>The text editor's gap move (exe 0x34DE2); the original has no cases for it, so the expectations are read from the symbolic assembly.</summary>
public sealed class GapBufferTests
{
    // "ab" + a gap of three (indices 2..4) + "cde"
    private static GapBuffer Buffer() => new(Encoding.ASCII.GetBytes("abxxxcde")) { First = 2, Last = 4 };

    private static string Text(GapBuffer buffer) =>
        Encoding.ASCII.GetString(buffer.Data, 0, buffer.First) + Encoding.ASCII.GetString(buffer.Data, buffer.Last + 1, buffer.Capacity - buffer.Last - 1);

    [Fact]
    public void MovingRightCarriesTheCharactersAfterTheGapAcrossIt()
    {
        var buffer = Buffer();

        buffer.MoveGap(2);

        Assert.Equal((short)4, buffer.First);
        Assert.Equal((short)6, buffer.Last);
        Assert.Equal("abcd", Encoding.ASCII.GetString(buffer.Data, 0, 4));
        Assert.Equal("abcde", Text(buffer));
    }

    [Fact]
    public void MovingLeftCarriesTheCharactersBeforeTheGapAcrossIt()
    {
        var buffer = Buffer();

        buffer.MoveGap(-2);

        Assert.Equal((short)0, buffer.First);
        Assert.Equal((short)2, buffer.Last);
        Assert.Equal("abcde", Text(buffer));
    }

    [Fact]
    public void ZeroLeavesTheBufferAlone()
    {
        var buffer = Buffer();
        var before = buffer.Data.ToArray();

        buffer.MoveGap(0);

        Assert.Equal(before, buffer.Data);
        Assert.Equal(((short)2, (short)4), (buffer.First, buffer.Last));
    }

    [Fact]
    public void TheMoveStopsAtTheEndOfTheTextArea()
    {
        var buffer = Buffer();

        buffer.MoveGap(10);

        // three characters follow the gap; the fourth step would put the gap end at the capacity
        Assert.Equal(((short)5, (short)7), (buffer.First, buffer.Last));
        Assert.Equal("abcde", Text(buffer));
    }

    [Fact]
    public void TheMoveStopsAtTheStartOfTheTextArea()
    {
        var buffer = Buffer();

        buffer.MoveGap(-10);

        Assert.Equal(((short)0, (short)2), (buffer.First, buffer.Last));
        Assert.Equal("abcde", Text(buffer));
    }

    [Fact]
    public void AGapAtTheEdgeDoesNotMoveFurther()
    {
        var buffer = new GapBuffer(new byte[4]) { First = 0, Last = 3 };

        buffer.MoveGap(1);
        buffer.MoveGap(-1);

        Assert.Equal(((short)0, (short)3), (buffer.First, buffer.Last));
    }

    [Fact]
    public void TheLeastAmountStepsRightBecauseItsAbsoluteValueIsItself()
    {
        // abs(-32768) is -32768 in 16 bits, so the step is -32768 / -32768 = +1, and the amount after the step is -32769 as a word: 32767
        var buffer = Buffer();

        buffer.MoveGap(short.MinValue);

        Assert.Equal(((short)5, (short)7), (buffer.First, buffer.Last));
        Assert.Equal("abcde", Text(buffer));
    }

    [Fact]
    public void TheAmountIsAWord()
    {
        var buffer = Buffer();

        buffer.MoveGap(0x10000 + 1);

        Assert.Equal(((short)3, (short)5), (buffer.First, buffer.Last));
    }
}
