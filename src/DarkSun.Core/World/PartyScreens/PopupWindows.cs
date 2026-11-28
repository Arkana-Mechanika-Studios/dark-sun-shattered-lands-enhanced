using DarkSun.Core.Frontend;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The popup windows of overlay 154 as far as their taking down goes: the button menu's popup, the message window with its countdown and the game menu. They share the overlay's cells
/// (the windows, the flags that say a popup suspended the scene, the countdown) and the way out of a popup that did: refresh the display, resume the scene and exchange the display.
/// </summary>
/// <param name="world">the world whose scene a popup suspends and whose details window and frame set the game menu gives up</param>
/// <param name="gui">the GUI manager that closes and shows the windows</param>
/// <param name="dispatcher">the GUI dispatcher whose idle callback the message window takes away</param>
/// <param name="display">the display the exchange is made on</param>
/// <param name="setInputMode">sets the input mode, which names the colours the interface paints with (InterfaceModes.Apply in the presentation layer)</param>
// orig: overlay 154: sub_5F7F8 exe 0x54EB8 (popup teardown), sub_5FE89 exe 0x55549 (message window close), sub_5FF5B exe 0x5561B (its callback) and sub_607D8 exe 0x55E98
// (game menu close), all matched C; the cells are in the overlay's data segment 37BB (the popup window 37BB:0000, the flags 37BB:0004, 0006 and 0008) and the data segment (DS:4936,
// DS:4938, DS:11A4); tests: PopupWindowsTests
public sealed class PopupWindows(GameWorld world, GuiManager gui, GuiDispatcher dispatcher, IGuiDisplay display, Action<int> setInputMode)
{
    /// <summary>The input mode a popup's taking down puts back: the one of the scene (4).</summary>
    // orig: the argument of sub_29D26 in sub_5F7F8
    public const int SceneInputMode = 4;

    // the flag cells hold 1 when the popup that opened them suspended the scene
    private const short SuspendedScene = 1;

    // the key words below this one are the keys the message window holds on to; the mask drops the bit that tells a modifier
    private const ushort HoldKeyLimit = 9;
    private const ushort ModifierMask = 0xF7FF;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly GuiManager _gui = gui ?? throw new ArgumentNullException(nameof(gui));
    private readonly GuiDispatcher _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
    private readonly IGuiDisplay _display = display ?? throw new ArgumentNullException(nameof(display));
    private readonly Action<int> _setInputMode = setInputMode ?? throw new ArgumentNullException(nameof(setInputMode));

    /// <summary>The button menu's popup window, or null.</summary>
    // orig: the far pointer 37BB:0000 (state_37BB_0000_dword_9111f7)
    public GuiOpenWindow? Popup { get; set; }

    /// <summary>Whether the popup suspended the scene when it opened (1), so that taking it down resumes it.</summary>
    // orig: the word 37BB:0004
    public short PopupSuspendedScene { get; set; }

    /// <summary>The game menu's window, or null.</summary>
    // orig: the far pointer DS:16F550 (mechanic_item_16f550)
    public GuiOpenWindow? GameMenu { get; set; }

    /// <summary>Whether the game menu suspended the scene when it opened (1).</summary>
    // orig: the word 37BB:0006
    public short GameMenuSuspendedScene { get; set; }

    /// <summary>The message window, or null.</summary>
    // orig: the far pointer mechanic_item_a84898 of the overlay's data
    public GuiOpenWindow? Message { get; set; }

    /// <summary>Whether the message window suspended the scene when it opened (1).</summary>
    // orig: the word 37BB:0008
    public short MessageSuspendedScene { get; set; }

    /// <summary>The window of the party screen that is up, which the message window draws again when it goes; the game menu is this window while it is up.</summary>
    // orig: the far pointer DS:11A4 (state_4356_11A4_dwo_N_e4c11f)
    // DUPLICATE: ScreenWindow models the same window by its controls only (its record is not typed as a GUI window), so the two are not the same object here
    public GuiOpenWindow? ActiveScreenWindow { get; set; }

    /// <summary>Whether the message window holds its countdown (1): a key that is not a character was pressed and the countdown stops running down.</summary>
    // orig: the word DS:4936 (state_4356_4936_wor_N_f5a476)
    // UNCERTAIN: the name; read from the callback, which sets it for a key word below 9 and tests it before it counts down
    public short HoldCountdown { get; set; }

    /// <summary>The message window's countdown (0x2710 when it opens): it counts down once for each message that is not a key, and the window closes at 0.</summary>
    // orig: the word DS:4938 (state_4356_4938_wor_N_af882b), set to 0x2710 by the opener sub_5FCAE
    public short Countdown { get; set; }

    /// <summary>
    /// Takes the button menu's popup down: the input mode of the scene comes back, the window is closed and forgotten, and a popup that suspended the scene leaves it again.
    /// </summary>
    // orig: sub_5F7F8 exe 0x54EB8 matched: sub_29D26(4), sub_368F1(37BB:0000), the cell cleared, and when 37BB:0004 is 1 the scene is left (the shared tail), then 37BB:0004 = 0
    // C: the close of the window is made even when there is none (the close answers -1 for no window); its answer is dropped
    public void ClosePopup()
    {
        _setInputMode(SceneInputMode);
        _gui.CloseWindow(Popup);
        Popup = null;
        if (PopupSuspendedScene == SuspendedScene)
        {
            LeaveScene();
        }
        PopupSuspendedScene = 0;
    }

