using System.Buffers.Binary;
using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>
/// The highlight's blink (sub_3D6AB), the idle tick (sub_3BF5E) and the timed idle (sub_2D35F), all matched C. No original case captured them; the expectations are
/// worked out from the code.
/// </summary>
public sealed class HighlightBlinkTests
{
    private sealed class NoSurfaces : IGuiSurfaceOps
    {
        public short CreateSubSurface(int parent, int left, int top, int right, int bottom) => -1;

        public short CreateSurface(int left, int top, int right, int bottom) => -1;

        public void DeleteSurface(int handle)
        {
        }

        public void CopyPixels(int source, int destination)
        {
        }
    }

    private sealed class NoCursor : IGuiCursor
    {
        public void Draw()
        {
        }

        public void Erase()
        {
        }

        public void DrawIfPagesAgree()
        {
        }

        public void EraseIfPagesAgree()
        {
        }
    }

    private static (HighlightBlink Blink, GuiEboxHighlight Highlight, InputQueue Queue) Create(short on = 3, short off = 2)
    {
        var highlight = new GuiEboxHighlight(new NoSurfaces(), new NoCursor());
        var queue = new InputQueue(500);
        return (new HighlightBlink(highlight, queue) { OnDuration = on, OffDuration = off }, highlight, queue);
    }

    private static short[] Words(InputQueue queue)
    {
        var buffer = new byte[64];
        queue.Dequeue(buffer);
        return Enumerable.Range(0, 7).Select(k => BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(2 * k))).ToArray();
    }

    [Fact]
    public void NothingHappensWhileTheHighlightIsOffOrThePauseIsSet()
    {
        var (blink, highlight, queue) = Create();

        blink.Tick();
        highlight.Mode = 1;
        blink.Paused = 1;
        blink.Tick();

        Assert.Equal(0, blink.Counter);
        Assert.True(queue.IsEmpty);
    }

    [Fact]
    public void ThePhaseOneLastsItsDurationThenSwitchesToPhaseTwoAndPostsTheMessageWithZero()
    {
        var (blink, highlight, queue) = Create(on: 3);
        highlight.Mode = 1;

        blink.Tick();
        blink.Tick();
        Assert.Equal(1, highlight.Mode);
        Assert.Equal(2, blink.Counter);
        Assert.True(queue.IsEmpty);

        blink.Tick();

        Assert.Equal(2, highlight.Mode);
        Assert.Equal(0, blink.Counter);
        Assert.Equal([4, 14, 0xCC, 0, 0, 0, 0], Words(queue));
    }

    [Fact]
    public void ThePhaseTwoSwitchesBackToPhaseOneAndPostsTheMessageWithOne()
    {
        var (blink, highlight, queue) = Create(off: 2);
        highlight.Mode = 2;

        blink.Tick();
        blink.Tick();

        Assert.Equal(1, highlight.Mode);
        Assert.Equal([4, 14, 0xCC, 1, 0, 0, 0], Words(queue));
    }

    [Fact]
    public void ADurationOfZeroSwitchesOnTheFirstTick()
    {
        var (blink, highlight, queue) = Create(on: 0);
        highlight.Mode = 1;

        blink.Tick();

        Assert.Equal(2, highlight.Mode);
        Assert.False(queue.IsEmpty);
    }

    [Fact]
    public void ANegativeDurationIsAHugeUnsignedNumberTheCounterDoesNotReach()
    {
        var (blink, highlight, queue) = Create(on: -1);
        highlight.Mode = 1;

        for (var k = 0; k < 1000; k++)
        {
            blink.Tick();
        }

        Assert.Equal(1, highlight.Mode);
        Assert.Equal(1000, blink.Counter);
        Assert.True(queue.IsEmpty);
    }

    [Fact]
    public void AModeOtherThanOneAndTwoCountsAndPostsAtEveryTickWithoutChangingTheMode()
    {
        var (blink, highlight, queue) = Create();
        highlight.Mode = 3;

        blink.Tick();

        Assert.Equal(3, highlight.Mode);
        Assert.Equal(1, blink.Counter);
        Assert.Equal([4, 14, 0xCC, 0, 0, 0, 0], Words(queue));
    }

    [Fact]
    public void AFullQueueDropsTheMessageButTheModeStillSwitches()
    {
        var (blink, highlight, queue) = Create(on: 1);
        highlight.Mode = 1;
        var filler = new byte[500];
        BinaryPrimitives.WriteInt16LittleEndian(filler.AsSpan(2), 500);
        queue.Append(filler);

        blink.Tick();

        Assert.Equal(2, highlight.Mode);
        Assert.Equal(InputQueue.FullError, queue.Error);
    }

    [Fact]
    public void TheIdleTickCountsAndStepsTheBlinkOnlyWithABoxAndAZeroMaskedCounter()
    {
        var (blink, highlight, queue) = Create(on: 1);
        highlight.Mode = 1;
        var idle = new GuiIdle(highlight, blink, () => 0) { Mask = 3 };

        idle.Tick();                                  // no box: the counter goes up and nothing else
        Assert.Equal(1u, idle.TickCounter);
        Assert.True(queue.IsEmpty);

        highlight.Box = new GuiEbox();
        idle.Tick();                                  // 2 & 3 != 0
        idle.Tick();                                  // 3 & 3 != 0
        Assert.True(queue.IsEmpty);
        idle.Tick();                                  // 4 & 3 == 0
        Assert.False(queue.IsEmpty);
        Assert.Equal(2, highlight.Mode);
    }

    [Fact]
    public void TheIdleTickWithAZeroMaskStepsTheBlinkEveryTime()
    {
        var (blink, highlight, _) = Create(on: 100);
        highlight.Mode = 1;
        highlight.Box = new GuiEbox();
        var idle = new GuiIdle(highlight, blink, () => 0);

        idle.Tick();
        idle.Tick();

        Assert.Equal(2, blink.Counter);
    }

    [Fact]
    public void TheCounterWrapsAtThirtyTwoBits()
    {
        var (blink, highlight, _) = Create();
        var idle = new GuiIdle(highlight, blink, () => 0) { TickCounter = uint.MaxValue };

        idle.Tick();

        Assert.Equal(0u, idle.TickCounter);
    }

    [Fact]
    public void TheTimedIdleRunsTheTickOnceTheClockHasAdvancedBy24AndKeepsTheReading()
    {
        var (blink, highlight, _) = Create();
        uint clock = 100;
        var idle = new GuiIdle(highlight, blink, () => clock) { LastClock = 100 };

        clock = 123;
        idle.Idle();
        Assert.Equal(0u, idle.TickCounter);
        Assert.Equal(100u, idle.LastClock);

        clock = 124;
        idle.Idle();
        Assert.Equal(1u, idle.TickCounter);
        Assert.Equal(124u, idle.LastClock);

        idle.Idle();
        Assert.Equal(1u, idle.TickCounter);
    }

    [Fact]
    public void TheTimedIdleTreatsAWrappedClockAsAdvanced()
    {
        var (blink, highlight, _) = Create();
        uint clock = 10;
        var idle = new GuiIdle(highlight, blink, () => clock) { LastClock = uint.MaxValue - 20 };

        idle.Idle();

        Assert.Equal(1u, idle.TickCounter);
        Assert.Equal(10u, idle.LastClock);
    }
}
