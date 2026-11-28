using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The one-shot busy line: a small window with the message frame and one line of text ([SavingGame], [LoadingGame], a region message), drawn once and taken down at once. It waits for
/// nothing.
/// </summary>
/// <param name="world">the world whose interface bitmaps, description line and party presentation the line is drawn with</param>
/// <param name="services">what the opener works through (the window opener, the canvas, the GUI manager and the display)</param>
/// <param name="popups">the popup windows, whose message callback the window is given</param>
// orig: sub_60B17 exe 0x561D7 (matched C, overlay 154, far 41B4:0020); tests: BusyLineTests
public sealed class BusyLine(GameWorld world, ScreenOpenServices services, PopupWindows popups)
{
    /// <summary>The window template of the line.</summary>
    // orig: the first argument of sub_6BCD2 in sub_60B17
    public const int Template = 0x2905;

    /// <summary>The window's left edge and top edge.</summary>
    public const int X = 0x42;

    /// <summary>See <see cref="X"/>.</summary>
    public const int Y = 0x5A;

    /// <summary>The interface bitmap the window's frame is (the message window's, as the message popup draws it).</summary>
    public const int FrameBitmap = 0xE;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly ScreenOpenServices _services = services ?? throw new ArgumentNullException(nameof(services));
    private readonly PopupWindows _popups = popups ?? throw new ArgumentNullException(nameof(popups));

    /// <summary>
    /// Shows a line: the window is opened at its place with the message window's callback, the frame bitmap is drawn at the window's corner, the description control is cleared and
    /// then written with the text, the display is presented once and the window is closed.
    /// </summary>
    /// <param name="text">the line</param>
    // orig: sub_60B17 exe 0x561D7 matched: v4 = sub_6BCD2(0x2905, 0x5A0042, 41B4:004D); sub_7BC93(0xE, 0x42, 0x5A, 0); sub_7914D(v4, 0x2C06, "") and again with the text; sub_284FD(1);
    // sub_368F1(v4)
    // C: the first write is the empty text, which the description line draws only when the sum of the last text drawn was not 0
    // UNCERTAIN: that the callback 41B4:004D is the message window's (sub_5FF5B exe 0x5561B, read from the stub table of the overlay) and so is PopupWindows.MessageCallback
    // DIVERGENCE: after the window opener's fatal exit returned (it ends the program in the original) nothing more is drawn
    public void Show(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var window = _services.OpenWindow(Template, X, Y, _popups.MessageCallback);
        if (window is null)
        {
            return;
        }
        _world.PartyPresentation.DrawInterfaceBitmap(FrameBitmap, X, Y, 0);
        var canvas = _services.Canvas(window);
        _world.HudText.DrawDescription(canvas, HudText.DescriptionControl, string.Empty);
        _world.HudText.DrawDescription(canvas, HudText.DescriptionControl, text);
        _services.Display.Present();
        _services.Gui.CloseWindow(window);
    }
}
