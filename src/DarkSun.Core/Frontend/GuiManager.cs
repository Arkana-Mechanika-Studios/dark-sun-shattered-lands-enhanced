using System.Text;

namespace DarkSun.Core.Frontend;

/// <summary>What the GUI manager works through: the window list, the shared interaction cells, the clip state, the drawing services and the host's display.</summary>
/// <param name="Windows">the open windows and the active one</param>
/// <param name="KeyTarget">the window of the last matched shortcut (DS:B1B224)</param>
/// <param name="Interaction">what is under the pointer, the open menu, the GUI flag word</param>
/// <param name="ClipState">the saved drawing state, the menus' region and the desktop region</param>
/// <param name="Clips">the pass that works out what each window shows</param>
/// <param name="Draw">the drawing context, cursor, colours and shape and text drawing</param>
/// <param name="Cursor">the software cursor with its page and mouse cells</param>
/// <param name="Pointer">the pointer selection state of the widget layer</param>
/// <param name="Highlight">the highlight state of the text box that has the keyboard</param>
/// <param name="Surfaces">the surface table operations (the window's saved surface is freed through it)</param>
/// <param name="Font">the active font's measures (the text boxes are laid out with it)</param>
/// <param name="Errors">the GUI error state</param>
/// <param name="Display">the display exchange</param>
/// <param name="ScreenRight">the right edge of the screen (DS:D2A1F5)</param>
public sealed record GuiManagerServices(
    GuiWindowList Windows,
    GuiKeyTarget KeyTarget,
    GuiInteraction Interaction,
    GuiClipState ClipState,
    GuiWindowClips Clips,
    GuiDrawServices Draw,
    IGuiMouseCursor Cursor,
    GuiPointerState Pointer,
    GuiEboxHighlight Highlight,
    IGuiSurfaceOps Surfaces,
    IGuiFontMetrics Font,
    GuiErrorState Errors,
    IGuiDisplay Display,
    int ScreenRight);

/// <summary>
/// The routines that show, redraw, activate and close the GUI's windows, open and close their menus, and find what is under the pointer. They call one another (a window show opens its
/// menus, a menu close repaints the windows below), so they live in one type over the shared services.
/// </summary>
// orig: the window routines of segment 25EC (sub_364D8 show, sub_368F1 close, sub_36C65 activate, sub_36E4A deactivate, sub_36B46 repaint, sub_36F13 redraw chain), the menu routines of
// segment 2705 (sub_37059 .. sub_383EF) and the pointer routines of segment 28D1 (sub_392A9 .. sub_39E62, and the mouse event sub_38D14)
public sealed partial class GuiManager(GuiManagerServices services)
{
    private const ushort ShownStateMask = 0xFFE0;
    private const ushort ShownState = GuiControls.ShownWindowState;

    /// <summary>Whether the window manager corrects the original's faults (<see cref="GameplayMode.Fixed"/>; see <see cref="OriginalFixes"/>).</summary>
    // C: the host sets it from the game's mode; Classic by default
    public GameplayMode Mode { get => ModeSource?.Invoke() ?? _mode; set => _mode = value; }

    /// <summary>Where <see cref="Mode"/> comes from when set: the running game's mode (the host sets it); otherwise the value set last.</summary>
    public Func<GameplayMode>? ModeSource { get; set; }

    private GameplayMode _mode;

    private GuiManagerServices Services { get; } = services ?? throw new ArgumentNullException(nameof(services));

    private GuiDrawServices Draw => Services.Draw;

    private GuiInteraction Interaction => Services.Interaction;

    private IReadOnlyList<GuiOpenWindow> WindowList => Services.Windows.Windows;

    // the control under the pointer as a button record, for the button draw's hover test
    private GuiControlRecord? ControlUnderPointer => Interaction.Target as GuiControlRecord;

    /// <summary>
    /// The record a window's control list holds for a record found through a stale reference (the records are replaced when they change, while the original's pointers stay valid):
    /// the same tag and id in the window the record belongs to, or the record itself.
    /// </summary>
    private static GuiControlRecord Live(GuiControlRecord control) =>
        control.Callback is GuiOpenWindow window && window.Controls.Find(control.Tag, control.Id) is { } live ? live : control;

    // the control a window entry names: the live record for BUTN and AFPM entries, the box or the menu for the others
    private static GuiControlRecord? ControlOf(GuiOpenWindow window, GuiWindowEntry entry) => window.Controls.Find(entry.Tag, (int)entry.Id);

    /// <summary>
    /// Whether two references name the same object of the GUI. The original compares far pointers to records that live as long as the window; the control records here are replaced when
    /// they change (a redraw stores the inner rectangle), so two records of one window with the same tag and id are the same control.
    /// </summary>
    private static bool SameObject(object? first, object? second) =>
        first is GuiControlRecord a && second is GuiControlRecord b ? a.Tag == b.Tag && a.Id == b.Id && ReferenceEquals(a.Callback, b.Callback) : ReferenceEquals(first, second);

    private static byte[] Latin1(string text) => Encoding.Latin1.GetBytes(text);
}
