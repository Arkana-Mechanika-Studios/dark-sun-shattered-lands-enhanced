using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Cinematics;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The machine around the cinematic player on the GUI stack: the clock that counts its ticks (the callbacks of the music sequence the movie plays over), the pump timer of the palette
/// colour cycles (70 Hz, on the shell's clock), the keyboard queue (a key press stops the movie), the VGA palette registers (<see cref="VgaDac"/>), the palette colour cycles (the game's
/// one table), the two screen pages (the stack's visible page and its working page, drawn through the stack's surface table), the page flip and the archive CINE.GFF the movie's
/// resources are read from. The visible page is shown through the shell about every 1/70 s while the player waits or polls, and at every page flip.
/// </summary>
// orig: the driver and hardware routines the player overlays call (IMovieHost lists them with their offsets). The tick counter 3931:02C5 is not the timer's: the sequence trigger callback
// sub_41675 (exe 0x36A75) adds one to it for every callback event with the value 0x7F that the playing XMIDI sequence fires (XmidiCallbacks), which is why the movie scripts start a music
// cue first and why the cinematics are off with the sound gate DS:1162. The timer the player registers (sub_441CF, 70 Hz by sub_443E2) runs sub_992A0 (found as the argument of the
// registration in the start-up sub_98D33), which steps the palette colour cycles when the player's cycling word 40E2:0004 is exactly 1; the keyboard driver delivers a key press as
// the event word 1 (sub_3FFAC)
// DIVERGENCE: the sequence is not played here (the sound host plays it, or nothing does); its callbacks are read from the XMIDI chunk (GSEQ, else LSEQ, of the cue's id in CINE.GFF) and
// fired on the shell's clock from the moment the music starts, while no sequence plays the counter free-runs at the pace of the first sequence's callbacks (9.6 a second) so a movie never
// waits forever (the original does). The hardware timer is a clock read when the player looks at it (every poll, wait and fade step), so the ticks and the cycle steps are counted up to
// the time of the look; a look after a long gap (more than 4 seconds) counts 4 seconds. A key press is delivered only while the player holds the input claim (the keyboard handler appends
// events only with DS:3CEF = 1). The mouse is not read. The page flip swaps the pixels of the two pages (the original swaps the planes' memory); gfx_draw_bitmap_checked's mirror flags are
// not read (the player always passes 0). Fades and the like wait one 70 Hz retrace through <see cref="WaitRetrace"/>
internal sealed class SdlMovieHost : IMovieHost
{
    /// <summary>The refresh rate the retrace waits are paced by: a 320 x 200 VGA mode refreshes at 70 Hz.</summary>
    public const double RefreshHertz = 70;

    private const double PresentMilliseconds = 1000 / RefreshHertz;
    private const int MaxCatchUpTicks = 4 * 70;
    private const double FreeRunMilliseconds = 12.5 * 1000 / 120;
    private const int SpinsBeforeIdle = 200;

    private static readonly GffTag Bma = GffTag.Parse("BMA ");
    private static readonly GffTag Acf = GffTag.Parse("ACF ");
    private static readonly GffTag Pal = GffTag.Parse("PAL ");
    private static readonly GffTag Bmp = GffTag.Parse("BMP ");
    private static readonly GffTag Gseq = GffTag.Parse("GSEQ");
    private static readonly GffTag Lseq = GffTag.Parse("LSEQ");

    private readonly MovieState _state;
    private readonly GuiStack _stack;
    private readonly VgaDac _dac;
    private readonly PaletteCycles _cycles;
    private readonly IMovieShell _shell;
    private bool _queue;
    private int _keys;
    private bool _quit;
    private int _spins;
    private ushort _nextTimer = 1;
    private ushort _timer;
    private bool _running;
    private int _hertz = 70;
    private double _origin;
    private long _credited;
    private double _lastShown;
    private double _lastRetrace;
    private double[] _callbacks = [];
    private int _nextCallback;
    private double _musicOrigin;
    private double _musicEnd = double.NegativeInfinity;
    private double _nextTick;
    private double _tickGap = FreeRunMilliseconds;

