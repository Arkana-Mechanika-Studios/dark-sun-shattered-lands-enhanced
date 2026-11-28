using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.Text;

namespace DarkSun.Presentation.Gui;

/// <summary>The edge the script text window needs of its host: the screen behind the windows and the display refresh.</summary>
public interface IGuiTextWindowHost
{
    /// <summary>The screen left of the windows is drawn again (the world), and what the windows covered with it.</summary>
    // orig: sub_7BA9D exe 0x72EAD (the redraw of the screen a window left, replaced.csv: the host's per-frame redraw)
    void RedrawBehind();

    /// <summary>The display is shown now, as the exchange sub_284FD(1) after a change; a window that waits for the player may also let time pass here.</summary>
    // orig: sub_284FD exe 0x1D8FD (replaced.csv: the host's present)
    void Refresh();
}

/// <summary>
/// The script text window on the GUI stack: the text window (WIND 3007) with its text box (EBOX 4002), portrait frame and scroll arrows, the menu window (WIND 3008) with its five item
/// buttons and paging arrows, and the input dialog (WIND 3500) with its edit box, each opened by the stack's window opener with the window callbacks and the paint hooks of the original's
/// overlay 185. The text, menu and dialog state is the <see cref="TextWindow"/> (<see cref="Show"/>, <see cref="ShowMenu"/> and <see cref="ShowDialog"/> are its commands 2, 3 and 4); the host
/// runs the stack's loop while <see cref="Waiting"/> (or until <see cref="Selected"/> / <see cref="DialogAccepted"/> is set), as the wait loop sub_85E84 does.
/// </summary>
// orig: the command routine sub_84F23 exe 0x7CE83 (overlay 185): command 1 sub_85F7F, command 2 ("END", "CLOSE" sub_856F5), command 3 (the menu) and command 4 (the string dialog); the callbacks
// sub_84CF0 exe 0x7CC50 (text window), sub_85A5A exe 0x7D9BA (menu window; the global handler while a menu waits), sub_857B7 exe 0x7D717 (string dialog; StringDialogCallback), the paint hooks sub_84CD0
// exe 0x7CC30 (the window picture before the controls: interface picture 0xF = BMP 3007 at the window), sub_85892 / sub_8589E exe 0x7D7FE (the menu: title and item labels, after the controls) and
// sub_86010 exe 0x7DF70 (the portrait, after the controls), the portrait routines sub_85EBA exe 0x7DE1A (load) and sub_85F7F exe 0x7DEDF (place and draw), the end of a wait sub_856C0 exe 0x7D620,
// the choice wait sub_859A9 exe 0x7D909 and the full close sub_856F5 exe 0x7D655; tests: GuiTextWindowTests
// DIVERGENCE: the scene suspension (sub_27B2A, sub_27CC9) is the world's (GameWorld.OpenDialog / CloseDialog, which DialogText calls around the text window); the display hold counter (sub_2853B,
// sub_284BD), the cached digits release (sub_8A106), the callback registration sub_79C49 of the end of a wait and the loop's sub_2D35F are not reproduced; the menu's flashes are
// the host's refresh, which a visible host holds for a moment (the original shows each state at once)
// orig: the flash is shown: the screen witness of oracle/contracts/sweeps/scripts/cr16-gpl168-x2 (mode presents) has, for each of the script's three menu choices, the
// pressed and released states alternating on the displayed page from one display exchange to the next (sub_859A9's sub_284FD(1) after each state), with no retrace wait between;
// the menu windows, before and after, are equal to the C#'s frames. A replayed answer runs Finish as a click does (TextWindowHost.ChooseItem), so the flashes are compared
public sealed partial class GuiTextWindow
{
    /// <summary>The text window's template.</summary>
    public const int TextTemplate = 3007;

    /// <summary>The menu window's template.</summary>
    public const int MenuTemplate = 3008;

    /// <summary>The input dialog's template.</summary>
    public const int DialogTemplate = 3500;

    /// <summary>The top of the menu window and the input dialog.</summary>
    public const int LowerTop = 140;

    /// <summary>The text box of the text window.</summary>
    public const int TextBox = 0xFA2;

    /// <summary>The scroll arrow buttons of the text window.</summary>
    public const int ScrollUp = 0x82D, ScrollDown = 0x82E;

