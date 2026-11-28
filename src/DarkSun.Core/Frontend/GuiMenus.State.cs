namespace DarkSun.Core.Frontend;

public sealed partial class GuiMenu
{
    /// <summary>The error code of an operation the menu state routine does not know (the value it stores at DS:9DDA).</summary>
    public const int BadOperationCode = 0x15;

    /// <summary>The operation that enables an entry: the flag <see cref="DisabledFlag"/> is cleared.</summary>
    public const int EnableOperation = 1;

    /// <summary>The operation that disables an entry: the flag <see cref="DisabledFlag"/> is set.</summary>
    public const int DisableOperation = 2;

    private const int KeepOperation = 0;
    private const int HoverMode = 1;
    private const int DisabledMode = 2;

    /// <summary>
    /// Enables or disables an entry of a menu of a window, and draws it again when it is on the screen: the menu is found by its id, the entry by its command, and the entry is drawn in
    /// the hover mode when the mouse is over it or in mode 2 after being disabled. A submenu is drawn only while it is the open submenu of the menu above it.
    /// </summary>
    /// <param name="window">the window</param>
    /// <param name="menuId">the id of the menu (a word)</param>
    /// <param name="commandId">the command of the entry (a word)</param>
    /// <param name="operation">1 enables the entry, 2 disables it, 0 changes nothing; any other value is an error</param>
    /// <param name="hover">the mouse state (the object under the mouse, the entry under it)</param>
    /// <param name="screenRight">the right edge of the screen (DS:D2A1F5), for the draw</param>
    /// <param name="draw">the drawing context, cursor, colours and shape and text drawing</param>
    /// <param name="clips">the drawing state that is set aside around the draw</param>
    /// <param name="errors">the GUI error state a missing menu or a bad operation is reported to</param>
    /// <returns>0, or -1 when there is no such menu or entry, the operation is unknown, or the draw failed</returns>
    // orig: menu_item_set_state sub_37C5D exe 0x2D05D asm; tests: GuiMenuStateTests
    // C: the entry is found with the lookup by command (sub_37B4F), which searches only the menu's own entries. Operation 1 clears and operation 2 sets the entry's flag 4; both and
    // operation 0 then draw; an operation that is none of the three stores the error code 0x15 and answers -1 without changing anything. After operation 1 or 0 the draw mode is 1 when
    // the object under the mouse is this menu and the entry under it is this one, else 0; after operation 2 it is 2. A menu that has a root (a submenu) is drawn only when the menu above
    // it (its owner) has an open entry (not -1) whose submenu is this menu; if the owner has no open entry nothing is drawn and the answer is 0; if its open entry cannot be found
    // the answer is -1. The draw hides the software cursor and sets the drawing state aside (GuiClipState.Suspend), draws the entry (menu_draw_item) and puts everything back.
    // DIVERGENCE: a submenu whose owner is not a menu is taken to have no open entry; the entry search of the owner (GetItem) does not walk past the last entry as the original does.
    public static int SetItemState(GuiOpenWindow window, int menuId, int commandId, int operation, GuiMenuHover hover, int screenRight, GuiDrawServices draw, GuiClipState clips, GuiErrorState errors)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentNullException.ThrowIfNull(clips);
        ArgumentNullException.ThrowIfNull(errors);
        var menu = window.FindMenu(menuId, errors);
        if (menu is null)
        {
            return -1;
        }
        if (menu.FindItemByCommand((ushort)commandId, out var index) is null)
        {
            return -1;
        }
        int mode;
        switch ((short)operation)
        {
            case EnableOperation:
                menu.ChangeFlags(index, flags => (ushort)(flags & ~DisabledFlag));
                mode = HoverModeOf(menu, index, hover);
                break;
            case DisableOperation:
                menu.ChangeFlags(index, flags => (ushort)(flags | DisabledFlag));
                mode = DisabledMode;
                break;
            case KeepOperation:
                mode = HoverModeOf(menu, index, hover);
                break;
            default:
                errors.Code = BadOperationCode;
                return -1;
        }
        if (menu.Root is not null)
        {
            if (menu.Owner is not GuiMenu owner || owner.Selected == -1)
            {
                return 0;
            }
            if (owner.GetItem(owner.Selected, 1, out _) is not { } open)
            {
                return -1;
            }
            if (open.SubmenuLink == 0 || !ReferenceEquals(open.Submenu, menu))
            {
                return 0;
            }
        }
        draw.Cursor.EraseIfPagesAgree();
        clips.Suspend();
        if (menu.DrawItem(index, mode, hover, screenRight, draw.Colors, draw.Shapes, draw.Text) != 0)
        {
            return -1;
        }
        clips.Resume();
        draw.Cursor.DrawIfPagesAgree();
        return 0;
    }

    // 1 when the object under the mouse is the menu and the entry under it is the entry, else 0
    private static int HoverModeOf(GuiMenu menu, int index, GuiMenuHover hover) => ReferenceEquals(hover.Target, menu) && hover.Index == index ? HoverMode : 0;

    // replaces the flag word of an entry (the records are immutable)
    private void ChangeFlags(int index, Func<ushort, ushort> change) => _items[index] = _items[index] with { Flags = change(_items[index].Flags) };
}
