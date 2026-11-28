using System.Buffers.Binary;
using System.Text;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using DarkSun.Persistence;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using DarkSun.Presentation.Gui.Interface.Screens;
using static DarkSun.Host.Sdl.SdlNative;
using DarkSun.Core.Text;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The load and save selector in the SDL host: it opens over a running game (save and load) or over the title (load) as the game's own window WIND 3009 on the GUI stack
/// (<see cref="GuiStack"/>): the window is built by the window opener, its backdrop is drawn by the dialog's paint callback (<see cref="SaveDialogPaint"/>), its slot, confirm and cancel
/// buttons and its caption box (<c>GuiEbox</c>, <c>GuiEboxHighlight</c>) are the stack's controls, and the mouse and the keys reach the window callback (<see cref="SaveMenu.Callback(GuiMessage)"/>)
/// as the input queue's records through the stack's poll. The selector's rules are the Core's <see cref="SaveMenu"/>; the files are the rewrite's own save folder
/// (<see cref="DefaultFolder"/>), never the installed game's. A game that was chosen is reported to the host (<see cref="LoadRequested"/>).
/// </summary>
// orig: the selector window WIND 3009 (resource 0xBC1) of sub_7CE1D exe 0x7452D, its backdrop callback sub_7CDFD (SaveDialogPaint) and its callback sub_7D1BA exe 0x748CA
// DIVERGENCE: the old SDL windows still hand this class the SDL events as key symbols and window points (Key, Click, Move) and draw the result into their own canvas (Draw copies the
// dialog's rectangle of the stack's page); the dialog itself is drawn by the stack. A window that runs the stack's own loop passes the stack (the second constructor) and reads its page.
// The load selector's confirm button keeps the template's label (the original's texts 0x178E / 0x178F come from the message table, which the host does not read). [SavingGame] and
// [LoadingGame] are the status line only; [GameSaved] and the failure go to the message window (ISaveMenuServices.Message). The caption box has the keyboard only after a slot was clicked, as in
// the original (the old window typed into it at once)
internal sealed class SaveMenuWindow : ISaveMenuScreen, ISaveMenuServices
{
    /// <summary>The window template.</summary>
    public const int Template = 3009;

    // the picture 0x11 of the interface table (the dialog's backdrop): the table's word DS:1A5B[0x11] of the player's DSUN.EXE is the BMP resource 3009
    private const int BackdropBitmap = 3009;

    // orig: sub_7CE1D: the input mode sub_29D26(4), the window at the long 0xA0000 (x 0, y 10), the icons 0x178E and 0x178F of the load selector, the arrow cursor 0x1771 at the end
    private const int InputMode = GuiRosterScreen.InputMode;
    private const int WindowX = GuiRosterScreen.WindowX;
    private const int WindowY = GuiRosterScreen.WindowY;
    private const int LoadIcon = 0x178E;
    // the BIOS key words of the callback's key table and the caption box's backspace

    private readonly GuiStack _stack;
    private readonly SaveDialogPaint _paint;
    private GuiOpenWindow? _window;
    private SaveMenu? _menu;
    private GameSession? _suspended;
    private (int Left, int Top, int Width, int Height) _frame;
    private SdlInput? _pointer;
    private Func<GuiMessage, int>? _previousGlobal;
    private bool _routing;

    /// <summary>The selector over the game's GUI art, on a GUI stack of its own.</summary>
    /// <param name="art">the game's GUI art (its RESOURCE.GFF is the stack's)</param>
    /// <param name="saveFolder">the rewrite's save folder</param>
    /// <param name="pathPrefix">the text the selector puts before a file name</param>
    public SaveMenuWindow(GuiArt art, string saveFolder, string pathPrefix = "")
        : this(GuiStack.Create(new GuiGameResources((art ?? throw new ArgumentNullException(nameof(art))).Resource), new GuiStackOptions(Fatal: Fatal)), saveFolder, pathPrefix)
    {
    }

    /// <summary>The selector on a GUI stack that another part of the host runs.</summary>
    /// <param name="stack">the stack (its input queue takes the selector's input, its page shows the dialog)</param>
    /// <param name="saveFolder">the rewrite's save folder</param>
    /// <param name="pathPrefix">the text the selector puts before a file name</param>
    public SaveMenuWindow(GuiStack stack, string saveFolder, string pathPrefix = "")
    {
        _stack = stack ?? throw new ArgumentNullException(nameof(stack));
        Slots = new SaveSlots(saveFolder);
        PathPrefix = pathPrefix;
        _paint = new SaveDialogPaint(new PieceBitmaps(new Backdrop(stack)));
    }

