using System.Diagnostics;
using DarkSun.Core.World;
using DarkSun.Host.Sdl;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The display's smoothing and the tick schedule on synthetic present schedules (virtual time, no window): a party walking at 4 pixels a world frame with the scroll following in steps of
/// 16 pixels every fourth frame, shown by a display of 60 Hz, 144 Hz, 144 Hz with jitter, and with one stall of 100 ms. Whatever the schedule, the drawn places advance toward where the
/// game is and never away, never more than the walk covers in about two display periods (no bursts), without stopping in mid-walk (no holds longer than 30 ms except across the stall), and the
/// world frames come on the clock's schedule, one per FrameTicks ticks.
/// </summary>
public sealed class WorldSmoothScheduleTests(ITestOutputHelper output)
{
    private sealed record Run(List<PresentSample> Samples, int Frames, int Ticks, int MaxFramesInPass, double FramePeriodMs);

    // the walk: from one second in, frame f (every frameTicks ticks) moves the leader 4 pixels; the view moves 16 when the leader is 16 pixels past the margin, once in four frames
    private static Run Simulate(int frameTicks, IReadOnlyList<double> presents, double displayMs)
    {
        long Ticks(double ms) => (long)(ms * Stopwatch.Frequency / 1000.0);
        var now = 0L;
        var pacer = new TickPacer(() => now);
        var smoothing = new WorldSmoothing(Stopwatch.Frequency * frameTicks / GameSession.TicksPerSecond, Ticks(displayMs));
        var positions = new (ushort X, ushort Y)[ActorTable.Capacity];
        positions[0] = (1000, 800);
        var view = (X: 880, Y: 700);
        uint clock = 0;
        pacer.Reset(clock);
        var since = 0;
        var frames = 0;
        var walked = 0;
        var ticks = 0;
        var maxFrames = 0;
        var samples = new List<PresentSample>();
        foreach (var at in presents)
        {
            now = Ticks(at);
            var framesBefore = frames;
            var ran = 0;
            while (ran < 4 && pacer.Due(clock))
            {
                var stamp = pacer.NextDeadline(clock);
                clock++;
                ran++;
                ticks++;
                if (++since >= frameTicks)
                {
                    since = 0;
                    frames++;
                    if (at >= 1000)
                    {
                        walked++;
                        positions[0] = ((ushort)(positions[0].X + 4), positions[0].Y);
                        if (walked % 4 == 0 && positions[0].X - view.X >= 160 + 16)
                        {
                            view.X += 16;
                        }
                    }
                    smoothing.Frame(a => positions[a], view.X, view.Y, stamp);
                }
            }
            maxFrames = Math.Max(maxFrames, frames - framesBefore);
            smoothing.Sync(a => positions[a], view.X, view.Y, now);
            smoothing.Present(now);
            var origin = smoothing.ViewOrigin;
            var offset = smoothing.ActorOffset(0, positions[0].X, positions[0].Y);
            samples.Add(new PresentSample(at, ran, frames - framesBefore, smoothing.Alpha, origin.X, origin.Y, view.X, view.Y,
                positions[0].X + offset.X, positions[0].Y + offset.Y, positions[0].X, positions[0].Y, 0, 0));
        }
        return new Run(samples, frames, ticks, maxFrames, frameTicks * 1000.0 / GameSession.TicksPerSecond);
    }

    // the instants a display of that rate shows a present; with a stall, the 100 ms in which the loop made none, the display's grid going on after it
    private static List<double> Schedule(double hertz, double seconds, double jitterMs, bool stall)
    {
        var list = new List<double>();
        var random = new Random(7);
        var period = 1000.0 / hertz;
        var shift = 0.0;
        for (var t = 0.0; t < seconds * 1000; t += period)
        {
            if (stall && t >= 4000 && shift == 0)
            {
                shift = 100;
            }
            list.Add(t + shift + (jitterMs > 0 ? (random.NextDouble() - 0.5) * jitterMs : 0));
        }
        return list;
    }