    /// <summary>The paging arrow buttons of the menu window.</summary>
    public const int PageUp = 0x82F, PageDown = 0x830;

    /// <summary>The first of the menu window's item buttons (five of the ten the loop addresses exist).</summary>
    public const int FirstItem = 0x81C;

    /// <summary>The button over the text window's text.</summary>
    public const int TextButton = 0x300C;

    /// <summary>The picture of the interface table the windows' backdrop is (BMP 3007).</summary>
    public const int PanelPicture = 0xF;

    private const int PanelBitmap = 3007;
    private const int InputMode = 1;
    private const int GlyphBody = 0xFE;
    private const int MenuTitleX = 6;
    private const int MenuTitleY = 4;
    private const int ItemSlots = TextWindow.MaxItems;
    private const int LineStep = 1;
    private const int PageLines = TextWindow.VisibleLines;
    private const int Flashes = 3;
    private const int ButtonDrawMode = 2;
    private const int EditCapacity = 0x4F;

    // the key words of the text window's table (sub_84CF0) and of the menu window's (sub_85A5A)
    private const int WordN = 0x314E, WordLowerN = 0x316E, WordY = 0x1559, WordLowerY = 0x1579, KeyFive = 0x0635;

    private readonly GuiStack _stack;
    private readonly TextWindowArt _art;
    private readonly IGuiTextWindowHost _host;
    private readonly PieceBitmaps _panel;
    private TextWindow? _state;
    private GuiOpenWindow? _text;
    private GuiOpenWindow? _menu;
    private GuiOpenWindow? _dialog;
    private int _portrait;
    private GuiBitmap? _portraitBitmap;

    /// <summary>The text window over a stack.</summary>
    /// <param name="stack">the GUI stack</param>
    /// <param name="art">the portraits</param>
    /// <param name="host">the screen behind and the display refresh</param>
    public GuiTextWindow(GuiStack stack, TextWindowArt art, IGuiTextWindowHost host)
    {
        _stack = stack ?? throw new ArgumentNullException(nameof(stack));
        _art = art ?? throw new ArgumentNullException(nameof(art));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _panel = new PieceBitmaps(new PanelSource(stack));
        // the scene set-up has run when a script prints: DS:3C02 is the glyph body colour
        // orig: sub_60B90 (overlay 155): DS:3C02 = 0xFE
        stack.Text.CaptionInk = GlyphBody;
    }

    /// <summary>Whether a text, menu or dialog window waits for the player.</summary>
    // orig: the word DS:11B2 (set as a window opens, cleared by sub_856C0)
    public bool Waiting { get; private set; }

    /// <summary>The menu slot (0-based, within the shown page) the player chose, or -1.</summary>
    // orig: the byte DS:1F0A (0xFF: none)
    public int Selected { get; private set; } = -1;

    /// <summary>Whether the input dialog's line was accepted (escape, enter, space or the edit box).</summary>
    // orig: the word DS:11B4
    public bool DialogAccepted { get; private set; }

    /// <summary>Set when a window asked to close (the player closed the program's window).</summary>
    // orig: the word DS:11DA cleared by the callbacks' close message
    public bool CloseRequested { get; private set; }

    /// <summary>The text window, or null when it is not open.</summary>
    // orig: the dword 3E5F:0004 (DS:4E5F4)
    public GuiOpenWindow? TextWindowOpen => _text;

    /// <summary>The menu window, or null.</summary>
    // orig: DS:4E5F0
    public GuiOpenWindow? MenuWindowOpen => _menu;

    /// <summary>The input dialog's window, or null.</summary>
    // orig: DS:4E5F8
    public GuiOpenWindow? DialogWindowOpen => _dialog;

    /// <summary>Whether any of the windows is open.</summary>
    public bool Open => _text is not null || _menu is not null || _dialog is not null;

    /// <summary>The text window state the windows show.</summary>
    public TextWindow State => _state ?? throw new InvalidOperationException("The text window is not attached.");

    /// <summary>Gives the windows the state they show.</summary>
    public void Attach(TextWindow state) => _state = state ?? throw new ArgumentNullException(nameof(state));

    // ---------------------------------------------------------------- the commands