    /// <summary>The save folder: DSUN_SAVES when set, else the project lead's local application data.</summary>
    public static string DefaultFolder() =>
        Environment.GetEnvironmentVariable("DSUN_SAVES") is { Length: > 0 } set ? set
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DarkSunRewrite", "saves");

    /// <summary>The slot files.</summary>
    public SaveSlots Slots { get; }

    /// <summary>The path text the selector puts before a file name.</summary>
    public string PathPrefix { get; }

    /// <summary>The selector is open: it takes the input and is drawn.</summary>
    public bool Active => _menu?.IsOpen == true;

    /// <summary>The selector rules of the open (or last) selector.</summary>
    public SaveMenu? Menu => _menu;

    /// <summary>The stack the dialog is a window of.</summary>
    public GuiStack Stack => _stack;

    /// <summary>The dialog's window on the stack, or null when it is closed.</summary>
    public GuiOpenWindow? Window => _window;

    /// <summary>A game was chosen to load: the path of its file in the save folder. The host makes it the running game.</summary>
    public Action<string>? LoadRequested { get; set; }

    /// <summary>The selector was left (true after a confirmed save or load).</summary>
    public Action<bool>? Finished { get; set; }

    /// <summary>The "game stopped" word the quit menu's save sets before the selector opens: a confirmed save then ends the program.</summary>
    // orig: word_58A5E (DS:54FE), set by sub_79E43's quit menu (0x7173A) and the command bar's menus (0x6177D), tested by the callback after the save (0x74D33)
    // BUG (changed): the original never clears the word, so after a cancelled "save and quit" its next ordinary save would also end the program;
    // here a cancelled selector clears it
    public bool Stopped { get; set; }

    /// <summary>What the last input did.</summary>
    public string Status { get; private set; } = "";

    /// <summary>Opens the selector over a running game (or over the title with no session: loading only).</summary>
    /// <returns>false when it cannot open (saving needs a game)</returns>
    // orig: sub_7CE1D exe 0x7452D: the window is built (WIND 3009 centred, the callback sub_7D1BA, the backdrop callback sub_7CDFD), the rules fill the buttons and the box, the window is shown
    public bool Open(GameSession? session, bool load)
    {
        if (!load && session is null)
        {
            Status = "there is no game to save";
            return false;
        }
        CloseWindow();
        // orig: the selector's window opens over a suspended scene (sub_27B2A: DS:0BC9 = 2); the callback's tail resumes it (sub_27CC9, ISaveMenuServices.Left)
        // DIVERGENCE: the load selector does not suspend (the loaded game replaces the scene), as before
        _suspended = !load && session is not null ? session : null;
        _suspended?.World.SuspendScene();
        var disk = new SaveMenuDisk(Slots, session?.World, session?.World.Regions.Banks as RegionBanks, (_, path) =>
        {
            LoadRequested?.Invoke(path);
            return true;
        }, PathPrefix, session is null ? null : Path.Combine(session.Folder, "CHARSAVE.GFF"));
        var template = _stack.Resources.Read(Template);
        if (template is null)
        {
            Status = "the game has no window 3009";
            return false;
        }
        _menu = new SaveMenu(disk, this, this);
        _stack.SetInputMode(InputMode);
        _frame = (WindowX, WindowY, template.Body.Width, template.Body.Height);
        if (_stack.Opener.Place(template, _frame.Left, _frame.Top) != 0 || GuiWindowCallbacks.SetMessageCallback(template, Callback) != 0)
        {
            Status = "the window could not be built";
            return false;
        }
        _window = template;
        RouteKeys();
        GuiWindowCallbacks.SetBeforeControlsCallback(template, window => _paint.Paint(window.X, window.Y));
        if (load)
        {
            // the load selector's confirm and cancel buttons take the pictures 0x178E and 0x178F
            _window.SetButtonIcon(0x808, LoadIcon, _stack.Resources, _stack.Services.Draw, null, _stack.Errors);
            _window.SetButtonIcon(SaveMenu.ConfirmControl, LoadIcon + 1, _stack.Resources, _stack.Services.Draw, null, _stack.Errors);
        }
        _menu.Open(load);
        _stack.CursorImages.Select(GuiCursorResource.Default, 1);
        Status = load ? "load: pick a game" : "save: pick a slot and type a caption";
        return true;
    }

