using DarkSun.Core.Frontend;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>What the button menu works through.</summary>
/// <param name="World">the world, whose scene the popup suspends</param>
/// <param name="Popups">the popup windows of overlay 154: the popup window, the message window and the party screen window, and the taking down of the popup</param>
/// <param name="Menu">the words and the callback of the menu's answer</param>
/// <param name="Gui">the GUI manager, which shows and activates the window</param>
/// <param name="Services">the GUI's shared services (the draw services, the error state, the display)</param>
/// <param name="Dispatcher">the GUI dispatcher, whose idle callback the menu takes away</param>
/// <param name="Input">the input queue, emptied when the menu opens</param>
/// <param name="Source">the message source of the modal wait</param>
/// <param name="Templates">the window templates</param>
/// <param name="Place">builds a window at a position (<c>WindowOpener.Place</c>)</param>
/// <param name="SelectCursor">chooses the cursor image: the resource and its kind (<c>CursorSelector.Select</c>)</param>
/// <param name="Presentation">what draws the popup's backdrop</param>
/// <param name="SetInputMode">sets the input mode, which names the colours the interface paints with (InterfaceModes.Apply in the presentation layer)</param>
/// <param name="FreeMemory">the free memory the original asks for, in bytes; the host has plenty by default</param>
/// <param name="Fatal">the host's fatal-error exit, called with the message number; the default throws</param>
public sealed record ButtonMenuServices(GameWorld World, PopupWindows Popups, PopupButtonMenu Menu, GuiManager Gui, GuiManagerServices Services, GuiDispatcher Dispatcher,
    InputQueue Input, IGuiMessageSource Source, IWindowTemplates Templates, Func<GuiOpenWindow?, int, int, int> Place, Action<int, int> SelectCursor,
    IPartyPresentation Presentation, Action<int> SetInputMode, Func<uint>? FreeMemory = null, Action<int>? Fatal = null);

/// <summary>
/// The generic button menu popup: a title and up to three labelled buttons and a cancel button in a window of their own, run to the player's answer.
/// </summary>
// orig: overlay 154: sub_5F861 exe 0x54F21 (Run, symbolic assembly read against the disassembly) and sub_5F6F0 exe 0x54DB0 (OpenPopup, matched C); the callbacks are sub_5FB98
// (PopupButtonMenu.Callback) and sub_5F6D0 (PopupCallbacks.DrawBackdrop); tests: ButtonMenuTests
public sealed class ButtonMenu(ButtonMenuServices services)
{
    /// <summary>The cancel button's control.</summary>
    public const int CancelControl = PopupButtonMenu.CancelControl;

    /// <summary>The title text's control.</summary>
    // orig: the constant 0x36B4 of sub_5F861
    public const int TitleControl = 0x36B4;

    /// <summary>The template of the larger popup window and of the smaller one.</summary>
    // orig: sub_5F6F0: 0x36B0, or 0x36B1 when less than 0x2D20 bytes are free
    public const int LargeWindow = 0x36B0;
    public const int SmallWindow = 0x36B1;

    /// <summary>The first answer button's control in the larger window and in the smaller one.</summary>
    public const int LargeButtons = PopupButtonMenu.FirstLargeButton;
    public const int SmallButtons = PopupButtonMenu.FirstSmallButton;

    /// <summary>The longest title: a longer one is cut to this many characters.</summary>
    // orig: sub_5F861: strlen above 0x14 stores a zero at +0x14
    public const int TitleLimit = 0x14;

    /// <summary>The cursor resource of the default cursor (the high word 1 of 0x11771 names the ICON kind).</summary>
    public const int DefaultCursor = GuiCursorResource.Default;

    private const int LowMemory = 0x840;
    private const int SmallWindowMemory = 0x2D20;
    private const int NoRoomMessage = 0x3D4;
    private const int Buttons = 3;
    private const int InputModeText = 4;
    private const int InputModePopup = 5;

    private readonly ButtonMenuServices _services = services ?? throw new ArgumentNullException(nameof(services));

