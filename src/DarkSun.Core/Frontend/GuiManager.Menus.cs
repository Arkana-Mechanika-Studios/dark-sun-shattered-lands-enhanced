namespace DarkSun.Core.Frontend;

// Opening, selecting and closing menus.
public sealed partial class GuiManager
{
    private const int NoEntry = -1;
    private const ushort ItemKeepsPointerFlag = 1;
    private const ushort ItemClosesParentFlag = 2;
    private const int SelectedMode = 1;
    private const int NormalMode = 0;

    /// <summary>
    /// Works out the region of a chain of open menus: the menus' region is emptied, the rectangle of the menu and of every open submenu below it (each moved by the active window's origin)
    /// is added to it, and the window clips are worked out again.
    /// </summary>
    /// <param name="menu">the top of the chain</param>
    /// <returns>0, or -1 when a region operation failed</returns>
    // orig: menu_chain_redraw sub_37059 exe 0x2C459 matched (the name is from the behaviour; the function draws nothing); tests: GuiManagerMenuTests
    // C: the region is DS:9F30 (GuiClipState.MenuClip, the cell mechanic_item_N_c2f640); the loop follows the open entry of each menu into its submenu until a menu has none. The rectangle
    // is moved by the ACTIVE window's origin (DS:A147), not by the window of the menu. The clip pass at the end answers nothing the routine uses; it empties the region and
    // builds it again from the open menus of the top window, so what is left in the region afterwards is the pass's, and the chain's own rectangles only matter for the failure (a
    // sixteen-rectangle region is full).
    // DIVERGENCE: without an active window the origin is taken as 0 (the original reads the record at address 0).
    public int ChainRedraw(GuiMenu? menu)
    {
        if (Services.ClipState.MenuClip.Clear() == -1)
        {
            return -1;
        }
        var origin = Services.Windows.Active;
        for (var current = menu; current is not null;)
        {
            var rectangle = GuiRectangles.Offset(current.Bounds, origin?.X ?? 0, origin?.Y ?? 0);
            if (GuiRegion.UnionRectangle(Services.ClipState.MenuClip, rectangle, Services.ClipState.MenuClip) == -1)
            {
                return -1;
            }
            current = current.Selected != NoEntry ? current.GetItem(current.Selected, 1, out _)?.Submenu : null;
        }
        Services.Clips.Recompute(Interaction.Flags);
        return 0;
    }

    /// <summary>
    /// Opens a menu: the region of the open menus is worked out first when it is empty, then the menu's rectangle is drawn as a raised frame and every entry in the normal mode, all
    /// under the open menus' clip.
    /// </summary>
    /// <param name="menu">the menu</param>
    /// <returns>0, or -1 when the chain region failed</returns>
    // orig: menu_open sub_37595 exe 0x2C995 asm; tests: GuiManagerMenuTests
    // C: the region test is the empty-region test (sub_3E510) of DS:9F30, answered 1; the drawing state is set aside (GuiClipState.Suspend) around the drawing. The entries are visited while
    // the unsigned count is above the index.
    public int OpenMenu(GuiMenu menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        if (Services.ClipState.MenuClip.IsEmpty() && ChainRedraw(menu) != 0)
        {
            return -1;
        }
        Services.ClipState.Suspend();
        GuiBevel.Draw(menu.Bounds.Left, menu.Bounds.Top, menu.Bounds.Right, menu.Bounds.Bottom, GuiBevel.Raised, Draw.Colors, Draw.Shapes);
        for (var index = 0; (ushort)menu.Items.Count > index; index++)
        {
            menu.DrawItem(index, NormalMode, Interaction.Hover, Services.ScreenRight, Draw.Colors, Draw.Shapes, Draw.Text);
        }
        Services.ClipState.Resume();
        return 0;
    }

    /// <summary>Closes the menus of every MENU entry of a window.</summary>
    /// <param name="window">the window</param>
    /// <returns>0, or -1 when closing a menu failed (the later menus are then left open)</returns>
    // orig: window_close_all_menus sub_37A5F exe 0x2CE5F matched; tests: GuiManagerMenuTests
    public int CloseAllMenus(GuiOpenWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        foreach (var entry in window.Entries)
        {
            if (entry.Tag == GuiControlTag.Menu && entry.Resource is GuiMenu menu && CloseMenu(menu) != 0)
            {
                return -1;
            }
        }
        return 0;
    }