    /// <summary>The mouse moved to a screen point.</summary>
    public void Move(int x, int y)
    {
        Pointer.Move(x, y);
        GuiInputPump.Run(_stack);
    }

    /// <summary>A click at a screen point: the driver records of a press and a release, run through the stack's poll.</summary>
    public void Click(int x, int y, bool right)
    {
        if (!Active)
        {
            return;
        }
        var button = right ? ButtonRight : ButtonLeft;
        Pointer.Move(x, y);
        Pointer.Button(button, true, x, y);
        Pointer.Button(button, false, x, y);
        GuiInputPump.Run(_stack);
    }

    /// <summary>A key while the selector is open (an SDL key symbol): its BIOS key word goes to the queue, the poll hands it to the caption box that has the keyboard or to the callback.</summary>
    public void Key(int symbol)
    {
        if (!Active || SdlInput.KeyWordOf(symbol) is not { } word)
        {
            return;
        }
        Pointer.KeyWord(word);
        GuiInputPump.Run(_stack);
    }

    private SdlInput Pointer => _pointer ??= new SdlInput(_stack.Input);

    // the BIOS key word of an SDL key symbol under a US layout (the character screens and the tests ask through this window too)
    internal static ushort? Word(int symbol) => SdlInput.KeyWordOf(symbol);


