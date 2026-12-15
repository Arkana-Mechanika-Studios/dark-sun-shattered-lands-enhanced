using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using DarkSun.Presentation.Gui.Interface;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The program's first screen over the GUI session: the title (WIND 3000 over the flaming banner BMP 20028 and the stone panel BMP 20029, its four buttons Start, Create, Load and
/// Exit) opened, drawn and run through the GUI stack's window opener, poll and display exchange, its rules the Core's <see cref="TitleScreen"/> (callback sub_80180). Start ends the
/// run with the new game's scene open, Create opens the statistics screen and creation (<see cref="CharacterScreensHost"/>), Load the load selector (<see cref="SaveMenuWindow"/>),
/// Exit ends the program.
/// </summary>
// orig: sub_80388 exe 0x77E68 (palette PAL 1001 sub_6BD9C(0x3E9), cursor 0x11771 sub_6C103, input mode 0 sub_29D26(0), fill 0xFE, BMP 20028 at (47, 25), BMP 20029 at (4, 45),
// the window WIND 3000 at (0, 0) with the callback sub_80180 by sub_6BCD2, the display exchange sub_284FD(1)), sub_804FC (the window freed), `_main`'s title call 42A0:0020 with flag 1
// DIVERGENCE: the original draws on the working surface and flips; the stack draws on its one page. The original's music, the palette fades (sub_1DF23, sub_1E7EB) and the flag-1 screen
// preparation (sub_2849C) are not made. The statistics screen and creation are still the host's own screens (CharacterScreensHost) drawn on an
// indexed canvas: while one is open the stack is not stepped and their canvas is copied onto the session's page (they move onto the stack in wave D). The load selector is a window of the stack
internal sealed class StackTitle : ITitleHost
{
    private const int TitleWindow = 3000;
    private const int TitlePalette = 1001;
    private const int BannerBitmap = 20028;
    private const int PanelBitmap = 20029;
    private const byte Background = 0xFE;
    private const int FlashMilliseconds = 60;
    private const int Width = GuiStack.ScreenWidth;
    private const int Height = GuiStack.ScreenHeight;

    private readonly GuiSession _session;
    private readonly GameSession _game;
    private readonly SaveMenuWindow _menu;
    private readonly GuiArt _art;
    private readonly GuiInterfaceCharacters? _characters;
    private GuiInterface? _interface;
    private GuiOpenWindow? _window;
    private bool _screensWereOpen;

    /// <summary>The title over a new game's session.</summary>
    /// <param name="session">the GUI session whose window shows the title</param>
    /// <param name="game">the new game's session</param>
    /// <param name="art">the game's GUI art for the screens behind Create and Load</param>
    /// <param name="saveFolder">the save folder (the saved-character file and the load selector's slots); default: <see cref="SaveMenuWindow.DefaultFolder"/></param>
    public StackTitle(GuiSession session, GameSession game, GuiArt art, string? saveFolder = null)
    {
        _session = session;
        _game = game;
        Title = new TitleScreen(game.World) { Host = this, StartRequested = Start, LoadRequested = OpenLoad };
        _art = art;
        Screens = new CharacterScreensHost(game, art, session) { Behind = PaintBehindScreens, TitlePortraits = PortraitCallbacks };
        // a member made at the title gets what the original's creation gives it (sub_6FCEC: the starting equipment sub_70C51, the placement, the export sub_70113): the party services of the game
        // orig: sub_6FCEC's accept path runs the same services at the title as in the world
        _characters = GuiWorldInterface.Characters(game, Screens, saveFolder);
        _menu = new SaveMenuWindow(session.Stack, saveFolder ?? SaveMenuWindow.DefaultFolder())
        {
            LoadRequested = path => LoadedPath = path,
            Finished = confirmed =>
            {
                // orig: sub_7D1BA's leave with DS:0BC9 == 0 and no load: the title opens again (42A0:0020 with 0)
                if (!confirmed && Title.Running)
                {
                    Title.Open(0);
                }
            },
        };
    }

    /// <summary>The load selector over the title.</summary>
    public SaveMenuWindow Menu => _menu;

    /// <summary>The file of the saved game the load selector chose (a new session replaces this one), or null.</summary>
    public string? LoadedPath { get; private set; }

    /// <summary>The title's rules.</summary>
    public TitleScreen Title { get; }

    /// <summary>The statistics screen and creation that Create opens.</summary>
    public CharacterScreensHost Screens { get; }

    /// <summary>The new game's scene is open: the party plays.</summary>
    public bool Started { get; private set; }

    /// <summary>What the last input did.</summary>
    public string Status { get; private set; } = "";

