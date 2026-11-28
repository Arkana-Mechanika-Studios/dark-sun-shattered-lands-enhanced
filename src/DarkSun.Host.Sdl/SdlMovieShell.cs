using System.Diagnostics;
using DarkSun.Presentation;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>What a window reported since the last look: the key presses (each one is an event of the keyboard driver's queue) and whether the player closed the window.</summary>
internal readonly record struct MovieEvents(int KeyPresses, bool Quit);

/// <summary>
/// What the machine around the cinematic player gives it: a clock, a way to let a little time pass, the screen the visible page is shown on, and the events of the window. The
/// real shell is an SDL window (<see cref="SdlMovieShell"/>); the tests and the scene snapshots run on a clock of their own (<see cref="ManualMovieShell"/>).
/// </summary>
// orig: the timer interrupt (the clock the tick counter 3931:02C5 counts), the retrace the VGA hardware paces itself by, the display memory the DAC shows (the page flip
// sub_1F014 / the SDL present stand for it, replaced.csv) and the keyboard driver (sub_3FFAC reads its queue, the IRQ1 handler exe 0x35625 fills it)
internal interface IMovieShell
{
    /// <summary>The time in milliseconds.</summary>
    double Now { get; }

    /// <summary>Lets a little time pass (the real shell gives the processor back for a millisecond).</summary>
    void Idle();

    /// <summary>Shows the visible page through the palette registers.</summary>
    void Show(IndexedCanvas page);

    /// <summary>Takes the pending events.</summary>
    MovieEvents Pump();
}

/// <summary>The shell over the GUI session's SDL window: the wall clock, the session's presenter and the SDL events.</summary>
// DIVERGENCE: the keyboard driver delivers every key the BIOS buffers; here a key press is an SDL key-down that is not an auto-repeat. The mouse is not read (the original's
// movie queue is the keyboard's alone)
internal sealed class SdlMovieShell(GuiSession session) : IMovieShell
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    /// <inheritdoc />
    public double Now => _clock.Elapsed.TotalMilliseconds;

    /// <inheritdoc />
    public void Idle() => Thread.Sleep(1);

    /// <inheritdoc />
    public void Show(IndexedCanvas page) => session.Screen.Present(page);

    /// <inheritdoc />
    public MovieEvents Pump()
    {
        var keys = 0;
        var quit = false;
        while (SDL_PollEvent(out var e))
        {
            if (e.Type == EventQuit)
            {
                quit = true;
            }
            else if (ProblemReport.Take(e))
            {
            }
            else if (e.Type == EventKeyDown && e.Keyboard.Repeat == 0)
            {
                keys++;
            }
        }
        return new MovieEvents(keys, quit);
    }
}

/// <summary>
/// A shell with a clock of its own: time passes only in <see cref="Idle"/>, so a movie plays frame by frame in no real time and the same way every run. The pages it is shown are
/// kept (as hashes, and through a callback), and key presses can be scheduled for a time.
/// </summary>
// DIVERGENCE: not in the original; the harness the headless tests and the scene snapshots (DarkSun --scene) play movies on
internal sealed class ManualMovieShell : IMovieShell
{
    private readonly SortedDictionary<double, int> _keys = [];

    /// <summary>How far one <see cref="Idle"/> moves the clock, in milliseconds.</summary>
    public double IdleStep { get; set; } = 1;

    /// <inheritdoc />
    public double Now { get; private set; }

    /// <summary>The number of pages shown.</summary>
    public int Shown { get; private set; }

    /// <summary>Called with every page shown (the canvas is the live page: copy what must be kept).</summary>
    public Action<int, IndexedCanvas>? OnShow { get; set; }

    /// <summary>Whether the window was closed (reported by the next <see cref="Pump"/>).</summary>
    public bool CloseRequested { get; set; }

    /// <summary>Schedules a key press for a time (milliseconds on this shell's clock).</summary>
    public void PressKeyAt(double milliseconds)
    {
        _keys[milliseconds] = _keys.GetValueOrDefault(milliseconds) + 1;
    }

    /// <inheritdoc />
    public void Idle() => Now += IdleStep;

    /// <inheritdoc />
    public void Show(IndexedCanvas page)
    {
        Shown++;
        OnShow?.Invoke(Shown, page);
    }

    /// <inheritdoc />
    public MovieEvents Pump()
    {
        var presses = 0;
        foreach (var due in _keys.Keys.Where(time => time <= Now).ToArray())
        {
            presses += _keys[due];
            _keys.Remove(due);
        }
        return new MovieEvents(presses, CloseRequested);
    }
}
