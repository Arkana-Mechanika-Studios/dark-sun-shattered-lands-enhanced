using System.Diagnostics;
using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Presentation;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The window a saved game is played in: one 320 x 200 screen shared by the world and the script text window. The main loop feeds the SDL events to the session's input queue (the
/// drivers of the original), polls and dispatches the messages through the stack (sub_35C75, sub_35A17), runs the world's frame, and draws the world with the text window over it. A script
/// that opens the text window blocks the loop in the window's own event loop, so the world waits while it is open, as the
/// original's does.
/// </summary>
// orig: the main loop obtains a GUI message (exe 0x2B075), dispatches it (0x2AE17), then calls the idle pump 0x1CA61, which
// updates the world
// DIVERGENCE: the window does not run GuiRun's loop (sub_3595C) itself: its pass takes the SDL events into the queue, polls and dispatches while the queue holds records, and runs the
// world frame as the idle pump. The mouse the poll found over no window is the scene's (RegionClicks, the scene callback DS:A123); the keys no window claimed (message kind 6) are the
// world's hot keys, whose BIOS key words are read back as the keys they came from
internal sealed partial class WorldWindow : IDisposable, IReplaySeam<ITextWindowInput>
{
    private const int ScrollStep = 16;
    private const int DrainLimit = 64;

    // the most ticks one loop pass makes before it presents (a display slower than 96 Hz shows a few ticks at a time at most; a longer backlog is dropped by the pacer)
    private const int MaxTicksPerPass = 4;

    private readonly GuiSession _gui;
    private readonly bool _ownsGui;
    private readonly TextWindowHost _text;
    private GameSession? _session;
    private string _status = "";
    private readonly IDisposable? _timerPeriod;
    private bool _eventsSeen;
    private int _ticksSinceFrame;
    private bool _pressActed;

    // the press that began the click was the scene's (no window of the stack held the point when it arrived): only then does its release do the click. It is noted before the stack
    // runs the press, which a window may take and close itself on
    private bool _pressOnScene;

    private void NotePress()
    {
        var (x, y) = _gui.Input.Pointer;
        _pressOnScene = Automap is not { Active: true } && SceneOwns(x, y);
    }
    private WorldSmoothing? _smoothing;
    private PacingTrace? _trace;
    private long _tickStamp;
    private long _lastPresent;
    private (double X, double Y, double GameX, double GameY, double ViewX, double ViewY, double GameViewX, double GameViewY, double Alpha) _drawn;

    /// <summary>The ticks of the 96 Hz clock between two world frames (see <see cref="WorldFeel.FrameTicks"/>).</summary>
    internal int FrameTicks { get; set; } = WorldFeel.FrameTicks;

    /// <summary>Whether the display interpolates the actors and the scroll between world frames (see <see cref="WorldSmoothing"/>).</summary>
    internal bool Smooth { get; set; } = WorldFeel.Smooth;

    /// <summary>The world frames <see cref="Run"/> and <see cref="Ticks"/> have made.</summary>
    internal long Frames { get; private set; }

    /// <summary>What the last key or click did.</summary>
    internal string Status => _status;

    /// <summary>The in-game interface the window calls where the original's main loop reaches it (<see cref="IWorldInterface"/>); none draws the world alone.</summary>
    internal IWorldInterface? Interface { get; set; }
    private (int X, int Y) _mouse;
    private bool _quit;

    /// <param name="art">the text window's art</param>
    /// <param name="visible">whether the window shows (when this makes its own session)</param>
    /// <param name="gui">the GUI session whose page the world is drawn on and which presents it; none makes a session over the game folder (<see cref="PlayCommand.Folder"/>)</param>
    // orig: sub_294E4 / sub_2DBD2 draw the world onto the screen surface, which the display exchange shows; here the surface is the session's page and the exchange is GuiSession.Present
    public WorldWindow(TextWindowArt art, bool visible, GuiSession? gui = null)
    {
        _ownsGui = gui is null;
        _gui = gui ?? new GuiSession(PlayCommand.Folder, visible);
        _text = new TextWindowHost(art, () => Session.View.Palette, _gui, DrawWorld, visible);
        // the window manager, the text engine and the text window follow the attached game's mode (Classic until a game is attached)
        Func<Core.GameplayMode> mode = () => _session?.World.Mode ?? Core.GameplayMode.Classic;
        _gui.Stack.Manager.ModeSource = mode;
        _gui.Stack.Engine.ModeSource = mode;
        _text.Window.ModeSource = mode;
        _timerPeriod = visible ? HighResolutionTimer.Begin() : null;
    }