    /// <summary>A screen of the host (statistics, creation or the load selector) is open over the title.</summary>
    public bool Overlay => Screens.Active || _menu.Active;

    /// <summary>
    /// The roster a portrait's ADD opened over the title is up: a window of the session's stack, which takes the input and is stepped as the title's window is; leaving it brings the
    /// statistics screen back (GuiRosterScreen's leave), not the title.
    /// </summary>
    public bool RosterOpen => RosterWindow is not null;

    /// <summary>The roster's window over the title, or null.</summary>
    internal GuiOpenWindow? RosterWindow => _interface?.RosterWindow;

    /// <summary>Opens the title (the program's first screen).</summary>
    // orig: `_main` exe 0x1A93C: sub_2932F, 42A0:0020(1), then sub_3595C(2) (gui_run's first call): the pointer is read from the mouse driver, the cursor put under it and drawn, so the title's
    // arrow shows at the pointer (the screen's centre until the mouse moves) and not at the cursor's initial (0, 0)
    public void Open()
    {
        Title.Open(1);
        _session.Stack.Run(GuiRun.StartOnly, () => _session.Input.Pointer);
    }

    // the screens of the title (scene mode 0, no world under them) stand on the title's fill: the statistics screen reopened after creation had kept creation's pixels around its frame
    // (play-test of 0.9.1). DIVERGENCE: not compared with the original's page after a creation left from the title; its first open shows this fill around the frame
    private void PaintBehindScreens()
    {
        if (_game.World.SceneMode != 0)
        {
            return;
        }
        var stack = _session.Stack;
        stack.Cursor.Erase();
        stack.Drawing.FillRect(0, 0, 0, Width - 1, Height - 1, Background);
        stack.Cursor.Draw();
    }

    /// <summary>
    /// The interface's common callbacks at the title, composed when a portrait of the statistics screen is first right-clicked: the portrait menus (NEW / ADD / CANCEL, a member's EDIT or NAME,
    /// REMOVE and CLASSES or CANCEL) run on the session's stack with the button menu, the creation screen and the roster's removal over the save folder's CHARSAVE.GFF. None without the
    /// game's DSUN.EXE (no character file).
    /// </summary>
    // orig: the statistics callback sub_91A24 sends the portraits to 4272:003E (sub_79821) at the title too; its services (the menu sub_5F861, the creation 422E:003E and editing 422E:0048, the roster
    // 41AE:0020 and removal 41AE:0025, the class window 430A:0039) are the same overlays as in the world
    // DIVERGENCE: the interface is the world's composition (GuiInterface) without a scene: only its portrait callback is given to the statistics screen (the title's keys and the strip stay
    // the host's), and it is made once per title, on first use
    private IHudCallbacks? PortraitCallbacks()
    {
        if (_characters is null)
        {
            return null;
        }
        if (_interface is null)
        {
            var screens = Screens;
            var host = new GuiInterfaceHost(_game.Update.Stepping, (_, _, _, _) => -1, new GuiWorldInterface.SessionMessages(_session, () => { }),
                new GuiInterfaceActions(CreateCharacter: slot => screens.BeginCreation(slot, false), EditCharacter: slot => screens.BeginCreation(slot, true)),
                Sound: _game.Sound?.Engine, Audio: _game.Sound?.Settings, Characters: _characters);
            _interface = new GuiInterface(_session.Stack, _game.World, _art, () => screens.Characters, host);
            // the composition gives the screens all three callbacks (GuiInterface.ComposeHud); at the title only the portraits take them (TitlePortraits)
            screens.Characters.Hud = null;
            // the screen window the button menu shows again when it closes (PopupWindows.ActiveScreenWindow, set as a screen window opens): the statistics window opened before the
            // composition, so it is given now. Without it the menu left no window active and NAME put the name nowhere (GitHub issue #12)
            _session.Stack.ScreenWindowChanged?.Invoke(screens.Characters.Window);
        }
        return _interface.Hud;
    }

    // orig: sub_7CBF0 exe 0x74300 (the load selector over the title)
    private void OpenLoad()
    {
        // the selector is a window of the session's stack on the title's fill; its pictures and its input run through the stack
        _session.Stack.Cursor.Erase();
        _session.Stack.Drawing.FillRect(0, 0, 0, Width - 1, Height - 1, Background);
        _session.Stack.Cursor.Draw();
        _menu.Open(null, load: true);
        Status = _menu.Status;
    }

    private void Start()
    {
        _game.StartGame();
        Started = _game.World.SceneMode != 0;
        Status = Started ? "the new game begins" : "the new game could not begin";
    }

