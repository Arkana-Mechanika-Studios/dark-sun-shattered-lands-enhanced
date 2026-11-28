using System.Globalization;
using System.Text;

namespace DarkSun.Host.Sdl;

/// <summary>What one present drew: the instant, how much the loop pass before it ran, and the places it showed (the leader and the scroll origin) next to the places the game was at.</summary>
internal readonly record struct PresentSample(
    double Ms, int Ticks, int Frames, double Alpha, double ViewX, double ViewY, double GameViewX, double GameViewY,
    double LeaderX, double LeaderY, double GameLeaderX, double GameLeaderY, int AnimationChanges, int LeaderFrame);

/// <summary>
/// The faults of a run of presents, counted the same way for the real-window trace and for the headless test of the smoothing. A walk is smooth when what is drawn moves toward the game's
/// place and never away from it, never more than one world step (<see cref="StepPixels"/>) between two presents, never stands still while the game has moved, and advances evenly.
/// </summary>
internal sealed class SmoothnessMetrics
{
    /// <summary>A world step of a walking actor in pixels: the most a drawn place may advance between two presents.</summary>
    public const double StepPixels = 4;

    /// <summary>A stop in the middle of a move longer than this, or than 0.6 frame periods (the time a walk takes for two and a half pixels), is a hold.</summary>
    public const double HoldMs = 30;

    /// <summary>Presents examined (those between the first and the last change of the drawn leader).</summary>
    public int Presents { get; private set; }

    /// <summary>Presents that drew the leader or the scroll origin moving away from the place the game had reached (backwards).</summary>
    public int Backwards { get; private set; }

    /// <summary>Presents that advanced the leader or the scroll by more than one world step.</summary>
    public int Bursts { get; private set; }

    /// <summary>Stops in the middle of a move: runs of presents longer than <see cref="HoldMs"/> in which the leader (during the walk) or the scroll (between its first and last move) stood still.</summary>
    public int Holds { get; private set; }

    /// <summary>Presents in which the leader moved against the background (its place on the screen jumped) by more than the walk covers in a display period and a pixel, during the walk.</summary>
    public int RelativeJumps { get; private set; }

    /// <summary>Loop passes that ran more than one world frame.</summary>
    public int MultiFramePasses { get; private set; }

    /// <summary>Presents in which an actor's animation frame changed more than once for the world frames run since the previous present.</summary>
    public int AnimationAcceleration { get; private set; }

    /// <summary>Mean and standard deviation of the leader's advance per present, in pixels, over the presents that moved.</summary>
    public (double Mean, double Sd) LeaderAdvance { get; private set; }

    /// <summary>Mean and standard deviation of the scroll's advance per present.</summary>
    public (double Mean, double Sd) ScrollAdvance { get; private set; }

    /// <param name="samples">the presents in order</param>
    /// <param name="framePeriodMs">the milliseconds between two world frames: a walk advances <see cref="StepPixels"/> in that time</param>
    public static SmoothnessMetrics Analyse(IReadOnlyList<PresentSample> samples, double framePeriodMs)
    {
        // a present may advance a place by up to twice what the walk covers in the display's usual interval (and a pixel and a half of rounding: the leader's and the scroll's): more is a burst, however long the gap before it was
        var gaps = samples.Zip(samples.Skip(1), (a, b) => b.Ms - a.Ms).Order().ToList();
        var allowed = gaps.Count == 0 ? double.MaxValue : StepPixels * gaps[gaps.Count / 2] / framePeriodMs * 2 + 1.5;
        var m = new SmoothnessMetrics();
        var leader = new List<double>();
        var scroll = new List<double>();
        var first = -1;
        var last = -1;
        for (var i = 0; i < samples.Count; i++)
        {
            if (i > 0 && (samples[i].LeaderX != samples[i - 1].LeaderX || samples[i].LeaderY != samples[i - 1].LeaderY))
            {
                first = first < 0 ? i : first;
                last = i;
            }
        }
        if (first < 0)
        {
            return m;
        }
        // the first move (the walk beginning) and the last (arriving) are not mid-walk: the evenness is judged between them
        for (var i = Math.Max(1, first); i <= last; i++)
        {
            var a = samples[i - 1];
            var b = samples[i];
            m.Presents++;
            var (back, burst) = Judge(a.LeaderX, a.LeaderY, b.LeaderX, b.LeaderY, b.GameLeaderX, b.GameLeaderY, allowed);
            var (sBack, sBurst) = Judge(a.ViewX, a.ViewY, b.ViewX, b.ViewY, b.GameViewX, b.GameViewY, allowed);
            m.Backwards += back || sBack ? 1 : 0;
            m.Bursts += burst || sBurst ? 1 : 0;
            var relativeX = (b.LeaderX - b.ViewX) - (a.LeaderX - a.ViewX);
            var relativeY = (b.LeaderY - b.ViewY) - (a.LeaderY - a.ViewY);
            m.RelativeJumps += Math.Abs(relativeX) > allowed / 2 || Math.Abs(relativeY) > allowed / 2 ? 1 : 0;
            m.MultiFramePasses += b.Frames > 1 ? 1 : 0;
            m.AnimationAcceleration += b.AnimationChanges > Math.Max(1, b.Frames) ? 1 : 0;
            leader.Add(Math.Sqrt((b.LeaderX - a.LeaderX) * (b.LeaderX - a.LeaderX) + (b.LeaderY - a.LeaderY) * (b.LeaderY - a.LeaderY)));
            scroll.Add(Math.Sqrt((b.ViewX - a.ViewX) * (b.ViewX - a.ViewX) + (b.ViewY - a.ViewY) * (b.ViewY - a.ViewY)));
        }
        var holdMs = Math.Max(HoldMs, framePeriodMs * 0.6);
        m.Holds = CountHolds(samples, first, last, holdMs, (a, b) => a.LeaderX != b.LeaderX || a.LeaderY != b.LeaderY) + HoldsOfScroll(samples, first, last, holdMs);
        m.LeaderAdvance = Stats(leader);
        m.ScrollAdvance = Stats(scroll);
        return m;
    }