    /// <summary>The menu item (0-based) a hidden window picks.</summary>
    public int HiddenAnswer { get => _text.HiddenAnswer; set => _text.HiddenAnswer = value; }

    /// <summary>The answers a hidden window's script text takes instead of its own (a replay's recorded inputs; see <see cref="TextWindowHost.Answers"/>).</summary>
    ITextWindowInput? IReplaySeam<ITextWindowInput>.Answer { get => _text.Answers; set => _text.Answers = value; }

    /// <summary>The window the session's scripts print to.</summary>
    public TextWindow Text => _text.Window;

    public GameSession Session => _session ?? throw new InvalidOperationException("No game is attached.");

    /// <summary>The character screens (the statistics screen and the inventory) over the world, once the game and its art are attached.</summary>
    public CharacterScreensHost? Screens { get; private set; }

    /// <summary>The automap over the world (the M key), once the game and its art are attached.</summary>
    public AutomapWindow? Automap { get; private set; }

    /// <summary>The load and save selector over the world, once the game and its art are attached: the original's keys F1 (save) and F2 (load), its quit menu (Escape, F3, Alt-X) and its command bar's menus (Tab) open it through the interface.</summary>
    // orig: sub_7CBF0 exe 0x7448A (the selector), reached from sub_79E43 (F1, F2, the quit menu) and the command bar's callback sub_6B2B0
    public SaveMenuWindow? SaveMenu { get; private set; }

    /// <summary>The saved game the load selector chose: the window stops and its owner opens that game.</summary>
    public string? LoadedPath { get; private set; }

    /// <summary>Attaches the game and shows the selected party member, as opening a scene does.</summary>
    public void Attach(GameSession session, GuiArt? gui = null)
    {
        _session = session;
        // orig: _main's colour-cycle tick writes the palette registers this window shows
        session.CycleDisplay = _gui.StepCycles;
        // orig: a dismissed dialogue resumes the scene (sub_27CC9), whose sub_31ADB reloads the whole palette
        session.World.PaletteReload = () => _gui.ReloadPalette(session.View.Palette);
        // orig: sub_856F5, the dialog end of a teleport or a region change, frees the text and question windows (GitHub issue #9)
        session.World.DialogWindowsClosed = _text.Window.EndDialogs;
        _ = session.Movies ?? session.ConnectMovies(_gui);   // the story scenes (hook: cinematics)
        LoadedPath = null;
        Screens = gui is null ? null : new CharacterScreensHost(session, gui, _gui);
        if (Screens is not null)
        {
            // the scene's window under a closed screen: the world and the interface drawn on the stack's page (WIND 3001's paint, which the rewrite's stack does not hold)
            Screens.SceneRepaint = () =>
            {
                // on a cleared page, as the window's own composition (TextWindowHost.RedrawBehind): a tile's transparent pixel shows 0 (BUG (changed) sub_31D62-tile-hole-page-residue)
                var page = _gui.Stack.Screen;
                Array.Clear(page.Pixels);
                Array.Clear(page.Covered);
                Session.View.Draw(page, Session.World, Session.World.Engine.View.X, Session.World.Engine.View.Y);
                Interface?.Draw(_gui.Stack);
            };
        }
        Automap = gui is null ? null : new AutomapWindow(gui, session);
        // the selector is a window of the world's own stack, so that the keys and the mouse reach it as they reach every window (orig: the selector sub_7CE1D is a window of the one GUI)
        SaveMenu = gui is null ? null : new SaveMenuWindow(_gui.Stack, SaveMenuWindow.DefaultFolder()) { LoadRequested = path => { LoadedPath = path; ProblemReport.NoteSave(path); } };
        session.World.CombatHost = new WindowCombatHost(this);
        session.Sound?.RouteCombat();
        // the in-game interface on the stack (frame, plate, command bar, spell and effect screens, action menu): the window calls it where the main loop reaches the interface
        Interface = gui is null || Screens is null ? null : GuiWorldInterface.Create(this, session, gui, _gui, Screens);
        session.Clicks.Menu = Menu;
        if (Interface is GuiWorldInterface connected)
        {
            ConnectInterface(session, connected);
        }
        // orig: gui_run sub_3595C's first call starts the GUI (the pointer is read, the cursor put under it and drawn); the scene's input is the dispatcher's slot DS:A123.
        // The idle slot DS:A11F is not taken: the screens and the text window set and clear it for their help line
        var stack = _gui.Stack;
        stack.Run(GuiRun.StartOnly, () => _gui.Input.Pointer);
        stack.Dispatcher.SetSceneCallback(session.Clicks);
        if (session.Clicks.Controlled >= 0)
        {
            session.World.Engine.View.CenterOn(session.Clicks.Controlled, 0);
        }
    }

