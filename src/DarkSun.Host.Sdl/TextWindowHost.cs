using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The script text window in the SDL host: the game's own windows (WIND 3007 text, 3008 menu, 3500 input dialog) on the GUI session's stack (<see cref="GuiTextWindow"/>), with the original's controls
/// (the stack's poll and the windows' callbacks): shown text is dismissed by Esc, Enter, Space or a click on it and scrolls with the arrow keys, Page keys, Home, End and the arrow buttons; a menu is
/// chosen with 1-5 or a click, the Y and N keys answer the yes/no question, the arrow keys page a menu of more than five items (else scroll the text) and the menu's arrow buttons page; the input dialog is an edit
/// box that Esc, Enter or Space accepts. The host runs the stack's loop while a script waits and closing the window cancels the script. A hidden host answers by itself (dismisses, chooses
/// <see cref="HiddenAnswer"/> and types nothing), for snapshots.
/// </summary>
// orig: the wait loop sub_85E84 exe 0x7DDE4 (sub_35C75 then sub_35A17 while DS:11B2 is set), the choice wait sub_859A9 exe 0x7D909 and the input wait of sub_74975 exe 0x6B5E5 (until DS:11B4)
internal sealed class TextWindowHost : ITextWindowInput, IGuiTextWindowHost, IDisposable
{
    private const int PassMilliseconds = 10;
    private const uint FlashMilliseconds = 60;

    private readonly Func<Palette> _palette;
    private readonly Action<IndexedCanvas>? _background;
    private readonly bool _visible;
    private readonly GuiSession _gui;
    private readonly GuiTextWindow _windows;
    private bool _flashing;

    /// <summary>A host on a session of its own: the text over black, as the script viewer shows it.</summary>
    public TextWindowHost(TextWindowArt art, Palette palette, GuiSession gui, bool visible)
        : this(art, () => palette, gui, null, visible)
    {
    }

    /// <summary>
    /// A host on the GUI session's page: the windows draw over what <paramref name="background"/> draws onto the page (the world), the page is presented by the session through the VGA palette registers,
    /// and the caller's loop waits while a script has a window open, as the original's does.
    /// </summary>
    public TextWindowHost(TextWindowArt art, Func<Palette> palette, GuiSession gui, Action<IndexedCanvas>? background, bool visible)
    {
        _palette = palette;
        _background = background;
        _visible = visible;
        _gui = gui;
        _windows = new GuiTextWindow(gui.Stack, art, this);
        Window = new TextWindow(this);
        _windows.Attach(Window);
    }

    public TextWindow Window { get; }

    /// <summary>The windows on the stack.</summary>
    public GuiTextWindow Windows => _windows;

    /// <summary>The menu slot (0-based) a hidden window answers with; 0 is the first item.</summary>
    public int HiddenAnswer { get; set; }

    /// <summary>The screens a hidden window answered by itself, in order (a snapshot shows what a script put up).</summary>
    public List<uint[]> AnsweredScreens { get; } = [];

    /// <summary>
    /// The answers a hidden window takes instead of its own (dismiss, <see cref="HiddenAnswer"/>, an empty line): a replay's recorded inputs. The window is still put up on the stack and
    /// taken down again, so the product's windows are what the script's text goes through; no screen is kept.
    /// </summary>
    internal ITextWindowInput? Answers { get; set; }

    // orig: sub_84F23 command 2 with "END", then the wait of the print wrapper (sub_85E84) until the dismissal clears DS:11B2
    public void WaitForDismiss(TextWindow window)
    {
        Prepare();
        _windows.Show(window);
        if (!_visible)
        {
            if (Answers is { } answers)
            {
                // the replay's dismissal reaches the text window's own handler as the Enter key (the recording keeps that the text was dismissed, not
                // which of Esc, Enter, Space or a click did it; each ends the wait the same way), so the handler is what a replay checks
                answers.WaitForDismiss(window);
                _windows.TextMessage(GuiMessage.KeyPressed(BiosKey.Enter));
                if (_windows.Waiting)
                {
                    throw new InvalidOperationException("The text window's handler did not take the dismissal.");
                }
                return;
            }
            AnsweredScreens.Add(Capture());
            _windows.Dismiss();
            return;
        }
        _gui.UsePalette(_palette());
        while (_windows.Waiting)
        {
            Pass();
        }
    }

    // orig: sub_84F23 command 3, then the choice wait sub_859A9 (until DS:1F0A is set, then the item flashes and the wait ends)
    public int ChooseItem(TextWindow window)
    {
        Prepare();
        _windows.ShowMenu(window);
        if (!_visible)
        {
            if (Answers is { } answers)
            {
                var chosen = answers.ChooseItem(window);
                var slot = chosen - window.MenuTop - 1;
                if (slot is >= 0 and < TextWindow.VisibleItems)
                {
                    // orig: the choice wait sub_859A9 ends as for a click: the chosen item flashes three times (sub_284FD(1) after each state) before the wait ends; the screen
                    // witness of oracle/contracts/sweeps/scripts/cr16-gpl168-x2 (mode presents) shows the six frames of each choice
                    // the replay's choice reaches the menu window's own handler as a click on the item's button (the recording keeps the item, not
                    // whether a click or its key chose it)
                    _windows.MenuMessage(GuiMessage.ControlPressed(GuiTextWindow.FirstItem + slot));
                    if (_windows.Selected != slot)
                    {
                        throw new InvalidOperationException($"The menu window's handler did not take the choice of slot {slot}.");
                    }
                    return _windows.Finish();
                }
                _windows.Dismiss();
                return chosen;
            }
            AnsweredScreens.Add(Capture());
            _windows.Dismiss();
            return window.Choose(HiddenAnswer);
        }
        _gui.UsePalette(_palette());
        while (_windows.Selected < 0)
        {
            Pass();
        }
        _flashing = true;
        try
        {
            return _windows.Finish();
        }
        finally
        {
            _flashing = false;
        }
    }

