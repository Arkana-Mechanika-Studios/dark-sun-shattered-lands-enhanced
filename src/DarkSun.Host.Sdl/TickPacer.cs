using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The real-time schedule of the game's clock: tick n is due at a fixed instant (the origin plus n periods of 1/96 s, computed from the origin so rounding never accumulates), and
/// waits for an instant are precise to about a tenth of a millisecond (a high-resolution waitable timer, or the 1 ms timer period, then a short spin) instead of the operating
/// system's 15.6 ms sleep granularity. A host that falls more than <see cref="MaxLagTicks"/> behind drops the backlog instead of ticking through it in a burst.
/// </summary>
// the original's timer callback (WorldUpdate.Tick) runs at the AIL timer's 0x60 Hz, so the clock DS:11D6 advances once per 1/96 s however slowly the main loop runs
internal sealed class TickPacer
{
    /// <summary>How many ticks the schedule may lag before the backlog is dropped (about 83 ms).</summary>
    public const int MaxLagTicks = 8;

    private readonly long _period = Stopwatch.Frequency / GameSession.TicksPerSecond;
    private readonly Func<long> _now;
    private long _originStamp;
    private uint _originClock;
    private bool _started;

    /// <summary>How many ticks the schedule has dropped since it was created (stalls longer than <see cref="MaxLagTicks"/>).</summary>
    public long DroppedTicks { get; private set; }

    /// <param name="now">the stopwatch instant (a test's virtual time); none reads the stopwatch</param>
    public TickPacer(Func<long>? now = null) => _now = now ?? Stopwatch.GetTimestamp;

    /// <summary>Starts the schedule: the tick after this clock value is due one period from now.</summary>
    public void Reset(uint clock)
    {
        _originStamp = _now();
        _originClock = clock;
        _started = true;
    }

    /// <summary>The stopwatch instant at which the tick that follows this clock value is due; a schedule that lags too far is rebased first so that tick is due now.</summary>
    public long NextDeadline(uint clock)
    {
        if (!_started)
        {
            Reset(clock);
        }
        var deadline = DeadlineOf(clock + 1);
        var now = _now();
        if (now - deadline > MaxLagTicks * _period)
        {
            DroppedTicks += (now - deadline) / _period;
            (_originClock, _originStamp) = (clock, now - _period);
            deadline = now;
        }
        else if (deadline - now > MaxLagTicks * _period)
        {
            // the clock was advanced by something else, far ahead of the wall time: start over from here
            (_originClock, _originStamp) = (clock, now);
            deadline = now + _period;
        }
        return deadline;
    }

    /// <summary>Whether the tick that follows this clock value is due.</summary>
    public bool Due(uint clock)
    {
        var deadline = NextDeadline(clock);
        return _now() >= deadline;
    }

    /// <summary>Waits until the tick that follows this clock value is due (at once when it already is).</summary>
    public void Await(uint clock) => WaitUntil(NextDeadline(clock));

    private long DeadlineOf(uint clock) => _originStamp + (long)(clock - _originClock) * Stopwatch.Frequency / GameSession.TicksPerSecond;

    /// <summary>Sleeps until a stopwatch instant: the bulk on a timer, the last stretch spinning.</summary>
    public static void WaitUntil(long stamp)
    {
        var spin = Stopwatch.Frequency / 5000;
        var remaining = stamp - Stopwatch.GetTimestamp();
        if (remaining > spin)
        {
            var milliseconds = (remaining - spin) * 1000.0 / Stopwatch.Frequency;
            if (!HighResolutionTimer.Sleep(milliseconds))
            {
                Thread.Sleep((int)milliseconds);
            }
        }
        while (Stopwatch.GetTimestamp() < stamp)
        {
            Thread.SpinWait(20);
        }
    }
}

/// <summary>The Windows timer resolution of the process and a waitable timer of a tenth-of-a-millisecond precision; other systems keep their own sleeps.</summary>
internal static class HighResolutionTimer
{
    private const uint CreateHighResolution = 0x2;
    private const uint TimerAllAccess = 0x1F0003;
    private static int _users;
    private static IntPtr _timer;
    private static bool _timerTried;

    /// <summary>Asks for a 1 ms timer period until the scope is disposed (<c>timeBeginPeriod</c> / <c>timeEndPeriod</c>, paired).</summary>
    public static IDisposable Begin()
    {
        if (OperatingSystem.IsWindows() && Interlocked.Increment(ref _users) == 1)
        {
            timeBeginPeriod(1);
        }
        return new Scope();
    }

    /// <summary>Sleeps that long (down to about a tenth of a millisecond) on the high-resolution timer; false when the system has none.</summary>
    public static bool Sleep(double milliseconds)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }
        if (!_timerTried)
        {
            _timerTried = true;
            try
            {
                _timer = CreateWaitableTimerExW(IntPtr.Zero, null, CreateHighResolution, TimerAllAccess);
            }
            catch (Exception x) when (x is DllNotFoundException or EntryPointNotFoundException)
            {
                _timer = IntPtr.Zero;
            }
        }
        if (_timer == IntPtr.Zero)
        {
            return false;
        }
        var due = -(long)(milliseconds * 10_000);
        return SetWaitableTimer(_timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false) && WaitForSingleObject(_timer, 1000) == 0;
    }

    private sealed class Scope : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (!_done)
            {
                _done = true;
                if (OperatingSystem.IsWindows() && Interlocked.Decrement(ref _users) == 0)
                {
                    timeEndPeriod(1);
                }
            }
        }
    }

    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint period);

    [DllImport("winmm.dll")]
    private static extern uint timeEndPeriod(uint period);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWaitableTimerExW(IntPtr attributes, string? name, uint flags, uint access);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimer(IntPtr timer, ref long dueTime, int period, IntPtr routine, IntPtr argument, [MarshalAs(UnmanagedType.Bool)] bool resume);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
}
