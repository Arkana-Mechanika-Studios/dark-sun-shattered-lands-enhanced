using System.Diagnostics;
using DarkSun.Core.World;

namespace DarkSun.Host.Sdl;

/// <summary>
/// Presentation-only motion for the display: every actor's cached position and the view's origin are recorded at each world frame (at the instant the frame was due on the clock's schedule,
/// not the instant the loop got round to it), and each present draws the timeline at a render time one frame period behind the present. Between two frames an actor is shown that fraction of the
/// way from one place to the next, so its drawn advance per present is the same at any refresh rate. The scroll, which the game moves in steps of 16 pixels once in four frames, is the average of
/// that timeline over the four frames a step is for (<see cref="ScrollWindowFrames"/>), so it advances at the walk's own speed instead of lurching 16 pixels in one frame and then standing still.
/// The render time never advances faster than the display's rhythm (a stall is dropped, not made up in one present), and a frame the clock was late for leaves the place it left held until the
/// last period before it. The game's state is never touched: only the picture is displaced, and a jump bigger than <see cref="SnapPixels"/> (a region change, a recentred view) is drawn at once.
/// </summary>
// DIVERGENCE: the original draws the new place the moment a frame makes it (its frames come as fast as the machine allowed); nothing is interpolated there
internal sealed class WorldSmoothing
{
    /// <summary>A change bigger than this on either axis between two frames is a jump (a region change, a placement, a recentred view) and is drawn at once.</summary>
    public const int SnapPixels = 24;

    /// <summary>The frames the scroll's averaging spans: the window moves 16 pixels (the follow step) when a walk of 4 pixels a frame has gone that far, so one step every 4 frames.</summary>
    // orig: CameraScroll.FollowStep (0x10, DS:9B5C) against the walk's 4 pixels per world frame (the draw step DS:9B58 and the actor's step)
    public const int ScrollWindowFrames = 4;

    private const int Keys = 32;
    private const int LagFrames = 4;
    private readonly int[][] _x = new int[Keys][];
    private readonly int[][] _y = new int[Keys][];
    private readonly int[] _viewX = new int[Keys];
    private readonly int[] _viewY = new int[Keys];
    private readonly long[] _time = new long[Keys];
    private int _count;
    private bool _tentative;
    private readonly long _period;
    private long _settle = long.MinValue;
    private long _render;
    private long _lastNow;
    private double _display;
    private bool _presented;
    private bool _settled = true;
    private double _viewDrawnX, _viewDrawnY;
    private int _viewIntX, _viewIntY;

    /// <param name="period">the stopwatch ticks between two world frames</param>
    /// <param name="displayPeriod">the stopwatch ticks between two presents the display makes (0: 60 Hz); the smoothing learns the real rhythm from the presents</param>
    public WorldSmoothing(long period, long displayPeriod = 0)
    {
        _period = Math.Max(1, period);
        _display = displayPeriod > 0 ? displayPeriod : Stopwatch.Frequency / 60.0;
        for (var i = 0; i < Keys; i++)
        {
            _x[i] = new int[ActorTable.Capacity];
            _y[i] = new int[ActorTable.Capacity];
        }
    }

    /// <summary>The render time's distance behind the present: one frame period, so that the frame being waited for is the end of the segment drawn.</summary>
    private long Latency => _period;

    private int Newest => (_count - 1) % Keys;

    private int Index(int back) => (_count - 1 - back) % Keys;

    /// <summary>A world frame has just run, due on the schedule at this instant (<paramref name="stamp"/>): what it left is the newest place, and the frame before it is the start of the segment.</summary>
    public void Frame(Func<int, (ushort X, ushort Y)> cachedPosition, int viewX, int viewY, long stamp) => Record(cachedPosition, viewX, viewY, stamp, false);

    /// <summary>
    /// Takes in what the game shows now when it differs from the newest key (something moved outside a world frame: the step an input pass began, the scroll it made, the combat's own
    /// animation): as a tentative key one frame period after the newest, where the next frame would be due, which that frame then confirms (or replaces). The motion therefore shows on the
    /// timeline where the frame's own would, not where the input happened to come.
    /// </summary>
    public void Sync(Func<int, (ushort X, ushort Y)> cachedPosition, int viewX, int viewY, long now)
    {
        if (_count == 0)
        {
            Record(cachedPosition, viewX, viewY, now, false);
            return;
        }
        var newest = Newest;
        var same = _viewX[newest] == viewX && _viewY[newest] == viewY;
        for (var actor = 0; same && actor < ActorTable.Capacity; actor++)
        {
            var (x, y) = cachedPosition(actor);
            same = _x[newest][actor] == x && _y[newest][actor] == y;
        }
        if (same)
        {
            return;
        }
        // a tentative key whose time has come is final; the next difference starts another
        var due = _tentative ? _time[newest] : _time[newest] + _period;
        Record(cachedPosition, viewX, viewY, due, now < due);
    }