    /// <summary>
    /// Closes the submenus below a menu: from the deepest open submenu up, each is taken off the screen (its rectangle is redrawn from the windows below) and its parent's open entry is
    /// reset; then the clips are worked out again, a top-level menu clears the menu-open word, and the entry that was open is drawn in the normal mode unless the pointer is on it.
    /// </summary>
    /// <param name="menu">the menu whose open submenus are closed</param>
    /// <returns>0, or -1 when the entry could not be drawn</returns>
    // orig: sub_38186 exe 0x2D586 asm (a popup close; its name is not known); tests: GuiManagerMenuTests
    // C: the entry that was open is read first. The top of the chain is the menu's root, or the menu; its window supplies the origin the closed rectangles are moved by. Each round sets the
    // GUI flag 0x8000 around the chain redraw and the repaint, whose answers are dropped. The word DS:A195 is cleared only for a menu without a root. The entry is drawn when it was open
    // (not -1) and the pointer is not on this menu's same entry, under the open menus' clip.
    // DIVERGENCE: a chain that ends at a menu that is not a menu of this tree (an open entry without a submenu, or an owner that is not a menu) ends the walk there; the original follows
    // a null pointer. A top menu whose owner is not a window moves the rectangles by 0.
    public int CloseMenu(GuiMenu menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        var open = menu.Selected;
        var top = menu.Root ?? menu;
        var window = top.Owner as GuiOpenWindow;
        var current = menu;
        while (current.Selected != NoEntry && current.GetItem(current.Selected, 1, out _)?.Submenu is { } next)
        {
            current = next;
        }
        while (!ReferenceEquals(current, menu))
        {
            var region = new GuiRegion();
            region.SetToRectangle(current.Bounds);
            GuiRegion.Translate(region, window?.X ?? 0, window?.Y ?? 0, region);
            if (current.Owner is not GuiMenu parent)
            {
                break;
            }
            current = parent;
            current.Selected = NoEntry;
            Interaction.Flags |= GuiInteraction.PopupClosingFlag;
            ChainRedraw(top);
            RepaintRegion(region);
            Interaction.Flags &= unchecked((ushort)~GuiInteraction.PopupClosingFlag);
        }
        Services.Clips.Recompute(Interaction.Flags);
        if (menu.Root is null)
        {
            Interaction.MenuOpen = 0;
        }
        if (open != NoEntry && !(ReferenceEquals(Interaction.Target, menu) && Interaction.Index == open))
        {
            Services.ClipState.Suspend();
            if (menu.DrawItem(open, NormalMode, Interaction.Hover, Services.ScreenRight, Draw.Colors, Draw.Shapes, Draw.Text) != 0)
            {
                return -1;
            }
            Services.ClipState.Resume();
        }
        return 0;
    }

    /// <summary>
    /// Selects an entry of a menu: the submenu that is open is closed (or the whole chain, when another entry was open), and when the entry has a submenu it is opened and the entry drawn
    /// as selected. An entry of a submenu that does not keep the pointer closes the chain it hangs from.
    /// </summary>
    /// <param name="menu">the menu</param>
    /// <param name="index">the entry; -1 does nothing</param>
    /// <returns>the entry's command, 0 when it has none, or -1 when closing, redrawing or the chain failed</returns>
    // orig: menu_select_item sub_37FEF exe 0x2D3EF asm; tests: GuiManagerMenuTests
    // C: with no entry open the cursor is erased; with the same entry open its submenu is closed when that has an open entry of its own; with another entry open the chain below the menu
    // is closed (a failure is -1). An entry with a submenu link becomes the open entry, the top-level menu of the chain is stored in DS:A197, the chain region is worked out (a failure is -1),
    // the entry is drawn as selected under the open menus' clip, the submenu is opened and DS:A195 is set to 1. After that (and for an entry without a submenu) a menu with a root whose
    // entry does not have the flag 1 closes the menu above it (the owner for entry flag 2, the root otherwise), forgets the object under the pointer, redraws the hovered object and
    // selects the focus again. The cursor is drawn again where it was erased.
    // DIVERGENCE: an entry beyond the menu's entries is taken as an entry with no submenu, flags or command (the original reads whatever follows the last entry).
    public int SelectMenuItem(GuiMenu menu, int index)
    {
        ArgumentNullException.ThrowIfNull(menu);
        if ((short)index == NoEntry)
        {
            return 0;
        }
        var item = menu.GetItem(index, 1, out _);
        var cursor = Draw.Cursor;
        var opened = false;
        if (menu.Selected == NoEntry)
        {
            cursor.EraseIfPagesAgree();
        }
        else if (menu.Selected == (short)index)
        {
            if (item?.Submenu is { Selected: not NoEntry } open)
            {
                cursor.EraseIfPagesAgree();
                CloseMenu(open);
                cursor.DrawIfPagesAgree();
            }
            return FinishSelection(menu, item);
        }
        else
        {
            cursor.EraseIfPagesAgree();
            if (CloseMenu(menu) != 0)
            {
                return -1;
            }
        }
        if (item is not null && item.SubmenuLink != 0)
        {
            menu.Selected = (short)index;
            var top = menu.Root ?? menu;
            Interaction.OpenRoot = top;
            if (ChainRedraw(top) != 0)
            {
                return -1;
            }
            Services.ClipState.Suspend();
            menu.DrawItem(index, SelectedMode, Interaction.Hover, Services.ScreenRight, Draw.Colors, Draw.Shapes, Draw.Text);
            Services.ClipState.Resume();
            if (item.Submenu is { } submenu)
            {
                OpenMenu(submenu);
            }
            Interaction.MenuOpen = 1;
            opened = true;
        }
        cursor.DrawIfPagesAgree();
        return opened ? CommandOf(item) : FinishSelection(menu, item);
    }