    // the connections between the world and the interface on the stack: the power presentation (effect objects, bursts, flights, traps) draws on the session page and its damage numbers, message
    // icons, messages and display holds are the interface's; the request host's AnimateView and ReleaseView hold and release the display through the interface; the click on an object in the look
    // mode opens the action menu
    // orig: the presentation calls of sub_7D86B / sub_7F83D / sub_89975 / sub_89FC8 (WorldPresentation); IRequestHost.AnimateView = sub_2849C + sub_89FC8 (actor, 2), ReleaseView = sub_284FD (1) +
    // sub_284BD (0); sub_69971 (the look click) through GuiInterface.OpenObject
    private void ConnectInterface(GameSession session, GuiWorldInterface connected)
    {
        var ui = connected.Interface;
        var presentation = session.ConnectPresentation(_gui.Stack, _ => _text.RedrawBehind(), ShowFrame, HoldTicks);
        ui.Bubbles.DrawnShift = ShownShift;
        presentation.DamageBubble = ui.DamageShown;
        presentation.TargetBubble = ui.TargetShown;
        presentation.MessageWindow = ui.Message;
        presentation.DisplayHold = ui.HoldDisplay;
        session.World.Engine.Host = new WorldRequestHost(session.World, new SdlRequestDevices(ui, presentation, _gui.Stack));
        session.Clicks.OpenObject = connected.OpenObject;
        // orig: sub_729F7's busy line (DS:14B3) while the regions change
        session.RegionWaiting = () => ui.ShowBusyLine(RegionWaitText);
        // orig: sub_27F55's rebuild takes the cursor off (sub_3988F) and nothing in the rebuild draws it again; the next display exchange (sub_3F3B7: erase, flip, draw), which the main loop's
        // next frame makes, shows it again. Until then the page is composed without it
        session.RegionCursorOff = () =>
        {
            var cursor = _gui.Stack.Cursor;
            if (cursor.DrawnKind != -1)
            {
                cursor.Erase();
                _cursorOffForRegion = true;
            }
        };
        session.FrameShown = () => _cursorOffForRegion = false;
        session.Update.HoverPump = () => Interface?.Tick();
        session.SceneWindowOpened = () => _gui.Stack.CursorImages.Select(WaitCursor, 1);
        _text.CursorOff = () => _cursorOffForRegion;
    }

    // orig: the wait cursor ICON 0x177A the window opener sub_6BCD2 selects (sub_6C103(0x1177A))
    private const int WaitCursor = 0x177A;

    // the cursor was taken off by a region's rebuild and no frame has shown it again since
    private bool _cursorOffForRegion;

    // orig: the data segment offset of the text sub_729F7 gives sub_60B17
    private const int RegionWaitText = 0x14B3;

    // the page shown through the world's palette registers: what the waits of a cast or a bubble present
    private void ShowFrame()
    {
        _gui.UsePalette(Session.View.Palette);
        _gui.Present();
    }

    /// <summary>Lets game ticks pass: the clock advances by that many at the game's rate (a visible window waits the time out; a hidden one does not).</summary>
    // orig: the wait on the clock DS:11D6 that sub_8A13E / sub_8A603 and the animation helpers make (40 ticks for a bubble); here the timer routine is called for each tick
    internal void HoldTicks(int ticks) => Session.HoldTicks(ticks, paced: _gui.Visible);

    /// <summary>The screen as 0xAARRGGBB words.</summary>
    public uint[] Capture() => _text.Capture();

    /// <summary>The text screens a hidden window answered by itself.</summary>
    public IReadOnlyList<uint[]> AnsweredScreens => _text.AnsweredScreens;

