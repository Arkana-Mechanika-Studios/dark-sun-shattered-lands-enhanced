namespace DarkSun.Core.Frontend;

// What is under the pointer: finding it, drawing it again, the rectangle of a control, and the refresh of the display after a window change.
public sealed partial class GuiManager
{
    private const ushort DisabledButtonBits = 4 | 2;
    private const ushort SelectableBoxFlag = GuiEbox.SelectableFlag;

    /// <summary>The hook the display refresh calls with 0 before and 1 after the exchange (the dword at DS:A143); a nonzero answer fails the refresh. Null when there is none.</summary>
    // orig: the dword DS:A143 (mechanic_item_N_83d42c)
    // UNCERTAIN: the name and who sets it (nothing ported does)
    public Func<int, int>? RefreshHook { get; set; }

    /// <summary>
    /// Draws the object under the pointer again in a mode: a menu entry (the entry under the pointer, as selected for mode 1 and normal for any other mode, under the open menus' clip) or
    /// a button (in that mode). Any other object, or none, does nothing.
    /// </summary>
    /// <param name="mode">the mode; for a menu only the value 1 selects the entry</param>
    /// <returns>0 always</returns>
    // orig: sub_392A9 exe 0x2E6A9 matched (the name is not known); tests: GuiManagerPointerTests
    // C: the object is told by the first dword of its record: MENU draws the entry (sub_37612 between the pair sub_382CD / sub_382EE) unless the entry word DS:A157 is -1; BUTN calls the
    // button draw (sub_3A5F6) with the mode; every other tag, and the cases after it, end the same way. The answers of the draws are dropped.
    // DIVERGENCE: with no object under the pointer nothing is drawn (the original reads the tag at address 0). The button is the live record of its window.
    public int RedrawHovered(int mode)
    {
        switch (Interaction.Target)
        {
            case GuiMenu menu when Interaction.Index != NoEntry:
                Services.ClipState.Suspend();
                menu.DrawItem(Interaction.Index, mode == 1 ? SelectedMode : NormalMode, Interaction.Hover, Services.ScreenRight, Draw.Colors, Draw.Shapes, Draw.Text);
                Services.ClipState.Resume();
                break;
            case GuiControlRecord { Tag: GuiControlTag.Button } button:
                var live = Live(button);
                if (live.Callback is GuiOpenWindow window)
                {
                    window.Controls.DrawButton(live, mode, ControlUnderPointer, Draw);
                }
                break;
        }
        return 0;
    }

    /// <summary>
    /// Refreshes the display after a window change: the hook is called with 0 first, the redraw word is set, the display is exchanged and the hook is called with 1.
    /// </summary>
    /// <returns>0, or -1 when the hook answered nonzero</returns>
    // orig: sub_39A8E exe 0x2EE8E matched; tests: GuiManagerPointerTests
    // C: the hook is the dword at DS:A143, called with the one argument between the font-selection pair (sub_3591B / sub_358F3); a nonzero answer returns -1 at once (the redraw word is
    // not set after the first call, and the exchange is not made). The redraw word DS:38D2 is set to 1 before the exchange.
    // DIVERGENCE: the pair around the hook is the per-renderer font selection (replaced.csv) and is not made. The exchange is the host's present (replaced.csv).
    public int RefreshDisplay()
    {
        if (RefreshHook is { } hook && hook(0) != 0)
        {
            return -1;
        }
        Services.Cursor.RedrawPending = 1;
        Services.Display.Present();
        if (RefreshHook is { } after && after(1) != 0)
        {
            return -1;
        }
        return 0;
    }

    /// <summary>
    /// Reads the rectangle of a control: the text area of a text box, the rectangle of a button or an AFPM control, an empty rectangle for anything else.
    /// </summary>
    /// <param name="control">the control (a text box, or a control record)</param>
    /// <param name="rectangle">the rectangle: left, top and the inclusive right and bottom</param>
    /// <returns>0 always</returns>
    // orig: sub_39E62 exe 0x2F262 matched; tests: GuiManagerPointerTests
    // C: the control is told by the first dword of its record: EBOX copies the four words at +0x82 (the text area), BUTN and APFM copy the four stored words at +0x10 (record.Rectangle: the
    // stored corners, or left, top, left + width - 1 and top + height - 1 where the record has none; the right and bottom are never rebuilt from the size, as the differential case
    // gui_lookup_control_rectangle-000223 shows), any other tag clears the buffer (sub_3BD14).
    public static int ControlRectangle(object? control, out GuiRectangle rectangle)
    {
        switch (control)
        {
            case GuiEbox box:
                rectangle = box.TextArea;
                break;
            case GuiControlRecord { Tag: GuiControlTag.Button or GuiControlTag.Apfm } record:
                rectangle = record.Rectangle;
                break;
            default:
                GuiRectangles.Clear(out rectangle);
                break;
        }
        return 0;
    }

