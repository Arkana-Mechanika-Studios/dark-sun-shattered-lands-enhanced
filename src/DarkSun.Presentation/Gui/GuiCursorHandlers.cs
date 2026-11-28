using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Gui;

/// <summary>
/// The draw and erase handlers a control keeps for the software cursor while the pointer is pressed on it (the dwords at +0x5E and +0x5A of the control record). A screen that
/// wants its own drag picture registers the pair for its control; a control with none draws and erases nothing.
/// </summary>
// orig: the dwords at +0x5E (called with the page, x and y) and +0x5A (called with nothing) of the control record the cursor kind 2 reaches through DS:E2D733 (IGuiCursorHandlers);
// tests: GuiCursorHandlersTests
// DIVERGENCE: the original calls the dword without testing it for null on the draw side and answers whether the erase dword was set; a control without a draw handler draws
// nothing here. The handlers are kept in a table of the host because the ported control record keeps a flag (HasHandlerPair), not the far pointers.
public sealed class GuiCursorHandlers : IGuiCursorHandlers
{
    private readonly List<(string Tag, int Id, object? Window, Action<int, int, int>? Draw, Action? Erase)> _handlers = [];

    /// <summary>Registers the handlers of a control, replacing the ones it had.</summary>
    /// <param name="control">the control (its tag, id and window are the key)</param>
    /// <param name="draw">called with the page and the cursor position, or null</param>
    /// <param name="erase">called to take the picture away, or null</param>
    public void Register(GuiControlRecord control, Action<int, int, int>? draw, Action? erase)
    {
        ArgumentNullException.ThrowIfNull(control);
        _handlers.RemoveAll(h => Matches(h, control));
        _handlers.Add((control.Tag, control.Id, control.Callback, draw, erase));
    }

    /// <inheritdoc />
    public void Draw(GuiControlRecord? control, int page, int x, int y)
    {
        if (control is not null && _handlers.Find(h => Matches(h, control)).Draw is { } draw)
        {
            draw(page, x, y);
        }
    }

    /// <inheritdoc />
    public bool Erase(GuiControlRecord? control)
    {
        if (control is null || _handlers.Find(h => Matches(h, control)).Erase is not { } erase)
        {
            return false;
        }
        erase();
        return true;
    }

    private static bool Matches((string Tag, int Id, object? Window, Action<int, int, int>? Draw, Action? Erase) handler, GuiControlRecord control) =>
        handler.Tag == control.Tag && handler.Id == control.Id && ReferenceEquals(handler.Window, control.Callback);
}