    /// <summary>Plays until the window closes or Escape is pressed.</summary>
    // orig: _main's loop (exe 0x1A93C) spins freely: the timer callback (WorldUpdate.Tick) makes one tick every 1/96 s (DS:1F7E), the animation pass takes at most one step per pending tick, and
    // the screen is drawn as it changes. Nothing in the loop waits (no retrace wait, no wait on the clock DS:11D6), so a frame comes as often as the machine runs the loop, at most once per tick.
    // Here each due tick is made (the clock keeps the original's rate), a world frame follows every FrameTicks-th tick (WorldFeel: the default of one frame every 8 ticks is the recordings' pace, 1 the
    // fastest the original could go), the screen is presented once per pass that changed anything (the renderer's vsync paces that, the TickPacer when there is none, and the smoothing redraws between frames), and a pass
    // with nothing due sleeps until the next tick (TickPacer) instead of spinning
    public void Run()
    {
        using var trace = PacingTrace.FromEnvironment();
        _trace = trace;
        trace?.Describe(_gui.Window, _gui.Renderer, FrameTicks, Smooth);
        var animations = Session.World.Engine.Animations;
        var pacer = Session.Pacer;
        pacer.Reset(animations.Clock);
        var lastTitle = "";
        var titleStamp = 0L;
        _ticksSinceFrame = 0;
        _smoothing = Smooth && _gui.Visible ? new WorldSmoothing(Stopwatch.Frequency * FrameTicks / GameSession.TicksPerSecond, Stopwatch.Frequency / Math.Max(30, _gui.RefreshRate)) : null;
        try
        {
            while (Pump())
            {
                if (trace is not null)
                {
                    if (trace.Finished)
                    {
                        break;
                    }
                    TraceClick(trace);
                }
                trace?.BeginPass(Frames);
                var ran = 0;
                while (ran < MaxTicksPerPass && pacer.Due(animations.Clock))
                {
                    // the frame's place on the timeline is the instant its tick was due, not the instant this pass got to it
                    _tickStamp = pacer.NextDeadline(animations.Clock);
                    Ticks(1);
                    _tickStamp = 0;
                    ran++;
                }
                if (ran == 0 && _eventsSeen)
                {
                    EventFrame();
                }
                var smoothing = _smoothing?.Animating(Stopwatch.GetTimestamp()) == true;
                if (ran > 0 || _eventsSeen || smoothing)
                {
                    IdleStep();
                    Screens?.Tick();
                    TitleIfChanged(ref lastTitle, ref titleStamp);
                    _eventsSeen = false;
                    if (!_gui.Vsync)
                    {
                        // no vertical blank to wait for: the present itself is paced at the display's rate
                        TickPacer.WaitUntil(_lastPresent + Stopwatch.Frequency / Math.Max(30, _gui.RefreshRate));
                    }
                    var shown = Stopwatch.GetTimestamp();
                    _lastPresent = shown;
                    _text.Show();
                    trace?.PresentTook((Stopwatch.GetTimestamp() - shown) * 1000.0 / Stopwatch.Frequency);
                    TracePresent(trace, ran);
                }
                else
                {
                    // nothing due: sleep to the next tick, at most a few milliseconds so that input is not left waiting
                    TickPacer.WaitUntil(Math.Min(pacer.NextDeadline(animations.Clock), Stopwatch.GetTimestamp() + Stopwatch.Frequency / 250));
                }
            }
        }
        catch (OperationCanceledException)
        {
            // the window was closed while a script's text was open
        }
        finally
        {
            _smoothing = null;
            _trace = null;
        }
    }

    // the synthetic input of the trace: a click toward the right edge of the screen, level with the leader, and the mouse reports a real mouse makes
    private void TraceClick(PacingTrace trace)
    {
        if (trace.ClickDue() && Session.Clicks.Controlled is >= 0 and var member)
        {
            var at = Session.World.Actors.CachedPosition(member);
            var view = Session.World.Engine.View;
            PointerClick(300, Math.Clamp(at.Y - view.Y, 4, 195), right: false);
        }
        if (trace.MouseDue())
        {
            // a mouse that moves (a real one reports well over a hundred times a second): each report is an event the loop answers
            PointerMove(200 + (int)(Frames & 1), 150);
            _eventsSeen = true;
        }
    }

    private void TracePresent(PacingTrace? trace, int ran)
    {
        if (trace is null)
        {
            return;
        }
        var actors = Session.World.Actors;
        var frames = new int[8];
        for (var i = 0; i < frames.Length; i++)
        {
            frames[i] = actors.RecordBytes(i)[17];
        }
        var member = Session.Clicks.Controlled is >= 0 and var m ? m : 0;
        var game = actors.CachedPosition(member);
        var d = _drawn;
        trace.Present(ran, Frames, Session.World.Engine.Animations.Clock, d.Alpha, (d.ViewX, d.ViewY), (d.GameViewX, d.GameViewY), (d.X, d.Y), (game.X, game.Y), frames);
    }