    /// <summary>
    /// Finds the window or control at a screen point. The windows are searched from the top; a window that is not hidden and holds the point in its clip (or in the open menus' region) is
    /// the hit, and its entries are searched in order for a control that holds the point inside the window's clip: the first control that is not an AFPM control ends the search, an AFPM
    /// control is remembered and the search goes on (the last one wins).
    /// </summary>
    /// <param name="x">the point's x</param>
    /// <param name="y">the point's y</param>
    /// <param name="hit">the window, or the control, text box or menu found; null when nothing is at the point</param>
    /// <param name="index">the entry of a menu that was hit, -1 otherwise</param>
    /// <returns>0, or -1 when the hit test of a menu failed</returns>
    // orig: sub_39BC3 exe 0x2EFC3 asm; tests: GuiManagerPointerTests
    // C: the pointer window cell (DS:A14B), the out object and the out index are cleared first. A window is skipped when it is hidden (flag 4); the search stops before the next window
    // when the previous one has the flag 0x100. For each entry: an entry with no resource, with the flag 0x8000, an accelerator table, and a button with status bit 4 or 2 are skipped.
    // When the point is in the open menus' region a MENU entry is hit-tested (menu_hit_test): a menu or an entry found ends the search with 0. Every other entry (and a MENU entry when the
    // point is not in the menus' region) needs the point in the window's clip: its rectangle (ControlRectangle, which is empty for a menu) is moved by the window's origin and must hold
    // the point; a text box that cannot take the keyboard is skipped; the window's clip must touch the rectangle and the part of the clip inside the rectangle must hold the point.
    // C: the pointer window cell is set to the window as soon as the window is the hit, so it stays set when no control is found in it.
    // DIVERGENCE: the controls are looked up in the window's control list for their live records (the entries hold the records the window was built with).
    public int FindUnderPoint(int x, int y, out object? hit, out int index)
    {
        Interaction.HitWindow = null;
        hit = null;
        index = NoEntry;
        var windows = Services.Windows.Windows;
        for (var position = 0; position < windows.Count; position++)
        {
            if (position != 0 && (windows[position - 1].Flags & GuiOpenWindow.ModalFlag) != 0)
            {
                return 0;
            }
            var window = windows[position];
            if ((window.Flags & GuiOpenWindow.HiddenFlag) != 0)
            {
                continue;
            }
            var inWindow = window.Clip.Contains(x, y);
            var inMenus = Services.ClipState.MenuClip.Contains(x, y);
            if (!inWindow && !inMenus)
            {
                continue;
            }
            Interaction.HitWindow = window;
            hit = window;
            var result = SearchEntries(window, x, y, inWindow, inMenus, ref hit, ref index);
            if (result != 1)
            {
                return result;
            }
        }
        return 0;
    }

    // the entries of a hit window: 1 to go on with the next window, otherwise the answer of the search
    private int SearchEntries(GuiOpenWindow window, int x, int y, bool inWindow, bool inMenus, ref object? hit, ref int index)
    {
        foreach (var entry in window.Entries)
        {
            var resource = ResourceOf(window, entry);
            if (resource is null || (entry.Flags & EntrySkipFlag) != 0 || entry.Tag == "ACCL")
            {
                continue;
            }
            if (resource is GuiControlRecord { Tag: GuiControlTag.Button } button && (button.Status & DisabledButtonBits) != 0)
            {
                continue;
            }
            if (inMenus && entry.Tag == GuiControlTag.Menu && resource is GuiMenu menu)
            {
                GuiMenu? hitMenu = null;
                menu.HitTest(x, y, window.X, window.Y, ref hitMenu, out var menuIndex);
                index = menuIndex;
                if (hitMenu is not null)
                {
                    hit = hitMenu;
                }
                if (!ReferenceEquals(hit, window) || index != NoEntry)
                {
                    return 0;
                }
                continue;
            }
            if (!inWindow)
            {
                continue;
            }
            ControlRectangle(resource, out var rectangle);
            rectangle = GuiRectangles.Offset(rectangle, window.X, window.Y);
            if (!GuiRectangles.Contains(rectangle, x, y))
            {
                continue;
            }
            if (resource is GuiEbox box && (box.Flags & SelectableBoxFlag) == 0)
            {
                continue;
            }
            if (!window.Clip.Touches(rectangle))
            {
                continue;
            }
            var inside = new GuiRegion();
            GuiRegion.IntersectRectangle(window.Clip, rectangle, inside);
            if (!inside.Contains(x, y))
            {
                continue;
            }
            hit = resource;
            if (entry.Tag != GuiControlTag.Apfm)
            {
                return 0;
            }
        }
        return 1;
    }

    // the object an entry holds, the current record for a control of the control list
    private static object? ResourceOf(GuiOpenWindow window, GuiWindowEntry entry) => entry.Tag is GuiControlTag.Button or GuiControlTag.Apfm ? ControlOf(window, entry) : entry.Resource;
}