    /// <summary>The host over a stack and its palette registers.</summary>
    /// <param name="state">the player's data, whose tick counter this host advances</param>
    /// <param name="stack">the GUI stack whose pages and surface table the movie draws on</param>
    /// <param name="dac">the palette registers the stack and the screen share</param>
    /// <param name="cycles">the game's palette colour-cycle table</param>
    /// <param name="shell">the clock, the window and its events</param>
    public SdlMovieHost(MovieState state, GuiStack stack, VgaDac dac, PaletteCycles cycles, IMovieShell shell)
    {
        (_state, _stack, _dac, _cycles, _shell) = (state, stack, dac, cycles, shell);
        _lastShown = _lastRetrace = shell.Now;
        _nextTick = shell.Now + _tickGap;
    }

    /// <summary>The archive the movie's resources are read from (CINE.GFF), while it is open; the game's RESOURCE.GFF answers what it lacks.</summary>
    // orig: the archive sub_6BBAD(0x53C) opens, the most recent one, so the resource search tries it first
    public GffArchive? Archive { get; set; }

    /// <summary>Whether the music plays the MT-32's sequences (device type 3: the callbacks are read from LSEQ), asked at each music start.</summary>
    public Func<bool>? RolandSequences { get; set; }

    /// <summary>The player's timer callback: run once for every tick the counter advances.</summary>
    // orig: sub_992A0 exe 0x92970
    public Action? TimerTick { get; set; }

    /// <summary>The audible ramp of the music sequence (mode 0x33 to silence, 0x32 from silence up), the sound host's; none only records the call.</summary>
    // orig: sub_45E3D exe 0x3B23D (replaced.csv: the SDL audio host's volume ramp)
    public Action<int, int>? Fade { get; set; }

    /// <summary>The ramps the player asked for, as (milliseconds, mode).</summary>
    public List<(int Milliseconds, int Mode)> Fades { get; } = [];

    /// <summary>Called with the visible page after every frame the player draws on it.</summary>
    public Action<int, IndexedCanvas>? OnFrame { get; set; }

    /// <summary>
    /// Called after every palette-register range write (the player's, and the colour-cycle pump's, each reported with its first colour, count and the bytes written), bitmap draw and
    /// page flip, the three operations the original's recorder watched (oracle/contracts/cinematics); none by default.
    /// </summary>
    public Action<MovieOperation>? Trace { get; set; }

    /// <summary>The number of bitmap draws on the visible page so far.</summary>
    public int FramesDrawn { get; private set; }

    /// <summary>Whether the player closed the window.</summary>
    public bool QuitRequested => _quit;

    /// <summary>Where the notes of what could not be done go.</summary>
    public Action<string>? Log { get; set; }

    /// <summary>The number of pump timer ticks counted since it was last started.</summary>
    public long TicksCounted => _credited;

    /// <summary>Whether a music sequence is playing (the clock follows its callbacks).</summary>
    public bool MusicPlaying => _musicEnd > _shell.Now;

    /// <summary>The number of callback events the playing sequence has fired.</summary>
    public int CallbacksFired => _nextCallback;

    /// <summary>The cues the clock followed, in order.</summary>
    public List<int> MusicCues { get; } = [];

    /// <summary>Whether a timer is running.</summary>
    public bool TimerRunning => _running;

    /// <summary>The time on the shell's clock.</summary>
    public double Now => _shell.Now;

    // ---------------------------------------------------------------- keyboard

    /// <inheritdoc />
    // orig: sub_2FC2:0158 exe 0x35178 with the 50 events of 10 bytes sub_98D33 allocates
    public bool InstallInputQueue()
    {
        _queue = true;
        _keys = 0;
        return true;
    }

    /// <inheritdoc />
    // orig: sub_3FFAC exe 0x353AC: -1 without a queue, 0 with no event, else the event word at the head (1 for a key press)
    public int NextInputEvent()
    {
        if (!_queue)
        {
            return -1;
        }
        Service(false);
        if (_quit)
        {
            return 1;
        }
        if (_keys > 0)
        {
            _keys--;
            return 1;
        }
        return 0;
    }

    /// <inheritdoc />
    // orig: sub_3FC4E exe 0x3504E
    public void RemoveInputQueue()
    {
        _queue = false;
        _keys = 0;
        Show();
    }

    // ---------------------------------------------------------------- timer

    /// <inheritdoc />
    // orig: sub_441CF exe 0x395CF; DIVERGENCE: one timer at a time (the player registers one)
    public ushort RegisterTimer()
    {
        _timer = _nextTimer++;
        return _timer;
    }

    /// <inheritdoc />
    // orig: sub_443E2 exe 0x397E2
    public void SetTimerFrequency(ushort handle, int hertz)
    {
        Advance(_shell.Now);
        _hertz = Math.Max(1, hertz);
        _origin = _shell.Now;
        _credited = 0;
    }