    /// <summary>The popup's position: the left edge.</summary>
    // orig: word DS:4941
    public short X { get; set; }

    /// <summary>The popup's position: the top edge.</summary>
    // orig: word DS:493F
    public short Y { get; set; }

    /// <summary>
    /// Runs a button menu. The message window is taken away, the popup opens, the buttons are labelled (a missing or empty label dims and empties its button; the first character
    /// of each is its hotkey), the window is shown with its backdrop and the player's answer is waited for; the pressed button shows its pressed look, the popup is taken down and the
    /// party screen window behind it drawn again.
    /// </summary>
    /// <param name="x">the left edge of the popup</param>
    /// <param name="y">the top edge of the popup</param>
    /// <param name="title">the title, cut to twenty characters</param>
    /// <param name="cancel">nonzero to allow the cancel button and Escape</param>
    /// <param name="labels">up to three button labels; missing ones are empty</param>
    /// <returns>the answer: 1 to 3 for a button, 0 for cancel, or the failure of showing the window</returns>
    // orig: sub_5F861 exe 0x54F21 asm: the title cut (the caller's buffer), the position into DS:4941 / DS:493F, the input flush (sub_29325), the message window closed when there is one
    // (sub_5FE89), sub_5F6F0, the default cursor sub_6C103(0x11771), the idle callback taken away (sub_35742(0)), DS:493A = 0 for a cancel that is allowed else 1 and the cancel button's
    // state set to it, the hotkeys DS:493C..493E from the first characters, the three buttons, the title button emptied, the backdrop callback sub_36C07(41B4:0061), the input mode 5, the
    // show (sub_364D8) and, when it answered 0, the activation (sub_36C65), the mode 4 and the title written, the mode 5, the present, the draw hook swapped (sub_79C69 / sub_79C49,
    // replaced), the modal loop (sub_35B4C, then the menu callback sub_5FB98 for an answer of 0) until DS:4943 is not -1, the pressed look (state 4 then 5, each presented) of the answer's
    // button or of the cancel button, the hook given back, the popup taken down (sub_5F7F8) and the party screen window shown again and presented
    // C: the answer cell is not reset: the loop polls once before it looks at it, so a poll that ends without a message the menu callback sees leaves the last answer in place
    // C: the answer is a word; the button of an answer is the first button plus the answer minus one; the cancel button is 0x2844 and its pressed look is state 4 / 5 of
    // 0x2844 + the answer (0)
    // DIVERGENCE: the title is cut in a copy, not in the caller's buffer. The draw hook swap (sub_79C69 / sub_79C49), the hold counter (ds_clear_pair_and_increment_0bb8), the release
    // (sub_284BD) and the redraw of the screen left (sub_7BA9D) are the host's (replaced.csv). A null first label pointer reads address 0 in the original; here it has no hotkey
    public int Run(int x, int y, string title, int cancel, params string?[] labels)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (title.Length > TitleLimit)
        {
            title = title[..TitleLimit];
        }
        X = (short)x;
        Y = (short)y;
        _services.Input.FlushInput();
        if (_services.Popups.Message is not null)
        {
            _services.Popups.CloseMessage();
        }
        var first = OpenPopup() == SmallWindow ? SmallButtons : LargeButtons;
        _services.SelectCursor(DefaultCursor, 1);
        _services.Dispatcher.SetIdleCallback(null);
        _services.Menu.CancelRefused = cancel == 0;
        var popup = _services.Popups.Popup;
        popup?.Controls.SetState(CancelControl, _services.Menu.CancelRefused ? GuiButtonState.Disable : GuiButtonState.Enable);
        var services = _services.Services;
        for (var button = 0; button < Buttons; button++)
        {
            var label = button < labels.Length ? labels[button] : null;
            _services.Menu.Hotkeys[button] = label is { Length: > 0 } ? (byte)label[0] : (byte)0;
            if (string.IsNullOrEmpty(label))
            {
                popup?.Controls.SetState(first + button, GuiButtonState.Disable);
                Label(popup, first + button, string.Empty);
            }
            else
            {
                popup?.Controls.SetState(first + button, GuiButtonState.Enable);
                Label(popup, first + button, label);
            }
        }
        Label(popup, TitleControl, string.Empty);
        GuiWindowCallbacks.SetBeforeControlsCallback(popup, window => PopupCallbacks.DrawBackdrop(_services.Presentation, window.X, window.Y));
        _services.SetInputMode(InputModePopup);
        var shown = _services.Gui.ShowWindow(popup);
        if (shown == 0)
        {
            shown = _services.Gui.ActivateWindow(popup);
        }
        _services.SetInputMode(InputModeText);
        Label(popup, TitleControl, title);
        _services.SetInputMode(InputModePopup);
        services.Display.Present();
        do
        {
            if (GuiModal.Run(_services.Source, popup?.MessageCallback, out var message) == 0)
            {
                _services.Menu.Callback(message);
            }
        }
        while (_services.Menu.Answer == PopupButtonMenu.Pending);
        var answer = _services.Menu.Answer;
        var pressed = answer != 0 ? first + answer - 1 : CancelControl + answer;
        popup?.Controls.SetState(pressed, GuiButtonState.Press);
        services.Display.Present();
        popup?.Controls.SetState(pressed, GuiButtonState.Release);
        services.Display.Present();
        _services.Popups.ClosePopup();
        if (_services.Popups.ActiveScreenWindow is { } screen)
        {
            _services.Gui.ShowWindow(screen);
            services.Display.Present();
        }
        return shown != 0 ? shown : answer;
    }

    /// <summary>
    /// Opens the popup's window: the scene is suspended (unless it already is), the window of the larger kind is read (the smaller one when memory is short) and built at the
    /// popup's position, the cancel button is set to its state 0 and the three answer buttons are emptied and dimmed.
    /// </summary>
    /// <returns>the template used: <see cref="LargeWindow"/> or <see cref="SmallWindow"/></returns>
    // orig: sub_5F6F0 exe 0x54DB0 matched: DS:0BC9 other than 2 sets 37BB:0004 and suspends the scene (sub_27B2A); less than 0x840 bytes free (sub_115E5) or a missing template or a failed
    // placement (sub_6BC5D at DS:4941 / DS:493F) goes to the fatal exit 0x3D4; less than 0x2D20 free uses the template 0x36B1 and the buttons from 0x36B5; the cancel button gets the state 0,
    // each answer button an empty label and the state 1
    // DIVERGENCE: the memory (sub_115E5) is the host's (replaced.csv); its default is plenty, so the low-memory branches only run when the services say so. An empty label stands for the
    // null text pointer the original passes, which copies from address 0
    public int OpenPopup()
    {
        var window = LargeWindow;
        var first = LargeButtons;
        if (_services.World.SceneMode != 2)
        {
            _services.Popups.PopupSuspendedScene = 1;
            _services.World.SuspendScene();
        }
        var free = _services.FreeMemory?.Invoke() ?? uint.MaxValue;
        if (free >= LowMemory)
        {
            if (free < SmallWindowMemory)
            {
                window = SmallWindow;
                first = SmallButtons;
            }
            _services.Popups.Popup = _services.Templates.Read(window);
            if (_services.Popups.Popup is { } popup && _services.Place(popup, X, Y) == 0)
            {
                popup.Controls.SetState(CancelControl, GuiButtonState.Enable);
                for (var button = 0; button < Buttons; button++)
                {
                    Label(popup, first + button, string.Empty);
                    popup.Controls.SetState(first + button, GuiButtonState.Disable);
                }
                return window;
            }
        }
        (_services.Fatal ?? (message => throw new ScriptFatalException($"Fatal error, message 0x{message:X}: the popup could not be opened.")))(NoRoomMessage);
        return window;
    }

    private void Label(GuiOpenWindow? window, int control, string text)
    {
        var services = _services.Services;
        window?.SetButtonLabel(control, text, services.Draw, services.Interaction.Target as GuiControlRecord, services.Errors);
    }
}