    // the part of the selection after the submenu work: a submenu entry that does not keep the pointer closes the chain above it
    private int FinishSelection(GuiMenu menu, GuiMenuItem? item)
    {
        if (menu.Root is not null && item is not null && (item.Flags & ItemKeepsPointerFlag) == 0)
        {
            var target = (item.Flags & ItemClosesParentFlag) != 0 ? menu.Owner as GuiMenu : menu.Root;
            Draw.Cursor.EraseIfPagesAgree();
            if (target is not null && CloseMenu(target) != 0)
            {
                return -1;
            }
            Interaction.Target = null;
            RedrawHovered(1);
            Services.Pointer.SelectFocus(Interaction.Target as GuiControlRecord, Services.Cursor.MouseX, Services.Cursor.MouseY);
            Draw.Cursor.DrawIfPagesAgree();
        }
        return CommandOf(item);
    }

    private static int CommandOf(GuiMenuItem? item) => item is not null && item.CommandId != 0 ? item.CommandId : 0;

    /// <summary>
    /// Looks for the pressed key among the hotkeys of a menu: with no entry open the entries are searched in order for the one whose hotkey is the key (both upper-cased), which is
    /// selected, its command written into word 1 of the message and the window recorded as the key target; with an entry open the search goes into its submenu.
    /// </summary>
    /// <param name="window">the window the menu belongs to</param>
    /// <param name="menu">the menu</param>
    /// <param name="request">the poll's message; the key is the low byte of word 6</param>
    /// <param name="result">the message with the entry's command in word 1 when an entry matched, otherwise the message as given</param>
    /// <returns>whether an entry matched</returns>
    // orig: menu hotkey search sub_38303 exe 0x2D703 asm; tests: GuiManagerMenuTests
    // C: the fold is "byte from a to z minus 0x20" on both sides; an entry whose hotkey byte is 0 never matches. The selection (menu_select_item) runs before the message is written and
    // its answer is dropped. The search stops at the first match.
    // DIVERGENCE: an open entry that has no submenu ends the search with no match (the original follows a null pointer).
    public bool FindMenuHotkey(GuiOpenWindow window, GuiMenu menu, GuiMessage request, out GuiMessage result)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(menu);
        result = request;
        if (menu.Selected != NoEntry)
        {
            return menu.GetItem(menu.Selected, 1, out _)?.Submenu is { } submenu && FindMenuHotkey(window, submenu, request, out result);
        }
        var key = Fold((byte)request[6]);
        for (var index = 0; (ushort)menu.Items.Count > index; index++)
        {
            var item = menu.Items[index];
            if (item.Hotkey == 0 || Fold(item.Hotkey) != key)
            {
                continue;
            }
            SelectMenuItem(menu, index);
            result = request.WithWord(1, item.CommandId);
            Services.KeyTarget.Window = window;
            return true;
        }
        return false;
    }

    /// <summary>Looks for the pressed key among the hotkeys of the menus of a window, in the order of its MENU entries.</summary>
    /// <param name="window">the window</param>
    /// <param name="request">the poll's message; the key is the low byte of word 6</param>
    /// <param name="result">the message with the command in word 1 when a menu matched, otherwise the message as given</param>
    /// <returns>whether a menu matched</returns>
    // orig: sub_383EF exe 0x2D7EF asm; tests: GuiManagerMenuTests
    // C: the first menu that answers 1 ends the search.
    public bool FindWindowMenuHotkey(GuiOpenWindow window, GuiMessage request, out GuiMessage result)
    {
        ArgumentNullException.ThrowIfNull(window);
        result = request;
        foreach (var entry in window.Entries)
        {
            if (entry.Tag == GuiControlTag.Menu && entry.Resource is GuiMenu menu && FindMenuHotkey(window, menu, request, out result))
            {
                return true;
            }
        }
        return false;
    }

    // a to z become upper case, any other byte is unchanged
    private static byte Fold(byte character) => character is >= 0x61 and <= 0x7A ? (byte)(character - 0x20) : character;
}