    /// <summary>The loop's answer to input between two ticks: the world's frame work (the walk's begin, the targeting) without the animation pass, which only a tick may drive.</summary>
    // orig: DS:1F7E is the timer's flag, set once per tick and cleared by the animation pass: a main-loop pass that comes before the next tick finds it clear and moves no actor. The host's frames come
    // every FrameTicks ticks, so the flag stays set between them; an input frame that took it would step every actor a frame early, as often as the mouse reports (a walk several times too fast)
    internal void EventFrame()
    {
        var update = Session.Update;
        var pending = update.TickPending;
        update.TickPending = false;
        try
        {
            Session.RunFrame();
        }
        finally
        {
            update.TickPending = pending;
        }
    }

    /// <summary>Makes that many ticks of the clock, with a world frame after every <see cref="FrameTicks"/>-th one (what the window's loop does for the ticks that are due).</summary>
    // orig: the timer callback makes the tick (WorldUpdate.Tick); _main's loop passes (RunFrame) take the pending tick, and only one step per pass: ticks that come between two passes
    // are one pending tick (DS:1F7E is a flag, not a count)
    internal void Ticks(int count)
    {
        for (var tick = 0; tick < count; tick++)
        {
            Session.Update.Tick();
            if (++_ticksSinceFrame >= Math.Max(1, FrameTicks))
            {
                _ticksSinceFrame = 0;
                Session.RunFrame();
                Frames++;
                _smoothing?.Frame(Session.World.Actors.CachedPosition, Session.World.Engine.View.X, Session.World.Engine.View.Y, _tickStamp != 0 ? _tickStamp : Stopwatch.GetTimestamp());
            }
        }
    }

    // the window title shows the region, the view origin and the mode; it is set when it changed, and at most four times a second (a window title call is not cheap)
    private void TitleIfChanged(ref string last, ref long stamp)
    {
        var now = Stopwatch.GetTimestamp();
        if (now - stamp < Stopwatch.Frequency / 4)
        {
            return;
        }
        var title = Title();
        stamp = now;
        if (title != last)
        {
            SDL_SetWindowTitle(_gui.Window, title);
            last = title;
        }
    }

    /// <summary>Takes the pending events into the input queue and runs the stack's loop on them; false when the player quits.</summary>
    // orig: the drivers append the records (the keyboard handler exe 0x35625, the mouse callback exe 0x3573D) and the main loop polls (sub_35C75 exe 0x2B075) and dispatches (sub_35A17
    // exe 0x2AE17) them; here each SDL event is appended and the loop run on it before the next, so a release finds the windows as the press left them
    internal bool Pump()
    {
        if (_endRequested)
        {
            return false;
        }
        while (SDL_PollEvent(out var e))
        {
            if (e.Type == EventQuit)
            {
                if (!AskQuit())
                {
                    return false;
                }
                continue;
            }
            if (ProblemReport.Take(e))
            {
                continue;
            }
            _eventsSeen = true;
            if (e.Type == EventMouseButtonDown)
            {
                NotePress();
            }
            _gui.Input.Handle(e);
            Drain();
            if (_quit)
            {
                return false;
            }
            Scene(e.Type, e.Type is EventMouseButtonUp or EventMouseButtonDown ? e.Button.Button : (byte)0);
        }
        return LoadedPath is null && !QuitToTitle;
    }

    /// <summary>Whether the game asked to end for the title screen (the file menu's quit, or a script's game-over request): the window stops and its owner opens the title.</summary>
    // orig: `_main` (seg_1512) tests DS:116A on every pass of its loop; when it is set it removes the visible objects (sub_2E839), closes the scene (sub_27EA1),
    // clears the world's tables and restarts at the title; the death path sets it too, but its game-over window (GameSession.GameOverRequested) has ended the run first
    public bool QuitToTitle => _session?.World.GameOver == true;

    // the window's close button: while the scene has the screen and the interface is there, it is the original's Alt-X (the quit menu: save and quit, quit, cancel) and the game goes on until the
    // player answers; with a window or an overlay open, or without the interface, it ends the program at once
    // orig: sub_79E43's key table 0x2D00 (Alt-X), 0x2E03 (Control-C), 0x3D00 (F3) and 0x011B (Escape without a closer) all run the quit menu sub_5F861
    // DIVERGENCE: a DOS program has no window to close; the close button is the host's and takes the Alt-X route so that a game is never lost without the original's own question
    internal bool AskQuit()
    {
        if (Interface is null || _session is null || !PanelFree(0, 0) || _gui.Stack.Windows.Active is not null)
        {
            return false;
        }
        return KeyWordPressed(BiosKey.AltX);
    }