    /// <inheritdoc />
    // orig: sub_44301 exe 0x39701
    public void StartTimer(ushort handle)
    {
        if (_running)
        {
            return;
        }
        _running = true;
        _origin = _shell.Now;
        _credited = 0;
    }

    /// <inheritdoc />
    // orig: sub_44347 exe 0x39747
    public void StopTimer(ushort handle)
    {
        Advance(_shell.Now);
        _running = false;
    }

    /// <inheritdoc />
    // orig: sub_4429A exe 0x3969A
    public void ReleaseTimer(ushort handle)
    {
        _running = false;
        _timer = 0;
    }

    // Counts what the time that has passed since the last look brought: the pump timer's ticks (each runs the callback that steps the colour cycles) and the music callbacks
    // (each adds one to the tick counter).
    private void Advance(double now)
    {
        AdvancePump(now);
        AdvanceCounter(now);
    }

    private void AdvancePump(double now)
    {
        if (!_running)
        {
            return;
        }
        var target = (long)Math.Floor((now - _origin) * _hertz / 1000);
        var due = target - _credited;
        if (due <= 0)
        {
            return;
        }
        if (due > MaxCatchUpTicks)
        {
            _origin += (due - MaxCatchUpTicks) * 1000.0 / _hertz;
            due = MaxCatchUpTicks;
            target = _credited + due;
        }
        _credited = target;
        for (var tick = 0; tick < due; tick++)
        {
            TimerTick?.Invoke();
        }
    }

    private void AdvanceCounter(double now)
    {
        var counted = 0;
        while (true)
        {
            var playing = _nextCallback < _callbacks.Length;
            var at = playing ? _musicOrigin + _callbacks[_nextCallback] : _nextTick;
            if (at > now)
            {
                return;
            }
            if (counted++ >= MaxCatchUpTicks)
            {
                // a long gap: the rest of it is not counted
                if (playing)
                {
                    while (_nextCallback < _callbacks.Length && _musicOrigin + _callbacks[_nextCallback] <= now)
                    {
                        _nextCallback++;
                    }
                }
                else
                {
                    _nextTick = now + _tickGap;
                }
                return;
            }
            _state.Ticks = (ushort)(_state.Ticks + 1);
            _spins = 0;
            if (playing)
            {
                var gap = _nextCallback > 0 ? _callbacks[_nextCallback] - _callbacks[_nextCallback - 1] : 0;
                _tickGap = gap > 0 ? gap : _tickGap;
                _nextCallback++;
            }
            _nextTick = at + _tickGap;
        }
    }

    /// <summary>
    /// The player started a music cue: when no sequence is playing, the clock follows the callbacks of that cue's XMIDI sequence from now on.
    /// </summary>
    /// <param name="cue">the sound id the script asked for</param>
    // orig: sub_993B0 exe 0x92BA0 starts the music only when the pending sequence is not playing (sub_44756 on DS:3D2D); the sequence's trigger callbacks then drive sub_41675
    public void MusicStarted(int cue)
    {
        var now = _shell.Now;
        Advance(now);
        if (_musicEnd > now)
        {
            return;
        }
        // the sequence the device plays: the MT-32's (LSEQ) on an MT-32, else the General MIDI one (GSEQ); either when the other is missing
        var (first, second) = RolandSequences?.Invoke() == true ? (Lseq, Gseq) : (Gseq, Lseq);
        var chunk = Archive?.ReadChunk(first, cue) ?? Archive?.ReadChunk(second, cue);
        var timeline = chunk is null ? null : XmidiCallbacks.Read(chunk);
        MusicCues.Add(cue);
        if (timeline is null)
        {
            Log?.Invoke($"Music {cue}: no sequence in the cinematic file; the clock free-runs");
            return;
        }
        (_callbacks, _nextCallback, _musicOrigin, _musicEnd) = (timeline.Callbacks, 0, now, now + timeline.Length);
    }

    /// <summary>
    /// Opt-in convenience (<c>--quick-skip</c>, off by default): a key pressed during a wait that does not look at the keyboard ends the wait at once, so the poll that follows every
    /// instruction stops the scene without the rest of the hold.
    /// </summary>
    // DIVERGENCE: not in the original, opt-in and off by default. Its wait operation (sub_990D1 exe 0x927A1) spins on the tick counter without reading the keyboard, so a key pressed in a 6 to 15 second hold is
    // acted on only when the hold is over (the queue keeps it; the poll of sub_98640 after the instruction takes it)
    public bool QuickSkip { get; set; }