    /// <summary>
    /// "END": a menu window that has no items is closed (and the screen left redrawn); the text window opens when the gathered text is not empty and shows the text; the wait for the player begins
    /// (the text window's callback ends it); with nothing gathered the wait does not begin.
    /// </summary>
    // orig: sub_84F23 command 2 with "END" (exe 0x7CF98 on): the menu window freed when DS:5503 == 0, the text window opened (the wait word DS:11B2 and DS:573D set), the text put into the box, the
    // arrow states, the window shown; with an empty buffer DS:11B2 is cleared
    public void Show(TextWindow state)
    {
        Attach(state);
        CloseEmptyMenu(state);
        Waiting = HasText(state);
        TextPart(state, portrait: true);
        Tail();
    }

    /// <summary>
    /// A menu: the text window shows what was gathered (when something was), the menu window opens at the first page with its title and items, and the wait for a choice begins.
    /// </summary>
    // orig: sub_84F23 command 3 (exe 0x7D375): DS:11B2 and DS:573D set, the first line after it is a title again (DS:1F0D), the text window as above, DS:1F0A = 0xFF and the first item DS:5502 = 0, the menu
    // window WIND 3008 at (0, 140) with the callback sub_85A5A when it is not open, the arrows 0x830 (enabled when there are more than five items) and 0x82F (disabled), the global handler, the paint hooks and the show
    public void ShowMenu(TextWindow state)
    {
        Attach(state);
        Waiting = true;
        Selected = -1;
        TextPart(state, portrait: false);
        if (_menu is null)
        {
            _stack.SetInputMode(InputMode);
            _menu = OpenWindow(MenuTemplate, 0, LowerTop, MenuMessage);
        }
        if (_menu is { } menu)
        {
            ButtonState(menu, PageDown, state.Items.Count > TextWindow.VisibleItems ? GuiButtonState.Enable : GuiButtonState.Disable);
            ButtonState(menu, PageUp, GuiButtonState.Disable);
            _stack.Dispatcher.SetGlobalHandler(MenuMessage);
            GuiWindowCallbacks.SetAfterControlsCallback(menu, _ => MenuPaint());
            GuiWindowCallbacks.SetBeforeControlsCallback(menu, PanelPaint);
            ShowWindow(menu);
        }
        Tail();
    }

    /// <summary>The input dialog: the text window as for "END" (when something was gathered), then the dialog window with an empty box that has the keyboard, and the wait for the line.</summary>
    // orig: sub_84F23 command 4 (called by sub_74975 with DS:11B4 cleared): the END path, then the dialog WIND 3500 at (0, 140) with the callback sub_857B7 when it is not open, the paint hooks, the global
    // handler, the portrait, the box 0x1194 emptied and given the keyboard (sub_3D896, sub_3D874), the window shown, and the callback sub_857B7 given to the text window too
    public void ShowDialog(TextWindow state)
    {
        Attach(state);
        DialogAccepted = false;
        CloseEmptyMenu(state);
        TextPart(state, portrait: true);
        Waiting = true;
        var callback = DialogMessage();
        if (_dialog is null)
        {
            _stack.SetInputMode(InputMode);
            _dialog = OpenWindow(DialogTemplate, 0, LowerTop, callback);
            if (_dialog is { } opened)
            {
                GuiWindowCallbacks.SetBeforeControlsCallback(opened, PanelPaint);
                _stack.Dispatcher.SetGlobalHandler(callback);
                DrawPortrait(_portrait);
                GuiWindowCallbacks.SetAfterControlsCallback(opened, _ => PortraitPaint());
            }
        }
        if (_dialog is { } dialog)
        {
            _stack.Manager.SetEditText(dialog, StringDialogCallback.EditControl, []);
            _stack.Manager.FocusEdit(dialog, StringDialogCallback.EditControl);
            ShowWindow(dialog);
            if (_text is not null)
            {
                GuiWindowCallbacks.SetMessageCallback(_text, callback);
            }
        }
        Tail();
    }

    /// <summary>The line the dialog's box holds (at most 79 characters).</summary>
    // orig: sub_74975: sub_3D914(DS:4E5F8, 0x1194, buffer, 0x4F)
    public byte[] DialogLine()
    {
        var buffer = new byte[EditCapacity + 1];
        if (_dialog is not null)
        {
            _stack.Manager.GetEditText(_dialog, StringDialogCallback.EditControl, buffer, EditCapacity);
        }
        var end = Array.IndexOf(buffer, (byte)0);
        return buffer[..(end < 0 ? EditCapacity : end)];
    }

