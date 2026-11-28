using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The message window: a small window with the message frame and one line of text that the game puts up over the scene (a refusal, a notice, a power's result) and keeps until the
/// player presses a key or clicks, or its countdown of idle passes has run out. A message that comes while another is up waits for that one to go.
/// </summary>
/// <param name="world">the world whose scene the window suspends, whose interface bitmaps, description line and party presentation it is drawn with</param>
/// <param name="services">what the opener works through (the window opener, the canvas, the input queue, the dispatcher and the display)</param>
/// <param name="popups">the popup windows: the message window cell, its countdown and its callback and closer</param>
/// <param name="poll">the GUI's message poll the window runs on (a modal source of the host)</param>
// orig: sub_5FCAE exe 0x5536E (overlay 154, far 41B4:0025; read from the disassembly: the wait for an open message, the suspended-scene cell 37BB:0008, the window sub_6BCD2(0x2905, 0x5A0042,
// 41B4:004D), the frame bitmap 0xE, the description line 0x2C06 written twice, the countdown DS:4938 = 0x2710, the poll sub_35C75 and the callback sub_5FF5B until the countdown is 0, the
// close sub_5FE89); its callback and closer are PopupWindows.MessageCallback and PopupWindows.CloseMessage; tests: MessageWindowTests
// DIVERGENCE: the hold counter bookkeeping sub_2853B, the display release sub_284BD(1) and the locks are the host's (Hold and Release); the calls sub_52759 (the saved window callbacks) and
// sub_115E5 (a test of the free memory against 0x6D0 that closes the earlier message) and sub_2932F are not made; the registration of the window's idle callback sub_52754 / sub_35742
// is the dispatcher's idle callback
public sealed class MessageWindow(GameWorld world, ScreenOpenServices services, PopupWindows popups, GuiPollMessage poll)
{
    /// <summary>The window template, its place and the interface bitmap of its frame (those of the busy line).</summary>
    public const int Template = BusyLine.Template;

    /// <summary>The countdown of idle passes the window starts with.</summary>
    // orig: DS:4938 = 0x2710 (10000)
    public const short CountdownStart = 0x2710;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly ScreenOpenServices _services = services ?? throw new ArgumentNullException(nameof(services));
    private readonly PopupWindows _popups = popups ?? throw new ArgumentNullException(nameof(popups));
    private readonly GuiPollMessage _poll = poll ?? throw new ArgumentNullException(nameof(poll));

    /// <summary>Holds the display while the window is made (sub_2853B); none by default.</summary>
    public Action? Hold { get; set; }

    /// <summary>Lets the display go once the window is drawn (sub_284BD with 1); none by default.</summary>
    public Action? Release { get; set; }

    /// <summary>
    /// Puts the message up and returns when it is gone. A message window that is up is waited out first (polled and given its callback until its countdown is 0); the scene is
    /// suspended unless it is (the window then resumes it when it closes); the window is opened, its frame drawn, the line written and the countdown set; then the window is polled and
    /// given each message until the countdown is 0, and closed.
    /// </summary>
    /// <param name="text">the message</param>
    // orig: sub_5FCAE (text): DS:47BBA (the earlier window) other than 0: sub_35C75 (window, message) and, when it answers 0 and the window is still there, sub_5FF5B (message) until
    // DS:4938 is 0; DS:4936 = 0; the scene mode (sub_28184) other than 2: 37BB:0008 = 1 and sub_27B2A; sub_2853B; sub_29325; sub_5214E (sub_6BCD2, 0x2905, 0x5A0042, the callback) into
    // DS:47BBA; sub_527CC (sub_7BC93, 0xE, the window's x and y, 0); sub_284FD(1); sub_284BD(1); no window ends it (sub_2932F); the cursor sub_52171 (0x11771); the line 0x2C06 written with
    // the empty text and with the text (sub_5277C); DS:4938 = 0x2710; the idle callback; sub_2932F; the poll loop as above until DS:4938 is 0; sub_5FE89; sub_2932F
    // DIVERGENCE: the countdown runs down with the idle messages the host's poll returns (a host that waits for input returns none: the window then stays until a key or a click)
    public void Show(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (_popups.Message is { } earlier)
        {
            Run(earlier);
        }
        _popups.HoldCountdown = 0;
        if (_world.SceneMode != ScreenOpening.SceneSuspended)
        {
            _popups.MessageSuspendedScene = 1;
            _world.SuspendScene();
        }
        Hold?.Invoke();
        _services.Input.FlushInput();
        var window = _services.OpenWindow(Template, BusyLine.X, BusyLine.Y, _popups.MessageCallback);
        _popups.Message = window;
        if (window is null)
        {
            Release?.Invoke();
            return;
        }
        _world.PartyPresentation.DrawInterfaceBitmap(BusyLine.FrameBitmap, window.X, window.Y, 0);
        _services.Display.Present();
        Release?.Invoke();
        _services.SelectCursor(ScreenOpening.DefaultCursor, 1);
        var canvas = _services.Canvas(window);
        _world.HudText.DrawDescription(canvas, HudText.DescriptionControl, string.Empty);
        _world.HudText.DrawDescription(canvas, HudText.DescriptionControl, text);
        _popups.Countdown = CountdownStart;
        _services.Dispatcher.SetIdleCallback(_popups.MessageCallback);
        Run(window);
        _popups.CloseMessage();
    }

    // the poll loop: each message the poll finds goes to the window's callback while the window is there, until the countdown is 0
    private void Run(GuiOpenWindow window)
    {
        do
        {
            var answer = _poll(_popups.Message ?? window, out var message);
            if (answer == 0 && _popups.Message is not null)
            {
                _popups.MessageCallback(message);
            }
        }
        while (_popups.Countdown != 0);
    }
}