    /// <summary>
    /// Closes the message window: the countdown and its hold are cleared, the idle callback is taken away, the window is closed and forgotten, a window that suspended the scene
    /// leaves it, and the party screen window that is up is drawn again. Nothing happens when there is no message window.
    /// </summary>
    // orig: sub_5FE89 exe 0x55549 matched: ds_clear_pair_and_increment_0bb8, DS:4936 = DS:4938 = 0, sub_79C49(37BB:0012), sub_35742(0) (the idle callback), sub_368F1 of the window,
    // the cell cleared; when 37BB:0008 is 1 the shared tail; when DS:11A4 is set: ds_clear_pair_and_increment_0bb8, sub_7BA9D when the scene mode is 2, sub_364D8 (the show) of it and
    // sub_284FD(1); then 37BB:0008 = 0
    // DIVERGENCE: the hold counter bookkeeping (ds_clear_pair_and_increment_0bb8, replaced.csv: the host's present), the restore of the window callbacks sub_79C49 (direct C# callback
    // dispatch, replaced.csv) and the redraw of the screen the popup left sub_7BA9D (the host's per-frame redraw, replaced.csv) are the host's and are not made
    public void CloseMessage()
    {
        if (Message is null)
        {
            return;
        }
        HoldCountdown = 0;
        Countdown = 0;
        _dispatcher.SetIdleCallback(null);
        _gui.CloseWindow(Message);
        Message = null;
        if (MessageSuspendedScene == SuspendedScene)
        {
            LeaveScene();
        }
        if (ActiveScreenWindow is not null)
        {
            _gui.ShowWindow(ActiveScreenWindow);
            _display.Present();
        }
        MessageSuspendedScene = 0;
    }

    /// <summary>
    /// The message window's callback. A close request closes it. A key word below 9 holds the countdown; any other key, or a click, ends the countdown and closes the window, except a
    /// key whose word is below 9 once its modifier bit is dropped, which counts the countdown down once. Any other message counts the countdown down unless it is held, and closes the
    /// window when it has run out.
    /// </summary>
    /// <param name="message">the GUI message: the event in word 0 and the BIOS key in word 6</param>
    /// <returns>-1 when the window was closed, else 0</returns>
    // orig: sub_5FF5B exe 0x5561B matched (message by value): event 1 closes (sub_5FE89) and answers -1; event 6: a key word (unsigned) below 9 sets DS:4936 and answers 0, otherwise
    // DS:4936 is cleared and a key whose word masked with 0xF7FF is below 9 jumps to the countdown, any other key falls into event 2; event 2: DS:4938 = 0, close, -1; any other event: a
    // countdown of 0 closes with -1, otherwise it counts down by one unless DS:4936 is set
    // C: the key word is unsigned; the countdown is a 16-bit word, and a key that jumps to the countdown counts it down without looking at the hold (or at 0: it wraps to 0xFFFF)
    public int MessageCallback(GuiMessage message)
    {
        switch (message.Event)
        {
            case GuiEvent.Close:
                CloseMessage();
                return -1;
            case GuiEvent.Key:
                var key = (ushort)message.KeyWord;
                if (key < HoldKeyLimit)
                {
                    HoldCountdown = 1;
                    return 0;
                }
                HoldCountdown = 0;
                if ((key & ModifierMask) < HoldKeyLimit)
                {
                    Countdown--;
                    return 0;
                }
                return CloseOnInput();
            case GuiEvent.Control:
                return CloseOnInput();
            default:
                if (Countdown == 0)
                {
                    CloseMessage();
                    return -1;
                }
                if (HoldCountdown == 0)
                {
                    Countdown--;
                }
                return 0;
        }
    }

    /// <summary>
    /// Closes the game menu: the item details window is closed when it is open, the frame set is given up, the menu's window is closed and forgotten (as the party screen window too),
    /// and a menu that suspended the scene leaves it. Without a game menu window only the details are closed.
    /// </summary>
    // orig: sub_607D8 exe 0x55E98 matched: sub_92316 when 40DF:0000 is set, then nothing more without the window DS:16F550; the frame set 3931:002F freed (sub_3FB3C) and cleared when set;
    // sub_368F1 of the window; DS:11A4 = DS:16F550 = 0; when 37BB:0006 is 1 the shared tail; then 37BB:0006 = 0
    // DIVERGENCE: the memory of the frame set is the runtime's (replaced.csv sub_3FB3C), so it is only forgotten; sub_7BA9D is the host's redraw (replaced.csv)
    public void CloseGameMenu()
    {
        if (_world.ItemUse.DetailsOpen)
        {
            _world.ItemUse.CloseDetails();
        }
        if (GameMenu is null)
        {
            return;
        }
        _world.ScreenWindow.Frames = null;
        _gui.CloseWindow(GameMenu);
        ActiveScreenWindow = GameMenu = null;
        if (GameMenuSuspendedScene == SuspendedScene)
        {
            LeaveScene();
        }
        GameMenuSuspendedScene = 0;
    }

    // a click or a key that is a character ends the countdown and closes the message window (the label of the original's event 2)
    private int CloseOnInput()
    {
        Countdown = 0;
        CloseMessage();
        return -1;
    }

    // the tail the three closers share: sub_7BA9D when the scene mode is 2 (the host's redraw), sub_39A8E (the display refreshed), sub_27CC9 (the scene resumed) and sub_284FD(1)
    private void LeaveScene()
    {
        _gui.RefreshDisplay();
        _world.ResumeScene();
        _display.Present();
    }
}
