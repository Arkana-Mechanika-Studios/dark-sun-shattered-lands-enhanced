using System.Text;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>The text editor dispatcher (exe 0x34BF2); the original has no cases for it, so the expectations are read from the symbolic assembly.</summary>
public sealed class GapBufferCommandTests
{
    // "ab" + a gap of three (indices 2..4) + "cde"
    private static GapBuffer Buffer() => new(Encoding.ASCII.GetBytes("abxxxcde")) { First = 2, Last = 4 };

    private static string Text(GapBuffer b) =>
        Encoding.ASCII.GetString(b.Data, 0, b.First) + Encoding.ASCII.GetString(b.Data, b.Last + 1, b.Capacity - b.Last - 1);

    [Fact]
    public void InsertStoresTheLowByteAtTheGapStart()
    {
        var buffer = Buffer();

        Assert.Equal(0, buffer.Command((int)GapOperation.Insert, 0x1258)); // 0x58 = 'X'

        Assert.Equal("abXcde", Text(buffer));
        Assert.Equal((short)3, buffer.First);
        Assert.Equal((short)4, buffer.Last);
    }

    [Fact]
    public void InsertIsRefusedWhenTheGapSizeIsZero()
    {
        var buffer = Buffer();
        buffer.Last = 2; // gap size is last - first = 0: the editor keeps one spare character

        buffer.Command((int)GapOperation.Insert, 'Z');

        Assert.Equal((short)2, buffer.First);
        Assert.Equal("abx", Encoding.ASCII.GetString(buffer.Data, 0, 3));
    }

    [Fact]
    public void TheFlagCommandsSetAndClearTheirBits()
    {
        var buffer = Buffer();
        buffer.Flags = 0x10;

        buffer.Command((int)GapOperation.SetFlag2);
        Assert.Equal((ushort)0x12, buffer.Flags);
        buffer.Command((int)GapOperation.SetFlag4);
        Assert.Equal((ushort)0x16, buffer.Flags);
        buffer.Command((int)GapOperation.ClearFlag2);
        Assert.Equal((ushort)0x14, buffer.Flags);
        buffer.Command((int)GapOperation.ClearFlag4);
        Assert.Equal((ushort)0x10, buffer.Flags);
    }

    [Fact]
    public void ResetMakesTheGapTheWholeArea()
    {
        var buffer = Buffer();
        buffer.Word10 = 5;
        buffer.Word12 = 6;

        buffer.Command((int)GapOperation.Reset);

        Assert.Equal(((short)0, (short)7, (short)0, (short)0), (buffer.First, buffer.Last, buffer.Word10, buffer.Word12));
        Assert.Equal(8, buffer.Data.Length);
    }

    [Fact]
    public void InitialiseDropsTheTextAndSetsTheFlagWordToTwo()
    {
        var buffer = Buffer();
        buffer.Flags = 0x15;
        buffer.Word10 = 5;

        buffer.Command((int)GapOperation.Initialise);

        Assert.Empty(buffer.Data);
        Assert.Equal((ushort)0, buffer.Capacity);
        Assert.Equal((ushort)2, buffer.Flags);
        Assert.Equal(((short)0, (short)-1, (short)0), (buffer.First, buffer.Last, buffer.Word10));
    }

    [Fact]
    public void TheGapMovesOneCharacterAtATime()
    {
        var buffer = Buffer();

        buffer.Command((int)GapOperation.GapRight);
        Assert.Equal(((short)3, (short)5), (buffer.First, buffer.Last));
        buffer.Command((int)GapOperation.GapLeft);
        buffer.Command((int)GapOperation.GapLeft);
        Assert.Equal(((short)1, (short)3), (buffer.First, buffer.Last));
        Assert.Equal("abcde", Text(buffer));
    }