    private volatile bool _endRequested;

    /// <summary>Ends the loop at its next pass without the quit menu (the window's close button now asks the original's question); a host and test hook, not a game path.</summary>
    internal void RequestEnd() => _endRequested = true;

    /// <summary>The pointer moved to a screen point (what an SDL motion event does).</summary>
    internal void PointerMove(int x, int y)
    {
        _gui.Input.Move(x, y);
        Drain();
        Scene(EventMouseMotion, 0);
    }

    /// <summary>A button released at a screen point, after its press (what a click's SDL events do).</summary>
    internal void PointerClick(int x, int y, bool right)
    {
        PointerPress(x, y, right);
        PointerRelease(x, y, right);
    }

    /// <summary>A button pressed at a screen point (what an SDL button-down event does): the walk starts here, before the release.</summary>
    internal void PointerPress(int x, int y, bool right)
    {
        var button = right ? ButtonRight : ButtonLeft;
        PointerMove(x, y);
        NotePress();
        _gui.Input.Button(button, true, x, y);
        Drain();
        Scene(EventMouseButtonDown, button);
    }

    /// <summary>A button released at a screen point, after its press.</summary>
    internal void PointerRelease(int x, int y, bool right)
    {
        var button = right ? ButtonRight : ButtonLeft;
        _gui.Input.Button(button, false, x, y);
        Drain();
        Scene(EventMouseButtonUp, button);
    }

    /// <summary>A key given as its BIOS key word (what the keyboard driver appends for a key press).</summary>
    /// <returns>false when the key quit the window</returns>
    internal bool KeyWordPressed(ushort word)
    {
        _gui.Input.KeyWord(word);
        Drain();
        return !_quit;
    }

    /// <summary>The stack's loop on what the queue holds: each record polled into a message, given to the interface, routed, and dispatched with the display exchange.</summary>
    // orig: sub_35C75 then sub_35A17 (GuiStack.Step), once per record; a bounded number of passes keeps a window that queues keys again from holding the frame
    // orig: the main loop runs while DS:11DA is set (1 from the start of the program); the quit menu's QUIT (sub_79E43, the command bar's game menu) and a save that stopped the game clear it
    // DIVERGENCE: the word is also the character screens' flag in this port, so it is set again before each message and only a clearing during that message ends the program
    internal void Drain()
    {
        var stack = _gui.Stack;
        var screens = _session?.World.Screens;
        for (var pass = 0; pass < DrainLimit && !stack.Input.IsEmpty && !_quit; pass++)
        {
            if (screens is not null)
            {
                screens.Dialog = true;
            }
            stack.Poll.Poll(null, out var message);
            if (Interface?.Handle(message) == true)
            {
                stack.Display.Present();
                _quit |= screens is { Dialog: false };
                AdoptScreens();
                continue;
            }
            if (message.Event == GuiEvent.Key)
            {
                WorldKey((ushort)message.KeyWord);
            }
            stack.Dispatcher.DispatchAndPresent(message, stack.Display);
            _quit |= screens is { Dialog: false };
            AdoptScreens();
        }
    }

    // a screen the message opened through the game's own callbacks gets its stack window now (CharacterScreensHost.AdoptOpened): the next message finds it active
    private void AdoptScreens() => Screens?.AdoptOpened();

    // a key no window claimed: a hot key of the world, or of the overlay that has the screen
    private void WorldKey(ushort word)
    {
        var symbol = KeySymbol(word);
        // the creation screen's windows have had the key from the poll already (the name field, the buttons' callbacks): the world has no hot key under them
        if (symbol == 0 || SaveMenu is { Active: true } || Screens is { CreationActive: true })
        {
            return;
        }
        if (Automap is { Active: true })
        {
            Automap.Key(symbol);
        }
        else if (Screens is { Active: true })
        {
            // the screens' own keys (their buttons by name); any other key the poll has offered to the windows already
            if (symbol is SdlKeyEscape or (>= '1' and <= '4') or 'v' or 'e' or 'i')
            {
                Screens.Key(symbol);
            }
        }
        else if (_gui.Stack.Windows.Active is null && !Key(symbol))
        {
            _quit = true;
        }
    }

