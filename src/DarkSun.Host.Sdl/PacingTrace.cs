using System.Diagnostics;
using System.Globalization;
using System.Text;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>
/// An opt-in trace of what the world window presents (environment variable DSUN_SMOOTH_TRACE = the file to write, under build/runtime/): one CSV row per present with the wall time, how many
/// ticks and world frames the loop pass before it ran, the interpolation fraction, the scroll origin and the leader's place as drawn and as the game has them, and the animation frame indexes,
/// and at the end the counts of <see cref="SmoothnessMetrics"/>. DSUN_SMOOTH_WALK = "SECONDS" additionally walks the party east by synthetic clicks for that long (a click toward the right
/// edge of the screen every 700 ms, after a second), so a real window can be traced hands-free. At most <see cref="Capacity"/> presents are kept.
/// </summary>
internal sealed class PacingTrace : IDisposable
{
    /// <summary>The environment variable naming the trace file.</summary>
    public const string Variable = "DSUN_SMOOTH_TRACE";

    /// <summary>The environment variable giving the seconds of synthetic walking.</summary>
    public const string WalkVariable = "DSUN_SMOOTH_WALK";

    private const int Capacity = 20000;
    private readonly string _path;
    private readonly List<PresentSample> _samples = [];
    private readonly List<string> _rows = [];
    private readonly long _origin = Stopwatch.GetTimestamp();
    private readonly double _walkSeconds;
    private long _nextClick;
    private string _header = "";
    private double _framePeriodMs = 41.67;
    private int _framesBefore;
    private readonly int[] _lastFrames = new int[64];
    private bool _framesSeen;
    private double _presentMs;

    private readonly bool _mouseReports;

    private PacingTrace(string path, double walkSeconds, bool mouseReports)
    {
        _path = path;
        _walkSeconds = walkSeconds;
        _mouseReports = mouseReports;
        _nextClick = _origin + Stopwatch.Frequency;
    }

    /// <summary>The trace the environment asks for, or none.</summary>
    public static PacingTrace? FromEnvironment()
    {
        if (Environment.GetEnvironmentVariable(Variable) is not { Length: > 0 } path)
        {
            return null;
        }
        var walk = double.TryParse(Environment.GetEnvironmentVariable(WalkVariable), CultureInfo.InvariantCulture, out var seconds) ? seconds : 0;
        return new PacingTrace(path, walk, Environment.GetEnvironmentVariable(MouseVariable) == "1");
    }

    /// <summary>The display the window is on and the renderer's vsync: noted in the file's header.</summary>
    public void Describe(IntPtr window, IntPtr renderer, int frameTicks, bool smooth)
    {
        var refresh = RefreshRateOf(window) ?? -1;
        var vsync = VsyncOf(renderer);
        _framePeriodMs = frameTicks * 1000.0 / GameSession.TicksPerSecond;
        _header = string.Create(CultureInfo.InvariantCulture, $"# display refresh {refresh} Hz (SDL), vsync {(vsync ? "on" : "off")}, frame-ticks {frameTicks}, smoothing {(smooth ? "on" : "off")}");
    }

    /// <summary>Whether a synthetic walk click is due now (and when it is, the next is scheduled); false once the walk's seconds are over.</summary>
    public bool ClickDue()
    {
        var now = Stopwatch.GetTimestamp();
        if (_walkSeconds <= 0 || now < _nextClick || now > _origin + (long)((1 + _walkSeconds) * Stopwatch.Frequency))
        {
            return false;
        }
        _nextClick = now + Stopwatch.Frequency * 7 / 10;
        return true;
    }

    /// <summary>The environment variable that makes the synthetic walk also move the mouse every 8 ms (DSUN_SMOOTH_MOUSE=1).</summary>
    public const string MouseVariable = "DSUN_SMOOTH_MOUSE";

    private long _nextMouse;

    /// <summary>Whether a synthetic mouse report is due (only with <see cref="MouseVariable"/>, while the walk runs).</summary>
    public bool MouseDue()
    {
        var now = Stopwatch.GetTimestamp();
        if (_walkSeconds <= 0 || !_mouseReports || now < _nextMouse || now < _origin + Stopwatch.Frequency)
        {
            return false;
        }
        _nextMouse = now + Stopwatch.Frequency / 125;
        return true;
    }

    /// <summary>Whether the walk's time is over (the window may close itself).</summary>
    public bool Finished => _walkSeconds > 0 && Stopwatch.GetTimestamp() > _origin + (long)((2 + _walkSeconds) * Stopwatch.Frequency);

    /// <summary>The world frames run before this pass's present began counting.</summary>
    public void BeginPass(long frames) => _framesBefore = (int)frames;

    /// <summary>How long the last <c>Show</c> (the present, blocking on vsync) took.</summary>
    public void PresentTook(double ms) => _presentMs = ms;

    /// <summary>One present's record.</summary>
    public void Present(int ticks, long frames, long clock, double alpha, (double X, double Y) view, (double X, double Y) gameView, (double X, double Y) leader, (double X, double Y) gameLeader, ReadOnlySpan<int> animation)
    {
        var changes = 0;
        for (var i = 0; i < animation.Length && i < _lastFrames.Length; i++)
        {
            changes += _framesSeen && _lastFrames[i] != animation[i] ? 1 : 0;
            _lastFrames[i] = animation[i];
        }
        _framesSeen = true;
        var ms = (Stopwatch.GetTimestamp() - _origin) * 1000.0 / Stopwatch.Frequency;
        var sample = new PresentSample(ms, ticks, (int)(frames - _framesBefore), alpha, view.X, view.Y, gameView.X, gameView.Y, leader.X, leader.Y, gameLeader.X, gameLeader.Y, changes, animation.Length > 0 ? animation[0] : -1);
        if (_samples.Count < Capacity)
        {
            _samples.Add(sample);
            _rows.Add(string.Create(CultureInfo.InvariantCulture,
                $"{ms:F2},{_presentMs:F2},{clock},{sample.Ticks},{sample.Frames},{alpha:F3},{view.X:F2},{view.Y:F2},{gameView.X},{gameView.Y},{leader.X:F2},{leader.Y:F2},{gameLeader.X},{gameLeader.Y},{changes},{string.Join(' ', animation.ToArray())}"));
        }
    }

    public void Dispose()
    {
        if (_samples.Count == 0)
        {
            return;
        }
        var text = new StringBuilder();
        text.AppendLine(_header);
        text.Append(SmoothnessMetrics.Analyse(_samples, _framePeriodMs).Describe());
        var gaps = _samples.Zip(_samples.Skip(1), (a, b) => b.Ms - a.Ms).Order().ToList();
        text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"# present interval ms: p50={gaps[gaps.Count / 2]:F1} p95={gaps[(int)(gaps.Count * 0.95)]:F1} max={gaps[^1]:F1}"));
        text.AppendLine("ms,present_ms,clock,ticks,frames,alpha,view_x,view_y,game_view_x,game_view_y,leader_x,leader_y,game_leader_x,game_leader_y,anim_changes,anim_frames");
        foreach (var row in _rows)
        {
            text.AppendLine(row);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        File.WriteAllText(_path, text.ToString());
    }
}