    /// <summary>The portrait number of command 1 (0: the empty frame): it is loaded and, with the text window open, drawn at once.</summary>
    // orig: sub_84F23 command 1: sub_85F7F(picture)
    public void Picture(int picture) => DrawPortrait(picture);

    /// <summary>The menu's title changed: the menu window, when it is open, is shown again.</summary>
    // orig: sub_84F23 command 0 with DS:1F0D set: sub_364D8(DS:4E5F0) when the window exists
    public void TitleChanged()
    {
        if (_menu is { } menu)
        {
            ShowWindow(menu);
        }
    }

    /// <summary>A menu item chosen (clicked, or its key): the wait for the choice ends with the item flashing three times, and the answer is its number from 1.</summary>
    /// <returns>the item's number from 1</returns>
    // orig: sub_859A9 exe 0x7D909: once DS:1F0A is set, the item's button gets the states 4 and 5 three times with a refresh after each, then sub_856C0 (the wait ends), DS:5503 = 0 and the answer is
    // DS:1F0A + DS:5502 + 1
    public int Finish()
    {
        if (Selected < 0 || _menu is not { } menu)
        {
            return 0;
        }
        var state = State;
        for (var flash = 0; flash < Flashes; flash++)
        {
            ButtonState(menu, FirstItem + Selected, GuiButtonState.Press);
            _host.Refresh();
            ButtonState(menu, FirstItem + Selected, GuiButtonState.Release);
            _host.Refresh();
        }
        Dismiss();
        var chosen = Selected + state.MenuTop + 1;
        Selected = -1;
        return chosen;
    }

    /// <summary>Chooses the item in <paramref name="slot"/> without a click or key (the hidden host answers by itself); <see cref="Finish"/> then ends the wait with it.</summary>
    public void Answer(int slot)
    {
        Selected = slot;
    }

    /// <summary>Everything closes: the three windows, the gathered text, the portrait bitmap; the world's screen is drawn again.</summary>
    // orig: sub_856F5 exe 0x7D655: sub_856C0, DS:1F0D = 1, the windows freed (sub_6BC8F(window, 0)) and cleared, the portrait freed, sub_27CC9 (the world's), sub_39A8E (the display refresh)
    public void Close()
    {
        Dismiss();
        foreach (var window in new[] { _dialog, _menu, _text })
        {
            if (window is not null)
            {
                _stack.Manager.CloseWindow(window);
            }
        }
        (_dialog, _menu, _text) = (null, null, null);
        _portraitBitmap = null;
        Selected = -1;
        _stack.Dispatcher.SetGlobalHandler(null);
        _host.RedrawBehind();
        _stack.Manager.RefreshDisplay();
        _host.Refresh();
    }

    /// <summary>The windows are drawn again over the screen behind them (the host composes the frame).</summary>
    public void RedrawWindows()
    {
        if (Open)
        {
            WithoutCursor(() => _stack.Manager.RedrawWindows());
        }
    }

    // ---------------------------------------------------------------- the parts of the command routine

    private static bool HasText(TextWindow state) => state.Buffer.Count > 0;

    // an "END" or a dialog with the menu window open and no items: the menu window is freed and the screen left redrawn
    // orig: sub_84F23 exe 0x7D003: DS:5503 == 0 and DS:4E5F0 != 0: sub_6BC8F, the pointer cleared, sub_7BA9D, DS:573D = 1
    private void CloseEmptyMenu(TextWindow state)
    {
        if (state.Items.Count != 0 || _menu is not { } menu)
        {
            return;
        }
        _stack.Manager.CloseWindow(menu);
        _menu = null;
        _host.RedrawBehind();
        WithoutCursor(() => _stack.Manager.RedrawWindows());
    }

    // the window opener chooses the wait cursor (sub_6C103(0x1177A)) and shows the window
    private GuiOpenWindow? OpenWindow(int template, int x, int y, Func<GuiMessage, int> callback)
    {
        GuiOpenWindow? opened = null;
        WithoutCursor(() => opened = _stack.Opener.Open(template, x, y, callback));
        return opened;
    }