    /// <inheritdoc />
    // orig: the spin loops of sub_990D1 exe 0x927A1; DIVERGENCE: time passes in the shell's idle instead
    public void AwaitTimer()
    {
        Service(true);
        if (QuickSkip && (_keys > 0 || _quit))
        {
            // every look counts a tick, so the wait runs out at once and the key is read by the poll after it
            _state.Ticks = (ushort)(_state.Ticks + 1);
        }
    }

    // One look at the machine: the ticks that have passed are counted, the window's events taken, the page shown when it is due, and, when the player has been looking
    // over and over without the counter moving (or has nothing else to do), a little time is let pass.
    private void Service(bool idle)
    {
        var now = _shell.Now;
        var before = _state.Ticks;
        Advance(now);
        var events = _shell.Pump();
        _quit |= events.Quit;
        if (_state.InputClaimed)
        {
            _keys += events.KeyPresses;
        }
        if (now - _lastShown >= PresentMilliseconds)
        {
            Show();
        }
        if (_state.Ticks != before)
        {
            _spins = 0;
        }
        if (idle || ++_spins > SpinsBeforeIdle)
        {
            _spins = 0;
            _shell.Idle();
        }
    }

    /// <summary>Shows the visible page now.</summary>
    public void Show()
    {
        _shell.Show(_stack.Screen);
        _lastShown = _shell.Now;
    }

    /// <summary>
    /// Waits for the next vertical retrace (every 1/70 s): the page is shown, the ticks counted and the events taken while the time passes.
    /// </summary>
    // orig: gfx_wait_retrace_near (the fades' pace), sub_1C274 (the n retraces of sub_70F38)
    public void WaitRetrace()
    {
        Show();
        var next = _lastRetrace + PresentMilliseconds;
        while (_shell.Now < next)
        {
            Service(true);
        }
        _lastRetrace = Math.Max(_shell.Now, next);
    }

    /// <summary>Waits for a number of retraces.</summary>
    // orig: sub_70F38 exe 0x67948 (n times sub_1C274)
    public void WaitRetraces(int count)
    {
        for (var retrace = 0; retrace < count && !_quit; retrace++)
        {
            WaitRetrace();
        }
    }

    // ---------------------------------------------------------------- resources

    private byte[]? Chunk(GffTag type, int id) => Archive?.ReadChunk(type, id) ?? _stack.Resources.Archive.ReadChunk(type, id);

    /// <inheritdoc />
    // orig: gff_read_range sub_34DA6 exe 0x2A1A6 (tag "BMA ", a range of the chunk)
    public bool ReadStream(uint resource, uint start, Span<byte> destination)
    {
        if (Archive is null || !Archive.TryFind(Bma, (int)resource, out var chunk))
        {
            return false;
        }
        var data = Archive.Read(chunk);
        if (start > data.Length || destination.Length > data.Length - (int)start)
        {
            return false;
        }
        data.Slice((int)start, destination.Length).CopyTo(destination);
        return true;
    }

    /// <inheritdoc />
    // orig: vm_resource_read exe 0x29EA4 with the tag "PAL "
    public byte[]? ReadPalette(int id) => Chunk(Pal, id);

    /// <inheritdoc />
    // orig: vm_resource_get sub_34A33 exe 0x29E33 with the tag "ACF "
    public byte[]? ReadScript(uint resource) => Chunk(Acf, (int)resource);

    /// <inheritdoc />
    // orig: vm_resource_read exe 0x29EA4 with the tag "BMP "
    public byte[]? ReadStill(int id) => Chunk(Bmp, id);

    // ---------------------------------------------------------------- palette

    /// <inheritdoc />
    // orig: vga_write_palette_range sub_33494 exe 0x28894
    public void WritePalette(byte[] colours, int first, int count)
    {
        _dac.WriteRange(colours, first, count);
        Trace?.Invoke(new MovieOperation("palette_write", first, count, 0, 0, colours.AsSpan(0, Math.Min(colours.Length, count * 3)).ToArray()));
    }

    /// <inheritdoc />
    // orig: sub_1C2A7 exe 0x116A7
    public (byte Red, byte Green, byte Blue) ReadPaletteEntry(int index) => _dac.Read(index);

    /// <inheritdoc />
    // orig: sub_1C28C exe 0x1168C
    public void WritePaletteEntry(int index, byte red, byte green, byte blue) => _dac.Write(index, red, green, blue);