    /// <summary>
    /// The input dialog: the edit box has the keyboard until escape, enter or space (the dialog's callback) accepts the line; the text window closes with the dialog. Closing the window cancels the script. A hidden host types nothing.
    /// </summary>
    // orig: sub_74975 exe 0x6B5E5 (DS:11B4 cleared, sub_84F23(4), the wait loop until the callback sets DS:11B4, sub_3D914 reads the box, sub_856F5 closes)
    // DIVERGENCE: an empty line for a hidden host (the original has no such mode)
    public byte[] ReadLine(TextWindow window)
    {
        Prepare();
        _windows.ShowDialog(window);
        if (!_visible)
        {
            if (Answers is { } answers)
            {
                return answers.ReadLine(window);
            }
            AnsweredScreens.Add(Capture());
            return [];
        }
        _gui.UsePalette(_palette());
        while (!_windows.DialogAccepted)
        {
            Pass();
        }
        return _windows.DialogLine();
    }

    // the screen the first window opens over is the world, drawn (the original's scene is on screen whenever a script runs) with the palette the world is shown with
    private void Prepare()
    {
        _gui.UsePalette(_palette());
        if (!_windows.Open)
        {
            RedrawBehind();
        }
    }

    /// <inheritdoc />
    public void TitleChanged(TextWindow window) => _windows.TitleChanged();

    /// <inheritdoc />
    public void PictureChanged(TextWindow window) => _windows.Picture(window.Picture);

    /// <inheritdoc />
    public void Closed(TextWindow window) => _windows.Close();

    /// <summary>The screen as 0xAARRGGBB words: the screen behind the windows, the open windows over it, shown through the palette registers.</summary>
    public uint[] Capture()
    {
        Compose();
        return (uint[])_gui.Capture().Clone();
    }

    /// <summary>Draws and shows the screen now.</summary>
    internal void Show() => Compose();

    // the world on a cleared page, the windows over it, presented
    private void Compose()
    {
        RedrawBehind();
        _windows.RedrawWindows();
        _gui.UsePalette(_palette());
        _gui.Present();
    }

    /// <summary>Whether the cursor is off the screen for now (taken off by a routine no display exchange has followed yet): the redraw then leaves it off; none: never.</summary>
    internal Func<bool>? CursorOff { get; set; }

    /// <inheritdoc />
    // orig: sub_7BA9D (replaced.csv: the host's per-frame redraw of the screen)
    public void RedrawBehind()
    {
        var cursor = _gui.Stack.Cursor;
        var cursorDrawn = cursor.DrawnKind != -1 && CursorOff?.Invoke() != true;
        if (cursorDrawn)
        {
            cursor.Erase();
        }
        var page = _gui.Stack.Screen;
        Array.Clear(page.Pixels);
        Array.Clear(page.Covered);
        // the pointer stays off the page while the frame is drawn: a window the interface shows again would draw it in the middle (saving the window's bare body under it), and the
        // contents drawn into the window afterwards (the look of a creature) would be covered by those stale pixels when it is drawn again below (play-test 2026-11-20)
        var (drawLocked, eraseLocked) = (cursor.DrawLocked, cursor.EraseLocked);
        cursor.DrawLocked = 1;
        cursor.EraseLocked = 1;
        try
        {
            _background?.Invoke(page);
        }
        finally
        {
            cursor.DrawLocked = drawLocked;
            cursor.EraseLocked = eraseLocked;
        }
        if (cursorDrawn)
        {
            cursor.Draw();
        }
    }

    /// <inheritdoc />
    // orig: sub_284FD(1) exe 0x1D8FD: the display exchange shows what the windows drew; the flashes of a choice wait a moment
    public void Refresh()
    {
        _gui.Stack.Cursor.RedrawPending = 1;
        _gui.Stack.Display.Present();
        _gui.UsePalette(_palette());
        _gui.Present();
        if (_flashing && _visible)
        {
            SDL_Delay(FlashMilliseconds);
        }
    }

    // one pass of the wait loop: the window's events into the stack's input queue, one message polled and dispatched, the page shown
    private void Pass()
    {
        if (!_gui.Pump() || _windows.CloseRequested)
        {
            throw new OperationCanceledException("The window was closed.");
        }
        _gui.Step();
        SDL_Delay(PassMilliseconds);
    }

    public void Dispose()
    {
    }
}
