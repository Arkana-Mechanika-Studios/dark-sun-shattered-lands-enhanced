using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The line point generator sub_18AFE exe 0xDEFE and its buffer setter sub_18B92 exe 0xDF92, worked out by hand from the original's
/// code: the integer line walk of exe 0xDE24 (error words start at half the step count), storing every point after the first.
/// </summary>
public sealed class LinePointsTests
{
    private static ushort[] Run(int x1, int y1, int x2, int y2, int words, int length)
    {
        var line = new LinePoints();
        var buffer = new ushort[words];
        Array.Fill(buffer, (ushort)0xAAAA);
        line.SetBuffer(buffer, length);
        Assert.Same(buffer, line.Generate(x1, y1, x2, y2));
        return buffer;
    }

    [Fact]
    public void ALevelLineStoresEveryPointAfterTheFirst()
    {
        // steps 3: the x moves at every step, the y never
        Assert.Equal([1, 0, 2, 0, 3, 0, 0xAAAA, 0xAAAA], Run(0, 0, 3, 0, 8, 16));
    }

    [Fact]
    public void ADiagonalFollowsTheErrorWords()
    {
        // 4 steps, x distance 4, y distance 2: the errors start at 2; y moves on the 1st and 3rd steps
        Assert.Equal([1, 1, 2, 1, 3, 2, 4, 2, 0xAAAA, 0xAAAA], Run(0, 0, 4, 2, 10, 20));
        // backwards: both steps are -1
        Assert.Equal([3, 1, 2, 1, 1, 0, 0, 0, 0xAAAA, 0xAAAA], Run(4, 2, 0, 0, 10, 20));
    }

    [Fact]
    public void AMostlyVerticalLineStepsTheLargerDistance()
    {
        // 3 steps, x distance 1: the x error starts at 1 and gains 1 a step: 2, 3, 4; it meets 3 on the 2nd step
        Assert.Equal([0, 1, 1, 2, 1, 3, 0xAAAA, 0xAAAA], Run(0, 0, 1, 3, 8, 16));
    }

    [Fact]
    public void EqualPointsLeaveTheSentinelAlone()
    {
        var buffer = Run(5, 5, 5, 5, 4, 8);
        Assert.Equal([LinePoints.Sentinel, 0xAAAA, 0xAAAA, 0xAAAA], buffer);
    }

    [Fact]
    public void ABufferTooShortEndsWithTheSentinelOverTheFirstX()
    {
        // 12 bytes hold 3 points; the third reaches the length, so the line stops and the first word is the sentinel again
        var buffer = Run(0, 0, 5, 0, 8, 12);
        Assert.Equal([LinePoints.Sentinel, 0, 2, 0, 3, 0, 0xAAAA, 0xAAAA], buffer);
    }

    [Fact]
    public void WordsWrapLikeTheOriginalsRegisters()
    {
        // from 0xFFFE to 1: the distance is 3 (a difference taken in a word), each step +1
        var buffer = Run(0xFFFE, 7, 1, 7, 8, 16);
        Assert.Equal([0xFFFF, 7, 0, 7, 1, 7, 0xAAAA, 0xAAAA], buffer);
    }

    [Fact]
    public void AGeneratorNeedsItsBuffer()
    {
        Assert.Throws<InvalidOperationException>(() => new LinePoints().Generate(0, 0, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LinePoints().SetBuffer(new ushort[2], 8));
    }
}