    /// <inheritdoc />
    // orig: vga_start_cycle sub_33307 exe 0x28707
    public void StartColorCycle(int slot, int first, int count, int rate) => _cycles.Start(slot, (byte)first, (byte)count, (ushort)rate);

    /// <inheritdoc />
    // orig: sub_3335E exe 0x2875E
    public void EnableColorCycle(int slot) => _cycles.Enable(slot);

    /// <inheritdoc />
    // orig: sub_33382 exe 0x28782
    public void DisableColorCycle(int slot) => _cycles.Disable(slot);

    /// <inheritdoc />
    // orig: sub_333C7 exe 0x287C7 (vga_stop_cycle for every slot)
    public void StopColorCycles()
    {
        for (var slot = 0; slot < PaletteCycles.SlotCount; slot++)
        {
            _cycles.Stop(slot);
        }
    }

    /// <inheritdoc />
    // orig: vga_color_cycle_pump exe 0x287FC
    public void PumpColorCycle()
    {
        if (Trace is null)
        {
            _cycles.Tick(_dac);
            return;
        }
        // the slots that step now (running, defined, counter at 1): each writes its range back through the range routine sub_33494 in the original
        var stepping = new List<PaletteCycleSlot>();
        for (var slot = 0; slot < PaletteCycles.SlotCount; slot++)
        {
            var cycle = _cycles[slot];
            if ((cycle.Flags & PaletteCycles.Running) != 0 && (cycle.Flags & PaletteCycles.Defined) != 0 && cycle.Counter == 1 && cycle.Count != 0)
            {
                stepping.Add(cycle);
            }
        }
        _cycles.Tick(_dac);
        foreach (var cycle in stepping)
        {
            var bytes = new byte[cycle.Count * 3];
            for (var k = 0; k < cycle.Count; k++)
            {
                var (red, green, blue) = _dac.Read((cycle.First + k) & 0xFF);
                (bytes[3 * k], bytes[3 * k + 1], bytes[3 * k + 2]) = (red, green, blue);
            }
            Trace(new MovieOperation("palette_write", cycle.First, cycle.Count, 0, 0, bytes));
        }
    }

    /// <inheritdoc />
    // orig: sub_45E3D exe 0x3B23D
    public void FadeSequence(int milliseconds, int mode)
    {
        Fades.Add((milliseconds, mode));
        Fade?.Invoke(milliseconds, mode);
    }

    // ---------------------------------------------------------------- pages

    /// <inheritdoc />
    // orig: gfx_draw_bitmap_checked sub_2D220 exe 0x22620 (SurfaceCanvases.DrawChecked): nothing is drawn for a frame that is not there or has no rows
    public void DrawBitmap(int surface, int x, int y, int flags, byte[] bitmap, int frame)
    {
        _stack.Canvases.DrawChecked((short)surface, x, y, SdlMovieVideo.Frame(bitmap, frame));
        Trace?.Invoke(new MovieOperation("bitmap", frame, surface, x, y, null));
        if (surface == VideoPages.Visible)
        {
            FramesDrawn++;
            OnFrame?.Invoke(FramesDrawn, _stack.Screen);
        }
    }

    /// <inheritdoc />
    // orig: sub_1F014 exe 0x14414 with -1: the two pages trade places
    public void FlipPages()
    {
        var visible = _stack.Canvases.Canvas(VideoPages.Visible);
        var hidden = _stack.Canvases.Canvas(VideoPages.Hidden);
        var pixels = visible.Pixels.ToArray();
        hidden.Pixels.CopyTo(visible.Pixels, 0);
        pixels.CopyTo(hidden.Pixels, 0);
        var covered = visible.Covered.ToArray();
        hidden.Covered.CopyTo(visible.Covered, 0);
        covered.CopyTo(hidden.Covered, 0);
        Trace?.Invoke(new MovieOperation("page_flip", 0, 0, 0, 0, null));
        Show();
    }

    /// <inheritdoc />
    // orig: sub_1DF23 exe 0x13323
    public void FillSurface(int surface, int colour) => _stack.Canvases.Fill((short)surface, (byte)colour);
}

/// <summary>One operation the original's recorder watched: its name (palette_write, bitmap, page_flip), its arguments and, for a palette write, the bytes written.</summary>
internal readonly record struct MovieOperation(string Name, int A, int B, int X, int Y, byte[]? Bytes);