    // sub_364D8 (the window shows)
    private void ShowWindow(GuiOpenWindow window) => WithoutCursor(() => _stack.Manager.ShowWindow(window));

    // The software cursor is taken off the page while windows are drawn and drawn again after them. The original draws its windows on the work page and shows them by flipping pages, so its cursor
    // never lies under what a window's paint hook draws; on the stack's one page the show's own erase comes after the paint hook (sub_84CD0 draws under the cursor), and would put back the old pixels.
    // DIVERGENCE: the cursor is erased and drawn once around the drawing instead of inside it (GuiStack.WithoutCursor)
    private void WithoutCursor(Action draw) => _stack.WithoutCursor(draw);

    // the tail every command shares: the display shown and the arrow cursor chosen again (the window opener chose the wait cursor)
    // orig: sub_84F23 exe 0x7D5E5: with DS:11B2 or DS:573D set sub_284FD(1); sub_6C103(0x11771) (the arrow, ICON 0x1771)
    private void Tail()
    {
        _host.Refresh();
        _stack.CursorImages.Select(GuiCursorResource.Default, 1);
    }

    // the text window: opened when it is not and there is text, then the text put into the box and the arrows set
    // orig: sub_84F23 exe 0x7D05F..0x7D1F7 (the same block in the "END" path and in command 3: the hooks are set in the order of each)
    private void TextPart(TextWindow state, bool portrait)
    {
        if (_text is null && HasText(state))
        {
            _stack.SetInputMode(InputMode);
            _text = OpenWindow(TextTemplate, 0, 0, TextMessage);
            if (_text is { } opened)
            {
                if (portrait)
                {
                    GuiWindowCallbacks.SetBeforeControlsCallback(opened, PanelPaint);
                    _stack.Dispatcher.SetIdleCallback(null);
                    DrawPortrait(_portrait);
                    GuiWindowCallbacks.SetAfterControlsCallback(opened, _ => PortraitPaint());
                }
                else
                {
                    _stack.Dispatcher.SetIdleCallback(null);
                    GuiWindowCallbacks.SetAfterControlsCallback(opened, _ => PortraitPaint());
                    GuiWindowCallbacks.SetBeforeControlsCallback(opened, PanelPaint);
                }
            }
        }
        if (_text is not { } text || !HasText(state))
        {
            return;
        }
        Waiting = true;
        _stack.Dispatcher.SetGlobalHandler(TextMessage);
        _stack.Manager.SetEditText(text, TextBox, [.. state.Buffer]);
        if (text.FindEbox(TextBox, _stack.Errors) is { } box)
        {
            box.VisibleRange(out _, out var last);
            ArrowStates(text, box, last);
        }
        ShowWindow(text);
        if (_dialog is not null)
        {
            var callback = DialogMessage();
            if (GuiWindowCallbacks.SetMessageCallback(text, callback) != 0)
            {
                _stack.Errors.Message = "text window callback";
            }
            _stack.Dispatcher.SetGlobalHandler(callback);
        }
    }

    // the scroll arrows: the up arrow is disabled at the first line, the down arrow when the last recorded line is within the visible range
    // orig: sub_84CF0 / sub_85A5A / sub_84F23: state(0x82D) = selected line == 0 ? 1 : 0; state(0x82E) = line count - 1 > last visible ? 0 : 1
    private void ArrowStates(GuiOpenWindow window, GuiEbox box, int last)
    {
        ButtonState(window, ScrollUp, box.SelectedLine == 0 ? GuiButtonState.Disable : GuiButtonState.Enable);
        ButtonState(window, ScrollDown, (ushort)(box.LineHeights.Count - 1) > (ushort)last ? GuiButtonState.Enable : GuiButtonState.Disable);
    }

    /// <summary>The wait ends: the player dismissed the text (the hidden host dismisses by itself).</summary>
    // orig: sub_856C0 exe 0x7D620 (the gathered text DS:58C95 freed by the caller's buffer clear, DS:11B2 = 0, sub_79C49)
    public void Dismiss()
    {
        Waiting = false;
    }

    // ---------------------------------------------------------------- the text window's callback