    [Fact]
    public void TheGapEndGrowsUpToTheCapacityAndTheGapStartDownToZero()
    {
        var buffer = Buffer();

        buffer.Command((int)GapOperation.GrowGapEnd);
        Assert.Equal((short)5, buffer.Last);
        buffer.Last = 6;
        buffer.Command((int)GapOperation.GrowGapEnd); // 7 < 8: allowed
        buffer.Command((int)GapOperation.GrowGapEnd); // 8 is not below 8: refused
        Assert.Equal((short)7, buffer.Last);

        buffer.Command((int)GapOperation.GrowGapStart);
        Assert.Equal((short)1, buffer.First);
        buffer.Command((int)GapOperation.GrowGapStart);
        buffer.Command((int)GapOperation.GrowGapStart); // first - 1 is negative: refused
        Assert.Equal((short)0, buffer.First);
    }

    [Fact]
    public void MoveToPutsTheGapAtAPosition()
    {
        var buffer = Buffer();

        buffer.Command((int)GapOperation.MoveTo, 4);
        Assert.Equal((short)4, buffer.First);
        Assert.Equal("abcde", Text(buffer));

        buffer.Command((int)GapOperation.MoveTo, 1);
        Assert.Equal((short)1, buffer.First);
        Assert.Equal("abcde", Text(buffer));
    }

    [Fact]
    public void CopyOutSkipsTheGapAndEndsWithANul()
    {
        var buffer = Buffer();
        var output = new byte[16];
        Array.Fill(output, (byte)'#');

        buffer.Command((int)GapOperation.CopyOut, transfer: new GapTransfer(0, 16, output));

        Assert.Equal("abcde\0", Encoding.ASCII.GetString(output, 0, 6));
        Assert.Equal((byte)'#', output[6]);
    }

    [Fact]
    public void CopyOutStartsAtTheTransferStartAndStopsAtTheLength()
    {
        var buffer = Buffer();
        var output = new byte[8];

        // the text is "abcde" (the gap is not counted): skip 1, take at most 3
        buffer.Command((int)GapOperation.CopyOut, transfer: new GapTransfer(1, 3, output));

        Assert.Equal("bcd\0", Encoding.ASCII.GetString(output, 0, 4));
    }

    [Fact]
    public void CopyOutWithTheGapAtTheStartOrTheEnd()
    {
        var atStart = new GapBuffer(Encoding.ASCII.GetBytes("xxxabc")) { First = 0, Last = 2 };
        var atEnd = new GapBuffer(Encoding.ASCII.GetBytes("abcxxx")) { First = 3, Last = 5 };
        var one = new byte[8];
        var two = new byte[8];

        atStart.Command((int)GapOperation.CopyOut, transfer: new GapTransfer(0, 8, one));
        atEnd.Command((int)GapOperation.CopyOut, transfer: new GapTransfer(0, 8, two));

        Assert.Equal("abc\0", Encoding.ASCII.GetString(one, 0, 4));
        Assert.Equal("abc\0", Encoding.ASCII.GetString(two, 0, 4));
    }

    [Fact]
    public void LoadCopiesTheTextAndPutsTheGapAtTheStart()
    {
        var buffer = new GapBuffer(new byte[8]);
        var source = Encoding.ASCII.GetBytes("hello");

        buffer.Command((int)GapOperation.Load, transfer: new GapTransfer(0, 5, source));

        Assert.Equal(((short)0, (short)2), (buffer.First, buffer.Last));
        Assert.Equal("hello", Text(buffer));
    }

    [Fact]
    public void LoadOfTheWholeCapacityStopsTheMoveOneShort()
    {
        var buffer = new GapBuffer(new byte[4]);

        buffer.Command((int)GapOperation.Load, transfer: new GapTransfer(0, 4, Encoding.ASCII.GetBytes("abcd")));

        // first = 4, last = 3: the move asks for 4 steps left; the fourth would put the gap end at -1, which the unsigned capacity test refuses
        Assert.Equal(((short)1, (short)0), (buffer.First, buffer.Last));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(16)]
    [InlineData(-1)]
    public void ACommandOutsideTheTableDoesNothingAndAnswersZero(int operation)
    {
        var buffer = Buffer();
        buffer.Flags = 9;

        Assert.Equal(0, buffer.Command(operation, 1));

        Assert.Equal(("abxxxcde", (short)2, (short)4, (ushort)9), (Encoding.ASCII.GetString(buffer.Data), buffer.First, buffer.Last, buffer.Flags));
    }
}