    // the title: the palette, the cursor, the input mode, the fill and the two bitmaps, then the window with the callback of the ported screen
    GuiControls ITitleHost.OpenWindow(bool fresh)
    {
        var stack = _session.Stack;
        if (_window is not null)
        {
            // the title opens again over its own earlier window (a cancelled load, the statistics screen left at scene mode 0)
            stack.Manager.CloseWindow(_window);
            _window = null;
        }
        stack.UsePalette(TitlePalette);
        stack.CursorImages.Select(GuiCursorResource.Default, 1);
        stack.SetInputMode(0);
        // DIVERGENCE: the original paints on the working surface, which the cursor is not on; the one page has the cursor on it, so it is taken off before the fill and drawn again after the pictures
        // (otherwise the pixels it saved are the ones under the fill, and the next erase puts back what the title replaced: the hourglass stayed at the corner)
        stack.Cursor.Erase();
        stack.Drawing.FillRect(0, 0, 0, Width - 1, Height - 1, Background);
        foreach (var (id, x, y) in new[] { (BannerBitmap, 47, 25), (PanelBitmap, 4, 45) })
        {
            if (stack.Resources.LoadGuiBitmap("BMP ", (uint)id) is { } bitmap)
            {
                stack.Drawing.DrawBitmap(0, x, y, 0, bitmap, 0);
            }
        }
        stack.Cursor.Draw();
        _window = stack.OpenWindow(TitleWindow, 0, 0, Callback) ?? throw new InvalidDataException("The title window could not be opened.");
        // orig: sub_80388 exe 0x77E68 after the open (sub_5214E = sub_6BCD2, which chose the wait cursor 0x177A): sub_284FD(1), sub_52171(0x1771, 1) = sub_6C103 once more, sub_284BD(1): the arrow comes
        // back; without it the hourglass stayed on the title
        stack.CursorImages.Select(GuiCursorResource.Default, 1);
        stack.Display.Present();
        return _window.Controls;
    }

    void ITitleHost.CloseWindow(bool toWorld)
    {
        if (_window is not null)
        {
            _session.Stack.Manager.CloseWindow(_window);
            _window = null;
        }
    }

    void ITitleHost.Present()
    {
        _session.Stack.Display.Present();
        _session.Present();
        if (_session.Visible)
        {
            SDL_Delay(FlashMilliseconds);
        }
    }

    void ITitleHost.Refresh() => _session.Stack.Display.Present();

    // the window's callback: the ported screen's
    private int Callback(GuiMessage message)
    {
        var answer = 0;
        _game.Guard("title", () => answer = Title.Callback(message));
        AfterInput();
        return answer;
    }

    /// <summary>The page as 0xAARRGGBB words, as the window shows it.</summary>
    public uint[] Capture()
    {
        if (Overlay)
        {
            DrawOverlay();
        }
        else
        {
            _session.Stack.Display.Present();
            _session.Present();
        }
        return _session.Capture();
    }

    // the host's statistics screen and creation drawn on an indexed canvas (the fill the title's window used, then the screen) and copied onto the page; the selector is on the page
    // orig: the display exchange sub_3F3B7 (erase, flip, draw) shows the cursor over the statistics and creation windows. The canvas is the page without the cursor (Screens.Draw), so the
    // cursor is taken off before the copy and drawn again over it, as the world's composition does (TextWindowHost.RedrawBehind); copying the canvas over it had left the cursor off
    // the shown page on both screens (play-test of 0.9.0: creation looked unresponsive)
    private void DrawOverlay()
    {
        if (Screens.Active)
        {
            var canvas = new IndexedCanvas(Width, Height);
            canvas.Fill(0, 0, Width, Height, Background);
            Screens.Draw(canvas);
            var cursor = _session.Stack.Cursor;
            var cursorDrawn = cursor.DrawnKind != -1;
            if (cursorDrawn)
            {
                cursor.EraseIfPagesAgree();
            }
            Array.Copy(canvas.Pixels, _session.Stack.Screen.Pixels, canvas.Pixels.Length);
            if (cursorDrawn)
            {
                cursor.DrawIfPagesAgree();
            }
        }
        // the load selector is on the page already (its window of the stack)
        _session.Present();
    }

    /// <summary>Runs until Start opens the scene, a saved game is chosen, Exit is chosen or the window is closed.</summary>
    public void Run()
    {
        while (Pump() && !Started && LoadedPath is null)
        {
            if (Overlay)
            {
                Screens.Tick();
                DrawOverlay();
            }
            else
            {
                _session.Step();
            }
            SDL_Delay(16);
        }
    }