    /// <summary>The key an SDL symbol stands for, read back from a BIOS key word (scan code high, ASCII low); 0 for a key the world has no use for.</summary>
    internal static int KeySymbol(ushort word)
    {
        var ascii = word & 0xFF;
        if (ascii != 0)
        {
            return ascii is >= 'A' and <= 'Z' ? ascii + ('a' - 'A') : ascii;
        }
        return (word >> 8) switch
        {
            BiosKey.Up >> 8 => SdlKeyUp,
            BiosKey.Down >> 8 => SdlKeyDown,
            BiosKey.Left >> 8 => SdlKeyLeft,
            BiosKey.Right >> 8 => SdlKeyRight,
            _ => 0,
        };
    }

    /// <summary>A left click on the scene at a screen point (a replay's click): the pointer moves there, then the press and the release reach the scene as the SDL loop delivers the events the stack's windows did not take.</summary>
    internal void SceneClickAt(int x, int y)
    {
        _gui.Input.Move(x, y);
        Scene(EventMouseMotion, 0);
        NotePress();
        Scene(EventMouseButtonDown, ButtonLeft);
        Scene(EventMouseButtonUp, ButtonLeft);
    }

    /// <summary>A right click at a screen point as the mouse delivers it: the move, the right button's press and release (the input mode steps, RegionClicks.Click).</summary>
    // orig: the mouse producer's packets of masks 1, 8 and 16 (the maintainers' notes (not published): right press / right release), polled and dispatched to the scene's right button sub_25A37
    internal void SceneRightClickAt(int x, int y)
    {
        _gui.Input.Move(x, y);
        Scene(EventMouseMotion, 0);
        NotePress();
        Scene(EventMouseButtonDown, ButtonRight);
        Scene(EventMouseButtonUp, ButtonRight);
    }

    // the mouse the stack's windows did not take: the scene's. The pointer is the driver's (the 320 x 200 screen, x in steps of 2)
    private void Scene(uint type, byte button)
    {
        var (x, y) = _gui.Input.Pointer;
        switch (type)
        {
            case EventMouseMotion:
                _mouse = (x, y);
                Automap?.Move(x, y);
                if (SceneOwns(x, y))
                {
                    Hover(x, y);
                }
                // the frame panel is told when the pointer enters or leaves it; a point under an overlay or a window of the stack is not on it
                Interface?.PointerMoved(PanelFree(x, y) ? x : -1, y);
                break;
            case EventMouseButtonDown when button is ButtonLeft or ButtonRight:
                // orig: the frame panel's control answers the press (the words 0x40 and 0x100), not the release
                _pressActed = false;
                if (PanelFree(x, y) && Interface?.Press(x, y, button == ButtonRight) == true)
                {
                    _status = button == ButtonRight ? "quick spells" : "screen";
                }
                else if (_pressOnScene && Automap is not { Active: true } && SceneOwns(x, y))
                {
                    // orig: the view control's handler (exe 0x1BCC3, 1587:1053; notification words 0x40 left press, 0x100 right press) walks, or cycles the input mode, on the PRESS; the
                    // releases (0x20, 0x80) only clear the held flags DS:0BBF / DS:0BBD, and nothing repeats while the button is held (no other reader of the flags)
                    _pressActed = true;
                    Click(x, y, button == ButtonRight);
                }
                break;
            case EventMouseButtonUp when button is ButtonLeft or ButtonRight:
                if (_pressActed)
                {
                    // the press has done it; the release only lets go
                    _pressActed = false;
                }
                else if (Automap is { Active: true })
                {
                    if (button == ButtonLeft)
                    {
                        Automap.Click(x, y);
                    }
                }
                else if (_pressOnScene && SceneOwns(x, y))
                {
                    // orig: the view control's release notifications (0x20, 0x80) do nothing; a release whose press a window took (the action window closing under the pointer) is not a click on the scene
                    _pressOnScene = false;
                    Click(x, y, button == ButtonRight);
                }
                break;
        }
    }

    // a click on the scene: the walk, the mode change or the object action, and the pointer's picture after it
    private void Click(int x, int y, bool right)
    {
        Session.Guard("click", () => _status = Session.Clicks.Click(x, y, right, Session.Update.SceneMode));
        Hover(x, y);
    }

    /// <summary>Whether the scene takes the mouse at a point: no overlay has the screen, no window of the stack holds the point and the interface does not cover it.</summary>
    internal bool SceneOwns(int x, int y) => PanelFree(x, y) && Interface?.Covers(x, y) != true;

    // whether no overlay has the screen and no window of the stack holds the point: the interface's own panels are reachable there
    private bool PanelFree(int x, int y)
    {
        if (_session is null || Screens is { Active: true } || SaveMenu is { Active: true } || Automap is { Active: true } || _text.Windows.Open)
        {
            return false;
        }
        foreach (var window in _gui.Stack.Windows.Windows)
        {
            if ((window.Flags & GuiOpenWindow.HiddenFlag) == 0 && window.Clip.Contains(x, y))
            {
                return false;
            }
        }
        return true;
    }