    private void Record(Func<int, (ushort X, ushort Y)> cachedPosition, int viewX, int viewY, long stamp, bool tentative)
    {
        if (_count > 0 && _tentative)
        {
            // the key that was waiting for this frame is replaced by it
            _count--;
        }
        _tentative = tentative;
        if (_count == 0)
        {
            Push(stamp, cachedPosition, viewX, viewY);
            return;
        }
        var last = Newest;
        stamp = Math.Max(stamp, _time[last] + 1);
        // the frame came much later than its period (a stall): the old place is held until the last period before it, then the move is made; the time of the stall is dropped
        if (stamp - _time[last] > _period * 3 / 2)
        {
            CopyKey(last, stamp - _period);
            last = Newest;
        }
        var key = Push(stamp, cachedPosition, viewX, viewY);
        var changed = false;
        for (var actor = 0; actor < ActorTable.Capacity; actor++)
        {
            var dx = _x[key][actor] - _x[last][actor];
            var dy = _y[key][actor] - _y[last][actor];
            if (Math.Abs(dx) > SnapPixels || Math.Abs(dy) > SnapPixels)
            {
                // drawn at once: the new place replaces the old in the whole history
                for (var i = 0; i < Keys; i++)
                {
                    (_x[i][actor], _y[i][actor]) = (_x[key][actor], _y[key][actor]);
                }
            }
            else
            {
                changed |= dx != 0 || dy != 0;
            }
        }
        var vx = _viewX[key] - _viewX[last];
        var vy = _viewY[key] - _viewY[last];
        var viewChanged = false;
        if (Math.Abs(vx) > SnapPixels || Math.Abs(vy) > SnapPixels)
        {
            Array.Fill(_viewX, _viewX[key]);
            Array.Fill(_viewY, _viewY[key]);
        }
        else
        {
            viewChanged = vx != 0 || vy != 0;
        }
        if (changed)
        {
            _settle = Math.Max(_settle, stamp);
        }
        if (viewChanged)
        {
            _settle = Math.Max(_settle, stamp + _period * ScrollWindowFrames);
        }
    }

    private int Push(long stamp, Func<int, (ushort X, ushort Y)> cachedPosition, int viewX, int viewY)
    {
        var key = _count % Keys;
        _count++;
        _time[key] = stamp;
        for (var actor = 0; actor < ActorTable.Capacity; actor++)
        {
            var (x, y) = cachedPosition(actor);
            _x[key][actor] = x;
            _y[key][actor] = y;
        }
        _viewX[key] = viewX;
        _viewY[key] = viewY;
        if (_count == 1)
        {
            (_viewIntX, _viewIntY, _viewDrawnX, _viewDrawnY) = (viewX, viewY, viewX, viewY);
        }
        return key;
    }

    private void CopyKey(int from, long stamp)
    {
        var key = _count % Keys;
        _count++;
        Array.Copy(_x[from], _x[key], ActorTable.Capacity);
        Array.Copy(_y[from], _y[key], ActorTable.Capacity);
        (_viewX[key], _viewY[key], _time[key]) = (_viewX[from], _viewY[from], stamp);
    }

    /// <summary>Whether the drawing at this instant still differs from where it will settle, so the display must go on redrawing.</summary>
    public bool Animating(long now) => _count > 0 && (!_presented || Math.Min(_render, now - Latency) < _settle);

    /// <summary>How far through the newest segment of the timeline the drawing is, 0 to 1 (a record for the trace).</summary>
    public double Alpha => _count < 2 ? 1 : Math.Clamp((double)(_render - _time[Index(1)]) / Math.Max(1, _time[Newest] - _time[Index(1)]), 0, 1);

    /// <summary>The render time minus the newest key's time, in frame periods (a record for the trace: negative while the drawing is still behind it).</summary>
    public double RenderBehind => _count == 0 ? 0 : (double)(_render - _time[Newest]) / _period;

    /// <summary>Where the scroll origin is drawn (before rounding).</summary>
    public (double X, double Y) ViewDrawn => (_viewDrawnX, _viewDrawnY);