    /// <summary>Draws the selector into a canvas: the dialog's rectangle of the stack's page, without the stack's software cursor.</summary>
    public void Draw(IndexedCanvas canvas)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        if (_window is null)
        {
            return;
        }
        _stack.Cursor.EraseIfPagesAgree();
        var page = _stack.Screen;
        var (left, top, width, height) = _frame;
        for (var y = top; y < top + height && y < canvas.Height; y++)
        {
            for (var x = left; x < left + width && x < canvas.Width; x++)
            {
                canvas.Pixels[y * canvas.Width + x] = page.Pixels[y * page.Width + x];
                canvas.Covered[y * canvas.Width + x] = true;
            }
        }
        _stack.Cursor.DrawIfPagesAgree();
    }

    // ---- the window's callback and the selector's screen

    // orig: sub_7D1BA exe 0x748CA is the window's callback; the rules answer it
    private int Callback(GuiMessage message)
    {
        if (_menu is null)
        {
            return 0;
        }
        if (message[0] == 2)
        {
            Status = $"click: control {message[1]}";
        }
        return _menu.Callback(message);
    }

    // a key that no shortcut of the window takes is a kind 6 message that the dispatcher gives to the global handler; while the dialog is open that handler hands it to the dialog's callback
    // (the game's own global handler is the scene's, which is not on this stack)
    // DIVERGENCE: the original reaches sub_7D1BA's key table (Escape, Enter, Up, Down) through the scene's handler
    private void RouteKeys()
    {
        if (_routing)
        {
            return;
        }
        _routing = true;
        _previousGlobal = _stack.Dispatcher.GlobalHandler;
        _stack.Dispatcher.SetGlobalHandler(message => message[0] == 6 && Active ? Callback(message) : _previousGlobal?.Invoke(message) ?? 0);
    }

    private void CloseWindow()
    {
        if (_routing)
        {
            _routing = false;
            _stack.Dispatcher.SetGlobalHandler(_previousGlobal);
        }
        if (_window is { } window)
        {
            _window = null;
            _stack.Manager.CloseWindow(window);
        }
    }

    void ISaveMenuScreen.Opened(bool load)
    {
        // orig: sub_364D8 (GuiManager.ShowWindow): the backdrop callback, the frame, the controls; then the display exchange
        if (_window is { } window)
        {
            _stack.Manager.ShowWindow(window);
            _stack.KeyTarget.Window = window;
            _stack.Display.Present();
        }
    }

    // orig: sub_6BC8F(window, 1)
    void ISaveMenuScreen.Closed() => CloseWindow();

    // orig: sub_3A8EA exe 0x2FCEA: the state is set, and a shown window draws the button again
    void ISaveMenuScreen.ControlState(int control, int state)
    {
        if (_window is not { } window || window.Controls.SetState(control, state) != 0)
        {
            return;
        }
        _stack.RedrawShownButton(window, control);
    }

    // orig: sub_3A9CA exe 0x2FDCA
    void ISaveMenuScreen.SlotText(int slot, string caption) =>
        _window?.SetButtonLabel(SaveMenu.FirstSlotControl + slot, caption, _stack.Services.Draw, _stack.Interaction.Target as GuiControlRecord, _stack.Errors);

    // orig: sub_3D896 exe 0x32C96
    void ISaveMenuScreen.SetEditText(string text)
    {
        if (_window is { } window)
        {
            _stack.Manager.SetEditText(window, SaveMenu.CaptionField, Encoding.Latin1.GetBytes(text));
        }
    }

    // orig: sub_3D914 exe 0x32D14 (at most 0x2C characters)
    string ISaveMenuScreen.GetEditText()
    {
        if (_window is not { } window)
        {
            return "";
        }
        var buffer = new byte[SaveMenu.CaptionLimit + 1];
        if (_stack.Manager.GetEditText(window, SaveMenu.CaptionField, buffer, SaveMenu.CaptionLimit) != 0)
        {
            return "";
        }
        var end = Array.IndexOf(buffer, (byte)0);
        return Encoding.Latin1.GetString(buffer, 0, end < 0 ? buffer.Length : end);
    }

    // orig: sub_3D874 exe 0x32C74
    void ISaveMenuScreen.FocusEdit()
    {
        if (_window is { } window)
        {
            _stack.Manager.FocusEdit(window, SaveMenu.CaptionField);
        }
    }

    // orig: sub_284FD exe 0x1D8FD (1)
    void ISaveMenuScreen.Refresh() => _stack.Display.Present();

    // orig: sub_70F38 exe 0x67948 (15 retraces: the cancel button's flash)
    void ISaveMenuServices.Delay(int ticks) => _stack.Delay(ticks);

    // orig: sub_7CF7B: [SavingGame] on the busy line (sub_60B17), then [GameSaved] or the failure in the message window (sub_5FCAE); sub_7D09B: [LoadingGame] on the busy line
    // DIVERGENCE: the busy line's texts are the status line only
    void ISaveMenuServices.Message(SaveMenuMessage message)
    {
        Status = message switch
        {
            SaveMenuMessage.Saving => "Saving game",
            SaveMenuMessage.Saved => "Game saved",
            SaveMenuMessage.SaveFailed => OriginalText.Get(OriginalMessage.SaveFailed),
            _ => "Loading game",
        };
        if (message is SaveMenuMessage.Saved or SaveMenuMessage.SaveFailed && _suspended is { } session)
        {
            session.World.CombatHost.Message(OriginalText.Get(message == SaveMenuMessage.Saved ? OriginalMessage.GameSaved : OriginalMessage.SaveFailed));
        }
    }

    // orig: sub_7D09B: the preferences record read after the loaded game (PREF/100) sets the difficulty, the animation mode and the sound settings
    void ISaveMenuServices.RestorePreferences(ReadOnlySpan<byte> frame)
    {
        if (_suspended is { } session)
        {
            DarkSun.Core.World.SavedPreferences.Apply(session.World, frame, session.Sound?.Settings);
        }
    }

    // orig: sub_7CF7B: the record a save writes into CHARSAVE.GFF after the game (PREF/100) holds the difficulty, the sound settings and the animation mode
    byte[]? ISaveMenuServices.Preferences() =>
        _suspended is { } session ? DarkSun.Core.World.SavedPreferences.Build(session.World, session.Sound?.Settings) : null;

    // orig: DS:11DA = 0 after a save that stopped the game (exe 0x74D3A): the main loop ends
    bool ISaveMenuServices.Stopped => Stopped;

    void ISaveMenuServices.EndProgram()
    {
        if (_suspended is { } session)
        {
            session.World.Screens.Dialog = false;
        }
        Finished?.Invoke(true);
    }

    // orig: the callback's tail: sub_27CC9 (the scene resumes), then sub_293EF(1, selected member) after a confirmed save (as the headless host's selector services do)
    void ISaveMenuServices.Left(bool confirmed)
    {
        if (!confirmed)
        {
            Stopped = false;
        }
        if (_suspended is { } session)
        {
            _suspended = null;
            session.World.ResumeScene();
            if (confirmed)
            {
                session.World.Engine.View.CenterOn(session.World.Registers.SelectedActor, 1);
            }
        }
        Finished?.Invoke(confirmed);
    }

    private static void Fatal(int message) => throw new InvalidOperationException($"The save window's GUI failed (message 0x{message:X}).");

    // the interface table of the dialog's paint: only the picture 0x11, the backdrop BMP
    private sealed class Backdrop(GuiStack stack) : IPieceBitmapSource
    {
        public IPieceBitmap? Read(int index) => index == SaveDialogPaint.Backdrop ? stack.Inventory.Resources.ReadBitmap(BackdropBitmap, false) : null;
    }
}