    /// <summary>The text window's message callback and global handler: the close request, the scroll arrows and keys, and the dismissal.</summary>
    // orig: sub_84CF0 exe 0x7CC50: the event 1 (sub_856C0, DS:11DA = 0, answer -1); the event 2 with the control 0x82D / 0x82E (five lines up / down) or 0x300C (dismiss when there is no menu window); the event 6 with
    // the key words 0x011B / 0x1C0D / 0x3920 (dismiss when there is no menu window), 0x4800 / 0x5000 (a line up / down), 0x4900 / 0x5100 (five lines), 0x4700 (home), 0x4F00 (end); every other message
    // and the end of each: sub_29325 (the input flushed) and the answer 0
    public int TextMessage(GuiMessage message)
    {
        switch (message.Event)
        {
            case GuiEvent.Close:
                Dismiss();
                CloseRequested = true;
                return -1;
            case GuiEvent.Control:
                _stack.SetInputMode(InputMode);
                if (_text is not { } text)
                {
                    break;
                }
                var box = text.FindEbox(TextBox, _stack.Errors);
                switch (message.ControlId)
                {
                    case ScrollUp when box is not null:
                        ScrollTextUp(text, box, PageLines);
                        break;
                    case ScrollDown when box is not null:
                        ScrollTextDown(text, box, PageLines);
                        break;
                    case TextButton when _menu is null:
                        Dismiss();
                        break;
                }
                break;
            case GuiEvent.Key:
                Key(message.KeyWord);
                break;
        }
        _stack.Input.FlushInput();
        return 0;
    }

    private void Key(int word)
    {
        if (_text is not { } text || text.FindEbox(TextBox, _stack.Errors) is not { } box)
        {
            return;
        }
        box.VisibleRange(out var first, out var last);
        switch (word)
        {
            case BiosKey.Escape or BiosKey.Enter or BiosKey.Space:
                if (_menu is null)
                {
                    Dismiss();
                }
                break;
            case BiosKey.PageDown:
                ScrollTextDown(text, box, PageLines);
                break;
            case BiosKey.Down:
                ScrollTextDown(text, box, LineStep);
                break;
            case BiosKey.PageUp:
                ScrollTextUp(text, box, PageLines);
                break;
            case BiosKey.Up:
                ScrollTextUp(text, box, LineStep);
                break;
            case BiosKey.Home:
                // C: the arrow states are set from the range read before the scroll (the original's jump skips the second read)
                Scroll(box, first);
                ArrowStates(text, box, last);
                _host.Refresh();
                break;
            case BiosKey.End:
                Scroll(box, last - (box.LineHeights.Count - 1));
                ArrowStates(text, box, last);
                _host.Refresh();
                break;
        }
    }

    // loc_84DF8 / loc_84DFB: the lines scroll back one by one, then the range is read again and the arrows set
    private void ScrollTextUp(GuiOpenWindow window, GuiEbox box, int lines)
    {
        for (var line = 0; line < lines; line++)
        {
            Scroll(box, 1);
        }
        TextArrows(window, box);
    }

    // loc_84E2F / loc_84E32: the range is read and, when the line count is above the last visible line, the lines scroll forward
    private void ScrollTextDown(GuiOpenWindow window, GuiEbox box, int lines)
    {
        box.VisibleRange(out _, out var last);
        if ((ushort)box.LineHeights.Count > (ushort)last)
        {
            Scroll(box, -lines);
        }
        TextArrows(window, box);
    }

    private void TextArrows(GuiOpenWindow window, GuiEbox box)
    {
        box.VisibleRange(out _, out var last);
        ArrowStates(window, box, last);
        _host.Refresh();
    }

    // sub_3D774 exe 0x32B74: the selected line less the count, within the lines, and the box drawn
    private void Scroll(GuiEbox box, int count) => box.ScrollBack(count, _stack.Services.Draw, _stack.Highlight, _stack.Cursor.Page, _stack.Errors);

    // the interface table of the windows' backdrop: only the picture 0xF, BMP 3007
    private sealed class PanelSource(GuiStack stack) : IPieceBitmapSource
    {
        public IPieceBitmap? Read(int index) => index == PanelPicture ? stack.Inventory.Resources.ReadBitmap(PanelBitmap, false) : null;
    }
}