    // the pointer's picture over the world: walk, look, attack and blocked-ground cursors by the input mode
    // orig: sub_2826A exe 0x1D66A chooses, sub_6C103 (CursorSelector.Select) shows it
    private void Hover(int x, int y)
    {
        var resource = -1;
        Session.Guard("pointer", () => resource = Session.Clicks.PointerAt(x, y));
        if (resource >= 0)
        {
            _gui.Stack.CursorImages.Select(resource, 1);
        }
    }

    // orig: the idle pump 0x1CA61's share that follows the pointer: input mode 5's targeting; the interface's own idle pass
    // orig: sub_27661 calls sub_28D26(0x270F) before the active-actor update in the modes other than 5 (WorldUpdate.HoverPump); mode 5 calls it after the targeting
    internal void IdleStep()
    {
        TrackTargeting();
        if (Session.World.Engine.Input.UpdateMode == 5 || !Session.Update.Running)
        {
            Interface?.Tick();
        }
    }

    /// <summary>A key (the world alone, with no interface: with one, Escape, F1 to F6 and Tab are the original's and reach its menus first): Escape quits (false); the arrow keys scroll the view, C centers it on the selected member, O opens the map, 1-4 select a member, the party rests at a bed object (Rest in the object menu).</summary>
    internal bool Key(int symbol)
    {
        var view = Session.World.Engine.View;
        if (Screens?.WorldKey(symbol) == true)
        {
            return true;
        }
        switch (symbol)
        {
            case SdlKeyEscape: return false;
            case SdlKeyLeft: Scroll(view, -ScrollStep, 0); break;
            case SdlKeyRight: Scroll(view, ScrollStep, 0); break;
            case SdlKeyUp: Scroll(view, 0, -ScrollStep); break;
            case SdlKeyDown: Scroll(view, 0, ScrollStep); break;
            case 'c' when Session.Clicks.Controlled >= 0: view.CenterOn(Session.Clicks.Controlled, 1); break;
            // orig: the HUD's key 'o' (sub_79E43, HudCallbacks.Main) opens the map; the interface takes it first when it is there
            case 'o' when Automap is not null: Automap.Open(); break;
            case >= '1' and <= '4' when Session.World.Objects.Entry(symbol - '1').Kind == DarkSun.Core.Objects.ObjectKind.Combatant:
                Session.World.Registers.SelectedActor = (short)(symbol - '1');
                view.CenterOn(symbol - '1', 1);
                break;
        }
        return true;
    }

    private static void Scroll(Viewport view, int dx, int dy)
    {
        view.X = (short)Math.Clamp(view.X + dx, 0, Viewport.MapWidth - Viewport.Width);
        view.Y = (short)Math.Clamp(view.Y + dy, 0, Viewport.MapHeight - Viewport.Height);
    }

    /// <summary>A menu in the text window: a title and the lines; the 1-based answer, 0 when none.</summary>
    internal int Menu(string title, IReadOnlyList<string> options)
    {
        Text.MenuLine(0, Encoding.Latin1.GetBytes(title));
        foreach (var (option, line) in options.Select((o, i) => (o, i + 1)))
        {
            Text.MenuLine(line, Encoding.Latin1.GetBytes(option));
        }
        var chosen = Text.MenuChoice();
        Text.Print("CLOSE"u8, 0);
        return chosen;
    }

    /// <summary>A message in the text window, shown until dismissed.</summary>
    internal void Message(string text)
    {
        Text.Print(Encoding.Latin1.GetBytes(text), 0);
        Text.Continue();
        Text.Print("CLOSE"u8, 0);
    }

    /// <summary>Shows the screen now (a visible window only).</summary>
    internal void Present()
    {
        if (_gui.Visible)
        {
            _text.Show();
        }
    }

    /// <summary>One frame of input mode 5: the targeting tracks the cursor.</summary>
    private void TrackTargeting()
    {
        var world = Session.World;
        if (world.Targeting.Active)
        {
            var view = world.Engine.View;
            Session.Guard("targeting", () => world.Targeting.Update(_mouse.X + view.X, _mouse.Y + view.Y));
        }
    }

    public void Dispose()
    {
        _timerPeriod?.Dispose();
        _text.Dispose();
        if (_ownsGui)
        {
            _gui.Dispose();
        }
    }
}
