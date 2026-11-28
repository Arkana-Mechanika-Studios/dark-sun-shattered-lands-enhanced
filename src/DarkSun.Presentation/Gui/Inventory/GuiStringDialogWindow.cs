using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Gui.Inventory;

/// <summary>The string dialog's window over the stack: the input mode, the edit control, the window's redraw and the display refresh, and the text window's handler the dialog forwards to.</summary>
/// <param name="kit">the kit of the stack</param>
/// <param name="window">the dialog's open window (the window of GameWorld.OpenDialog with DialogKind.String)</param>
/// <param name="forward">the text window's own handler (the dword 3E5F:0004), or null when it installed none</param>
// orig: the primitives of the string dialog callback sub_857B7 exe 0x7D717: sub_29D26 (GuiStack.SetInputMode), sub_3D874 exe 0x32C74 (GuiManager.FocusEdit: the edit control's redraw by id),
// sub_364D8 exe 0x2B8D8 (GuiManager.ShowWindow) and sub_284FD exe 0x1D8FD (the display refresh); the handler is the dword 3E5F:0004; tests: GuiInventoryCanvasTests
// DIVERGENCE: the handler is a delegate the text window gives; sub_3D874 is the box activation by id, which also gives the keyboard to the box
public sealed class GuiStringDialogWindow(GuiInventoryKit kit, GuiOpenWindow window, Func<GuiMessage, int>? forward = null) : IStringDialogWindow
{
    private readonly GuiInventoryKit _kit = kit ?? throw new ArgumentNullException(nameof(kit));
    private readonly GuiOpenWindow _window = window ?? throw new ArgumentNullException(nameof(window));

    /// <inheritdoc />
    public void SetInputMode(int mode) => _kit.Stack.SetInputMode(mode);

    /// <inheritdoc />
    public bool HasForwardHandler => forward is not null;

    /// <inheritdoc />
    public void Forward(GuiMessage message) => forward?.Invoke(message);

    /// <inheritdoc />
    public void RedrawEdit(int control) => _kit.Stack.Manager.FocusEdit(_window, control);

    /// <inheritdoc />
    public void RedrawWindow() => _kit.Stack.Manager.ShowWindow(_window);

    /// <inheritdoc />
    public void Refresh(int force) => _kit.Refresh(force != 0);
}
