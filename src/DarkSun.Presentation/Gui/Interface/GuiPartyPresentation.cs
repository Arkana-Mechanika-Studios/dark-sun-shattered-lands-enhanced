using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Presentation.Gui.Inventory;

namespace DarkSun.Presentation.Gui.Interface;

/// <summary>
/// What the party controls (the command bar, the popup menus, the spell, effect and class windows) draw and close on the GUI stack: the interface table's pictures, the slot frames,
/// the icons, and the closing of the screens' windows.
/// </summary>
/// <param name="stack">the GUI stack the windows are on</param>
/// <param name="world">the world whose screens hold the windows</param>
/// <param name="windows">the open windows of the screens whose closers this runs</param>
// orig: sub_7BC93 exe 0x72FA3 (the interface bitmap by number: PieceBitmaps.Draw), sub_78AC0 exe 0x6FDD0 (a frame of a bitmap, then the display flush), vm_resource_read exe 0x29EA4 (ICON and
// BMP chunks) and sub_6BC8F exe 0x6213F (the window close, GuiManager.CloseWindow) as the party overlays 154, 165, 187, 196 and 198 call them; tests: GuiInterfaceTests
// DIVERGENCE: the frame pacing delay (sub_70F38, replaced.csv) waits for the display to show the page; the bitmaps are not freed (garbage collected)
public sealed class GuiPartyPresentation(GuiStack stack, GameWorld world, GuiInterfaceWindows windows) : IPartyPresentation
{
    private const int FrameSet = GuiInventoryPresentation.FrameSet;

    private readonly GuiStack _stack = stack ?? throw new ArgumentNullException(nameof(stack));
    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly GuiInterfaceWindows _windows = windows ?? throw new ArgumentNullException(nameof(windows));

    private GuiInventoryKit Kit => _stack.Inventory;

    /// <inheritdoc />
    public void DrawInterfaceBitmap(int number, int x, int y, int mode) => Kit.Pieces.Draw(number, x, y, mode);

    /// <inheritdoc />
    // DIVERGENCE: drawn with the cursor off the page while it lies there (GuiStack.UnderCursor): sub_78AC0 carries the frame over to the shown page with sub_3F440, which draws the cursor
    // into the copy; on the one page the cursor's next erase put back the pixels it had saved before the frame (GitHub issue #15)
    public void DrawSlotFrame(int x, int y, int frame) => _stack.UnderCursor(() => Kit.Pieces.Draw(FrameSet, x, y, frame));

    /// <inheritdoc />
    public void DrawIcon(int icon, int x, int y) => LoadIcon(icon)?.Draw(x, y, 0);

    /// <inheritdoc />
    public void DrawBitmap(object? bitmap, int x, int y, int frame, bool present)
    {
        if (bitmap is not IPieceBitmap piece)
        {
            return;
        }
        // DIVERGENCE: drawn with the cursor off the page while it lies there (GuiStack.UnderCursor), as DrawSlotFrame: the inventory cell's pressed and hover frames (sub_75F08) are drawn
        // where the cursor stands (GitHub issue #15)
        _stack.UnderCursor(() => piece.Draw(x, y, frame));
        if (present)
        {
            _stack.Display.Present();
        }
    }

    /// <inheritdoc />
    public IPieceBitmap? LoadIcon(int icon) =>
        _stack.Resources.LoadGuiBitmap("ICON", (uint)icon) is { } bitmap ? new GuiPieceBitmap(Kit, bitmap, bitmap.FrameCount) : null;

    /// <inheritdoc />
    public IPieceBitmap? LoadBitmap(int id) => Kit.Resources.ReadBitmap(id, false);

    /// <inheritdoc />
    public bool DrawBitmapClipped(IPieceBitmap bitmap, int x, int y, int clipLeft, int clipTop, int clipRight, int clipBottom)
    {
        bitmap.DrawClipped(x, y, 0, clipLeft, clipTop, clipRight, clipBottom);
        return true;
    }

    /// <inheritdoc />
    public void CloseCommandBar()
    {
        Close(_world.CommandBar.GuiWindow);
    }

    /// <inheritdoc />
    public void CloseClassWindow() => Close(_windows.Class?.Invoke());

    /// <inheritdoc />
    public void ClosePickerWindow() => Close(_windows.Picker?.Invoke());

    /// <inheritdoc />
    public void CloseSpellWindow()
    {
        Close(_windows.Spell?.Invoke());
        _windows.SpellClosed?.Invoke();
    }

    /// <inheritdoc />
    public void CloseEffectWindow()
    {
        Close(_windows.Effect?.Invoke());
        _windows.EffectClosed?.Invoke();
    }

    /// <inheritdoc />
    public void Delay(int ticks) => _stack.Delay(ticks);

    // orig: sub_6BC8F (window, 1): the window is closed and the display shows what is under it
    private void Close(GuiOpenWindow? window)
    {
        if (window is not null)
        {
            _stack.Manager.CloseWindow(window);
        }
    }
}

/// <summary>Where the party presentation finds the GUI windows of the screens it closes (each opener keeps its own).</summary>
/// <param name="Class">the class window</param>
/// <param name="Picker">the power picker's window</param>
/// <param name="Spell">the spell and psionic screen's window</param>
/// <param name="Effect">the effect screen's window</param>
/// <param name="SpellClosed">called after the spell screen's window was closed (its opener forgets the window)</param>
/// <param name="EffectClosed">called after the effect screen's window was closed (its opener forgets the window)</param>
public sealed record GuiInterfaceWindows(Func<GuiOpenWindow?>? Class, Func<GuiOpenWindow?>? Picker, Func<GuiOpenWindow?>? Spell, Func<GuiOpenWindow?>? Effect,
    Action? SpellClosed = null, Action? EffectClosed = null);