    [Theory]
    [InlineData(4, 60, 0, false)]
    [InlineData(4, 144, 0, false)]
    [InlineData(4, 144, 3, false)]
    [InlineData(8, 60, 0, false)]
    [InlineData(1, 60, 0, false)]
    [InlineData(1, 144, 0, false)]
    [InlineData(4, 60, 0, true)]
    [InlineData(4, 144, 0, true)]
    [InlineData(8, 144, 0, true)]
    [InlineData(1, 60, 0, true)]
    public void TheWalkIsDrawnMonotonicAndEvenAtAnyRefreshRateAndSurvivesAStall(int frameTicks, double hertz, double jitterMs, bool stall)
    {
        var run = Simulate(frameTicks, Schedule(hertz, 8, jitterMs, stall), 1000 / hertz);
        var metrics = SmoothnessMetrics.Analyse(run.Samples, run.FramePeriodMs);
        output.WriteLine($"frame-ticks {frameTicks}, {hertz} Hz, jitter {jitterMs} ms, stall {stall}: {run.Frames} frames, at most {run.MaxFramesInPass} in a pass");
        output.WriteLine(metrics.Describe());
        if (metrics.Bursts > 0)
        {
            for (var i = 1; i < run.Samples.Count; i++)
            {
                var (a, s) = (run.Samples[i - 1], run.Samples[i]);
                if (Math.Abs(s.LeaderX - a.LeaderX) + Math.Abs(s.ViewX - a.ViewX) > 2.5 + (frameTicks == 1 ? 100 : 0))
                {
                    for (var j = Math.Max(0, i - 3); j <= Math.Min(run.Samples.Count - 1, i + 2); j++) { var q = run.Samples[j]; output.WriteLine($"   {q.Ms:F1} leader {q.LeaderX} game {q.GameLeaderX} view {q.ViewX} alpha {q.Alpha:F2} frames {q.Frames} ticks {q.Ticks}"); }
                    output.WriteLine($"{s.Ms:F1} ms: leader {a.LeaderX}->{s.LeaderX} view {a.ViewX}->{s.ViewX} alpha {s.Alpha:F2} frames {s.Frames}");
                }
            }
        }
        Assert.Equal(0, metrics.Backwards);
        Assert.Equal(0, metrics.Bursts);
        // no stop in the middle of the walk longer than 30 ms; the stall itself is a gap with no present at all
        Assert.True(metrics.Holds <= (stall ? 3 : 0), $"holds {metrics.Holds}");
        // even: the advance per present varies by about the pixel's rounding, relative to its size
        Assert.True(metrics.LeaderAdvance.Sd <= 0.55 * Math.Max(1, metrics.LeaderAdvance.Mean) + 0.1, $"leader sd {metrics.LeaderAdvance.Sd:F2} mean {metrics.LeaderAdvance.Mean:F2}");
        Assert.True(metrics.ScrollAdvance.Sd <= 0.55 * Math.Max(1, metrics.ScrollAdvance.Mean) + 0.1, $"scroll sd {metrics.ScrollAdvance.Sd:F2} mean {metrics.ScrollAdvance.Mean:F2}");
        // the game's frames keep the clock's schedule: one per frameTicks ticks
        Assert.InRange(run.Frames * frameTicks, run.Ticks - frameTicks, run.Ticks);
    }

    [Theory]
    [InlineData(4, 60)]
    [InlineData(4, 144)]
    [InlineData(1, 60)]
    public void AnActorThatStandsStaysOnItsTileThroughAScroll(int frameTicks, double hertz)
    {
        long Ticks(double ms) => (long)(ms * Stopwatch.Frequency / 1000.0);
        var now = 0L;
        var pacer = new TickPacer(() => now);
        var smoothing = new WorldSmoothing(Stopwatch.Frequency * frameTicks / GameSession.TicksPerSecond, Ticks(1000 / hertz));
        var positions = new (ushort X, ushort Y)[ActorTable.Capacity];
        positions[0] = (1000, 800);
        positions[1] = (1100, 780);
        var view = (X: 880, Y: 700);
        uint clock = 0;
        pacer.Reset(clock);
        var since = 0;
        var walked = 0;
        var worst = 0;
        var scrolled = false;
        for (var at = 0.0; at < 6000; at += 1000 / hertz)
        {
            now = Ticks(at);
            while (pacer.Due(clock))
            {
                var stamp = pacer.NextDeadline(clock);
                clock++;
                if (++since >= frameTicks)
                {
                    since = 0;
                    if (at >= 500)
                    {
                        walked++;
                        positions[0] = ((ushort)(positions[0].X + 4), positions[0].Y);
                        if (walked % 4 == 0 && positions[0].X - view.X >= 160 + 16)
                        {
                            view.X += 16;
                            scrolled = true;
                        }
                    }
                    smoothing.Frame(a => positions[a], view.X, view.Y, stamp);
                }
            }
            smoothing.Sync(a => positions[a], view.X, view.Y, now);
            smoothing.Present(now);
            // actor 1 stands: its screen place (its place plus the offset, less the drawn origin) minus its tile's screen place on the map (its place less the drawn origin) must not move
            var offset = smoothing.ActorOffset(1, positions[1].X, positions[1].Y);
            worst = Math.Max(worst, Math.Max(Math.Abs(offset.X), Math.Abs(offset.Y)));
        }
        output.WriteLine($"frame-ticks {frameTicks}, {hertz} Hz: the standing actor's largest displacement from its tile {worst} px, the view ended at {view.X}");
        Assert.True(scrolled);
        Assert.Equal(0, worst);
    }

    [Fact]
    public void TheMetricsCatchADrawingThatJumpsAndStandsStill()
    {
        // 16 pixels in one present, then still for seven: what the display showed before the smoothing
        var samples = new List<PresentSample>();
        for (var i = 0; i < 40; i++)
        {
            var step = i / 8;
            samples.Add(new PresentSample(i * 7, 1, 0, 0, 100 + 16 * step, 0, 100 + 16 * (step + 1), 0, 200 + i, 0, 240, 0, 0, 0));
        }
        var metrics = SmoothnessMetrics.Analyse(samples, 41.67);
        Assert.True(metrics.Bursts > 0);
        Assert.True(metrics.Holds > 0);
    }
}