    /// <summary>Takes the pending events: into the stack's input queue, or to the host's screen that is open over the title; false when the player quits.</summary>
    public bool Pump()
    {
        while (SDL_PollEvent(out var e))
        {
            if (e.Type == EventQuit)
            {
                return false;
            }
            if (ProblemReport.Take(e))
            {
                continue;
            }
            if (!Overlay)
            {
                _session.Input.Handle(e);
                continue;
            }
            switch (e.Type)
            {
                case EventKeyDown:
                    Key(e.Keyboard.Symbol);
                    break;
                case EventMouseMotion:
                    Screens.Move((int)e.Motion.X, (int)e.Motion.Y);
                    _menu.Move((int)e.Motion.X, (int)e.Motion.Y);
                    break;
                case EventMouseButtonDown when Screens.Active:
                    Screens.Button(true);
                    break;
                case EventMouseButtonUp when Screens.Active && e.Button.Button is ButtonLeft or ButtonRight:
                    Screens.Click((int)e.Button.X, (int)e.Button.Y, e.Button.Button == ButtonRight);
                    Screens.Button(false);
                    break;
                case EventMouseButtonUp when _menu.Active && e.Button.Button is ButtonLeft or ButtonRight:
                    Click((int)e.Button.X, (int)e.Button.Y);
                    break;
            }
            AfterInput();
        }
        return Title.Running;
    }

    /// <summary>A click at a screen point: through the stack's input records (a title button runs its action), or into the screen that is open over the title.</summary>
    public void Click(int x, int y)
    {
        if (_menu.Active)
        {
            _menu.Click(x, y, false);
            Status = _menu.Status;
        }
        else if (Screens.Active)
        {
            Screens.Click(x, y, false);
        }
        else
        {
            var input = _session.Input;
            input.Move(x, y);
            input.Button(ButtonLeft, true, x, y);
            input.Button(ButtonLeft, false, x, y);
            Run(6);
            Status = $"click ({x}, {y}): {(Started ? "the new game begins" : RosterOpen ? "roster" : Title.Running ? "title" : "exit")}";
        }
        AfterInput();
    }

    /// <summary>A key (an SDL key symbol): S, C, L and E are the original's accelerators of the four buttons; in the screens the screens' keys.</summary>
    public void Key(int symbol)
    {
        if (_menu.Active)
        {
            _menu.Key(symbol);
            Status = _menu.Status;
        }
        else if (Screens.Active)
        {
            Screens.Key(symbol);
        }
        else
        {
            var scancode = symbol switch
            {
                SdlKeyEscape => 41,
                SdlKeyReturn => 40,
                >= 'a' and <= 'z' => 4 + symbol - 'a',
                >= 'A' and <= 'Z' => 4 + symbol - 'A',
                _ => 0,
            };
            if (scancode != 0)
            {
                _session.Input.Key(scancode, 0, true);
                _session.Input.Key(scancode, 0, false);
                Run(6);
                Status = $"key {(char)symbol}";
            }
        }
        AfterInput();
    }

    /// <summary>Runs a title action as the player would choose it: start, create, load or exit (a driving aid).</summary>
    public void Choose(string action)
    {
        var id = action.ToLowerInvariant() switch { "start" => 2048, "create" => 2049, "load" => 2050, "exit" => 2051, _ => 0 };
        if (id == 0 || !Title.IsOpen)
        {
            Status = $"title action {action}: nothing to choose";
            return;
        }
        _game.Guard("title", () => Title.Callback(GuiMessage.ControlPressed(id)));
        Status = $"title {action}";
        AfterInput();
    }

    /// <summary>Steps the stack's loop a number of passes (until the title ends).</summary>
    public void Run(int passes)
    {
        for (var pass = 0; pass < passes && !Started && LoadedPath is null && Title.Running && !Overlay; pass++)
        {
            _session.Step();
        }
    }

    /// <summary>Settles the host after a message was delivered to a screen directly (a driving aid for replays): the statistics screen's end returns to the title.</summary>
    internal void Settle() => AfterInput();

    // the statistics screen's end at scene mode 0 returns to the title (not while the roster it opened is up: its leave reopens the statistics screen)
    private void AfterInput()
    {
        if (RosterOpen)
        {
            _screensWereOpen = true;
            return;
        }
        if (_screensWereOpen && !Screens.Active)
        {
            _screensWereOpen = false;
            if (_game.World.SceneMode == 0 && !Started && LoadedPath is null)
            {
                // orig: sub_7929B's (overlay 176) exit branches: with DS:0BC9 == 0 the title opens again (42A0:0020 with 0)
                // DIVERGENCE: the statistics callback's close clears the loop word DS:11DA (Title.Running), as the original's does; the main loop that goes on running the title is what sets
                // it again, which this host does here
                Title.Running = true;
                Title.Open(0);
            }
        }
        _screensWereOpen = Screens.Active;
    }
}