    // runs of presents between two samples' indexes in which the places did not differ, longer than HoldMs
    private static int CountHolds(IReadOnlyList<PresentSample> samples, int first, int last, double holdMs, Func<PresentSample, PresentSample, bool> differ)
    {
        var holds = 0;
        var stillSince = -1;
        for (var i = Math.Max(1, first); i <= last; i++)
        {
            if (differ(samples[i - 1], samples[i]))
            {
                stillSince = -1;
                continue;
            }
            stillSince = stillSince < 0 ? i - 1 : stillSince;
            // counted once, when the run first passes the limit
            if (samples[i].Ms - samples[stillSince].Ms > holdMs && samples[i - 1].Ms - samples[stillSince].Ms <= holdMs)
            {
                holds++;
            }
        }
        return holds;
    }

    private static int HoldsOfScroll(IReadOnlyList<PresentSample> samples, int first, int last, double holdMs)
    {
        var firstScroll = -1;
        var lastScroll = -1;
        for (var i = Math.Max(1, first); i <= last; i++)
        {
            if (samples[i].ViewX != samples[i - 1].ViewX || samples[i].ViewY != samples[i - 1].ViewY)
            {
                firstScroll = firstScroll < 0 ? i : firstScroll;
                lastScroll = i;
            }
        }
        return firstScroll < 0 ? 0 : CountHolds(samples, firstScroll, lastScroll, holdMs, (a, b) => a.ViewX != b.ViewX || a.ViewY != b.ViewY);
    }

    // a place between two presents: drawn from -> to while the game stands at target
    private static (bool Backwards, bool Burst) Judge(double fromX, double fromY, double toX, double toY, double targetX, double targetY, double allowed)
    {
        var backwards = Away(fromX, toX, targetX) || Away(fromY, toY, targetY);
        var burst = Math.Sqrt((toX - fromX) * (toX - fromX) + (toY - fromY) * (toY - fromY)) > allowed;
        return (backwards, burst);
    }

    private static bool Away(double from, double to, double target) => (to - from) * (target - from) < 0 && Math.Abs(to - from) >= 1;

    private static (double Mean, double Sd) Stats(List<double> values)
    {
        if (values.Count == 0)
        {
            return (0, 0);
        }
        var mean = values.Average();
        return (mean, Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / values.Count));
    }

    /// <summary>One line per counter, for the trace file and the test output.</summary>
    public string Describe()
    {
        var text = new StringBuilder();
        text.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"# presents={Presents} backwards={Backwards} bursts={Bursts} holds={Holds} relative jumps={RelativeJumps} multi-frame passes={MultiFramePasses} animation acceleration={AnimationAcceleration}"));
        text.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"# leader advance per present: mean={LeaderAdvance.Mean:F2} sd={LeaderAdvance.Sd:F2} px; scroll advance: mean={ScrollAdvance.Mean:F2} sd={ScrollAdvance.Sd:F2} px"));
        return text.ToString();
    }
}