    /// <summary>
    /// Fixes the render time for the picture about to be drawn at this instant, and the scroll origin for it. The time follows the clock one frame period behind, but advances by the display's
    /// own period per present (learned from the presents, so the jitter of when the loop got to each present does not show), corrected by a tenth of its error and by no more than a quarter of
    /// a display period each present: a stall is dropped, not made up in one present, and what it cost is won back slowly.
    /// </summary>
    public void Present(long now)
    {
        if (_count == 0)
        {
            return;
        }
        var target = now - Latency;
        if (!_presented || _settled)
        {
            _render = target;
        }
        else
        {
            var dt = now - _lastNow;
            if (dt < _display * 2)
            {
                _display = _display * 0.95 + dt * 0.05;
            }
            var error = target - (_render + _display);
            _render += (long)(_display + Math.Clamp(error * 0.1, -_display * 0.25, _display * 0.25));
            _render = Math.Clamp(_render, target - LagFrames * _period, target);
        }
        _presented = true;
        _lastNow = now;
        _settled = _render >= _settle;
        var window = _period * ScrollWindowFrames;
        (_viewDrawnX, _viewDrawnY) = (Average(_viewX, _render - window, _render), Average(_viewY, _render - window, _render));
        (_viewIntX, _viewIntY) = ((int)Math.Round(_viewDrawnX), (int)Math.Round(_viewDrawnY));
    }

    /// <summary>The place of an actor on the timeline at the render time, before rounding.</summary>
    public (double X, double Y) ActorDrawn(int actor) =>
        (uint)actor >= ActorTable.Capacity || _count == 0 ? (0, 0) : (Sample(_x, actor, _render), Sample(_y, actor, _render));

    /// <summary>The pixels to add to an actor's place as the game has it now (<paramref name="x"/>, <paramref name="y"/>, its cached position) so that it shows where the timeline has it relative to the drawn scroll origin.</summary>
    public (int X, int Y) ActorOffset(int actor, int x, int y)
    {
        if ((uint)actor >= ActorTable.Capacity || _count == 0)
        {
            return (0, 0);
        }
        var drawn = ActorDrawn(actor);
        // relative to the rounded origin the map is drawn at (not the unrounded average): an actor that stands is then exactly where its tile is, whatever the scroll's fraction
        return ((int)Math.Round(drawn.X - _viewIntX) + _viewIntX - x, (int)Math.Round(drawn.Y - _viewIntY) + _viewIntY - y);
    }

    /// <summary>The scroll origin to draw the world's tiles at: the averaged timeline, rounded to a pixel (the game's own origin before the first frame).</summary>
    public (int X, int Y) ViewOrigin => (_viewIntX, _viewIntY);

    // the value of one coordinate of one actor on the piecewise-linear timeline at an instant (the end values outside it)
    private double Sample(int[][] values, int actor, long at)
    {
        var count = Math.Min(_count, Keys);
        var newest = Index(0);
        if (at >= _time[newest])
        {
            return values[newest][actor];
        }
        for (var back = 1; back < count; back++)
        {
            var older = Index(back);
            if (at >= _time[older])
            {
                var newer = Index(back - 1);
                return values[older][actor] + (double)(values[newer][actor] - values[older][actor]) * (at - _time[older]) / Math.Max(1, _time[newer] - _time[older]);
            }
        }
        return values[Index(count - 1)][actor];
    }

    // the mean over [from, to] of a view coordinate that is piecewise linear on the timeline (constant beyond its ends)
    private double Average(int[] view, long from, long to)
    {
        var count = Math.Min(_count, Keys);
        if (to <= from)
        {
            return ViewAt(view, to);
        }
        // the integral is the sum of trapezoids between the keys inside the window and the window's two ends
        var sum = 0.0;
        var edge = from;
        var edgeValue = ViewAt(view, from);
        for (var back = count - 1; back >= -1; back--)
        {
            var t = back >= 0 ? _time[Index(back)] : to;
            if (back >= 0 && (t <= from || t >= to))
            {
                continue;
            }
            var value = back >= 0 ? view[Index(back)] : ViewAt(view, to);
            sum += (edgeValue + value) * 0.5 * (t - edge);
            (edge, edgeValue) = (t, value);
        }
        return sum / (to - from);
    }

    private double ViewAt(int[] view, long at)
    {
        var count = Math.Min(_count, Keys);
        var newest = Index(0);
        if (at >= _time[newest])
        {
            return view[newest];
        }
        for (var back = 1; back < count; back++)
        {
            var older = Index(back);
            if (at >= _time[older])
            {
                var newer = Index(back - 1);
                return view[older] + (double)(view[newer] - view[older]) * (at - _time[older]) / Math.Max(1, _time[newer] - _time[older]);
            }
        }
        return view[Index(count - 1)];
    }
}
