namespace DarkSun.Core.Frontend;

// Showing, redrawing, closing and activating windows.
public sealed partial class GuiManager
{
    private const int TitleY = 2;
    private const int TitleLeftMargin = 2;
    private const int WindowFrameMode = 2;
    private const int EntryDrawMode = 2;
    private const ushort EntrySkipFlag = 0x8000;
    private const int TitleInkSlot = 5;

    // the draw routine of the frame behind the AFPM draw wrapper (GuiControls.DrawControl); the initialiser is not needed to draw
    private sealed class FramePainter(GuiControls controls, GuiDrawServices draw) : IGuiControlPainter
    {
        public bool Initialize(GuiControlRecord control) => throw new NotSupportedException("The window show only draws.");

        public bool Draw(GuiControlRecord control, int mode) => controls.DrawFrame(control, mode, draw.Colors, draw.Shapes, draw.Text) != 0;
    }

    /// <summary>
    /// Shows a window: it becomes the active window and, unless the redraw chain is running, the head of the window list; the clips are worked out again, its state becomes 8, the callback
    /// before the controls runs, its frame and title are drawn, then every control (menus, buttons, AFPM controls, text boxes), the callback after the controls runs and the display is
    /// exchanged.
    /// </summary>
    /// <param name="window">the window</param>
    /// <returns>0, or -1 when there is no window, a callback answered nonzero (the drawing context is then left as it was set) or the frame could not be drawn</returns>
    // orig: window show sub_364D8 exe 0x2B8D8 asm (the tag table after the code gives the case of each control kind); tests: GuiManagerWindowTests
    // C: unless the GUI flag word holds 0x400 (the redraw chain's bit) and when the window is not the head, it is unlinked and put at the head. The window is made the active one before the
    // context is saved; the saved context, the clip list and the origin are the window's. The clip pass answers are dropped. The state (the low five flag bits) becomes 8, whatever it was.
    // The frame is the window's own sub-record (GuiOpenWindow.Body) drawn in mode 2; the title, when the name length is not zero, is measured in the UI font and drawn two rows below the top,
    // at 2 for the control flag 2, flush right for flag 8 (the frame's right edge minus the width and 2) and centred otherwise, in GUI colour 5 (index 0xFD, entry 0 transparent). The entries
    // are visited in order and those with the flag 0x8000 skipped: MENU is opened (menu_open), BUTN drawn in mode 2, AFPM through the AFPM draw wrapper (mode 3), EBOX drawn as a box;
    // the answers of all four are dropped. The display exchange is the last thing, after the cursor is drawn again and the context restored.
    // DIVERGENCE: the original's search for the window in the list does not end when the window is not in it; the window is put at the head only when it is in the list. The text context
    // selection (gfx_set_text_context with DS:A067) is the UI font selection of the text painter. The exchange is the host's present (replaced.csv).
    public int ShowWindow(GuiOpenWindow? window)
    {
        if (window is null)
        {
            return -1;
        }
        var list = Services.Windows.Windows;
        if ((Interaction.Flags & GuiInteraction.ChainRedrawFlag) == 0 && list.Count > 0 && !ReferenceEquals(list[0], window) && list.Remove(window))
        {
            list.Insert(0, window);
        }
        Services.Windows.Active = window;
        var saved = new SavedDrawContext();
        Draw.Context.Save(saved);
        Draw.Context.LoadClip(window.Clip);
        Draw.Context.SetOrigin(window.X, window.Y);
        Services.Clips.Recompute(Interaction.Flags);
        window.Flags = (ushort)((window.Flags & ShownStateMask) | ShownState);
        if (window.BeforeControlsCallback is { } before && before(window) != 0)
        {
            return -1;
        }
        Draw.Cursor.EraseIfPagesAgree();
        var result = window.Controls.DrawFrame(window.Body, WindowFrameMode, Draw.Colors, Draw.Shapes, Draw.Text, out var body);
        window.Body = body;
        if (result != 0)
        {
            return -1;
        }
        if (window.Title.Length != 0)
        {
            DrawTitle(window);
        }
        var painter = new FramePainter(window.Controls, Draw);
        foreach (var entry in window.Entries)
        {
            if ((entry.Flags & EntrySkipFlag) != 0)
            {
                continue;
            }
            switch (entry.Tag)
            {
                case GuiControlTag.Menu:
                    if (entry.Resource is GuiMenu menu)
                    {
                        OpenMenu(menu);
                    }
                    break;
                case GuiControlTag.Button:
                    if (ControlOf(window, entry) is { } button)
                    {
                        window.Controls.DrawButton(button, EntryDrawMode, ControlUnderPointer, Draw);
                    }
                    break;
                case GuiControlTag.Apfm:
                    if (ControlOf(window, entry) is { } afpm)
                    {
                        window.Controls.DrawControl(afpm, painter);
                    }
                    break;
                case GuiControlTag.Ebox:
                    if (entry.Resource is GuiEbox box)
                    {
                        box.Draw(Draw, Services.Highlight, Services.Cursor.Page, Services.Errors);
                    }
                    break;
            }
        }
        if (window.AfterControlsCallback is { } after && after(window) != 0)
        {
            return -1;
        }
        Draw.Cursor.DrawIfPagesAgree();
        Draw.Context.Restore(saved);
        Services.Display.Present();
        return 0;
    }

    // the window's title in the UI font in GUI colour 5, placed by the body's flags
    private void DrawTitle(GuiOpenWindow window)
    {
        Draw.Text.SelectUiFont();
        var title = Latin1(window.Title);
        var width = (short)Draw.Text.TextWidth(title);
        int x;
        if ((window.Body.Flags & 2) != 0)
        {
            x = TitleLeftMargin;
        }
        else if ((window.Body.Flags & 8) != 0)
        {
            x = (short)((short)(window.Frame.Right - (short)(width + 2)) - window.Frame.Left);
        }
        else
        {
            x = (short)(((short)(window.Frame.Right - window.Frame.Left) >> 1) - (width >> 1));
        }
        Draw.Text.DrawText(x, TitleY, GuiControls.CaptionInkIndex, Draw.Colors[TitleInkSlot], title);
    }

    /// <summary>
    /// Shows every window that is not hidden, from the head of the list to its end, with the redraw chain's bit set in the GUI flag word so that the windows keep their order.
    /// </summary>
    /// <returns>0, or -1 when a window could not be shown (the chain's bit stays set)</returns>
    // orig: redraw window chain sub_36F13 exe 0x2C313 asm; tests: GuiManagerWindowTests
    // C: the windows are visited through their links as the shows leave them; each show makes its window the active one, so the last window shown is the active window afterwards.
    // BUG: the active window is the bottom window after the chain, not the one that was active before; the original does not restore it.
    public int RedrawWindows()
    {
        var active = Services.Windows.Active;
        Interaction.Flags |= GuiInteraction.ChainRedrawFlag;
        for (var index = 0; index < Services.Windows.Windows.Count; index++)
        {
            var window = Services.Windows.Windows[index];
            if ((window.Flags & GuiOpenWindow.HiddenFlag) == 0 && ShowWindow(window) != 0)
            {
                return -1;
            }
        }
        Interaction.Flags &= unchecked((ushort)~GuiInteraction.ChainRedrawFlag);
        // FIX(sub_36F13-active-window-lost): the window that was active before the chain is the active one again (when it is still in the list)
        if (Mode == GameplayMode.Fixed && active is not null && Services.Windows.Windows.Contains(active))
        {
            Services.Windows.Active = active;
        }
        return 0;
    }

    /// <summary>
    /// Draws the windows again inside a region of the screen: the desktop region is replaced by the region for a pass of the clips and a redraw of all windows, and then restored.
    /// </summary>
    /// <param name="region">the part of the screen to redraw</param>
    /// <returns>0, or -1 when the redraw failed (the desktop region is then left as the region)</returns>
    // orig: sub_36B46 exe 0x2BF46 asm; tests: GuiManagerWindowTests
    // C: the desktop region (DS:9EA6) is saved to a local copy, replaced by a copy of the region, the clips are recomputed, the windows redrawn (RedrawWindows); on -1 the routine ends at
    // once; otherwise the desktop is restored from the local copy and the clips recomputed again.
    public int RepaintRegion(GuiRegion region)
    {
        var saved = new GuiRegion();
        GuiRegion.Copy(Services.ClipState.Desktop, saved);
        GuiRegion.Copy(region, Services.ClipState.Desktop);
        Services.Clips.Recompute(Interaction.Flags);
        if (RedrawWindows() == -1)
        {
            return -1;
        }
        GuiRegion.Copy(saved, Services.ClipState.Desktop);
        Services.Clips.Recompute(Interaction.Flags);
        return 0;
    }

    /// <summary>
    /// Closes a window and frees what it owns: its saved surface, its place in the list, the pictures and storage of its controls (menus' submenus, buttons' icons, text boxes), its own
    /// sub-record; and forgets it wherever it is the current window.
    /// </summary>
    /// <param name="window">the window</param>
    /// <param name="free">called with each picture that is released (the host's memory release); may be null</param>
    /// <returns>0, or -1 when there is no window or freeing a menu tree failed</returns>
    // orig: window close sub_368F1 exe 0x2BCF1 asm (the tag table and its jump table after the code); tests: GuiManagerWindowTests
    // C: a window with the flag 0x4000 frees the surface at +0xA0 first. The window is unlinked from the list (it is the head, or the list has more than one window and it is found behind
    // another), the clips are recomputed (the answer dropped), then the entries are visited in order: MENU frees the submenus (-1 ends the close), BUTN releases the pictures of its
    // control and its icon, AFPM the pictures, EBOX is destroyed as a box (the answer dropped); each entry's own storage is freed. The window's own pictures are released last. The
    // active window and the key target are cleared when they are this window; the highlight's box and window are cleared whatever they were (the pointers only: its mode is left); the
    // pointer cells (the object under the pointer, its tag, the window) are cleared when the pointer window is this one.
    // DIVERGENCE: the memory is the runtime's (replaced.csv sub_3FB3C). The window count is the list's length, so the original's decrement of the count for a window that is not in a
    // one-window list is not reproduced.
    public int CloseWindow(GuiOpenWindow? window, Action<object>? free = null)
    {
        if (window is null)
        {
            return -1;
        }
        if ((window.Flags & GuiOpenWindow.SavedSurfaceFlag) != 0)
        {
            Services.Surfaces.DeleteSurface(window.SavedSurface);
        }
        var list = Services.Windows.Windows;
        if (list.Count > 0 && ReferenceEquals(list[0], window))
        {
            list.RemoveAt(0);
        }
        else if (list.Count != 1)
        {
            list.Remove(window);
        }
        Services.Clips.Recompute(Interaction.Flags);
        foreach (var entry in window.Entries)
        {
            switch (entry.Tag)
            {
                case GuiControlTag.Menu:
                    if (entry.Resource is GuiMenu menu && menu.FreeSubmenus() != 0)
                    {
                        return -1;
                    }
                    break;
                case GuiControlTag.Button:
                    if (ControlOf(window, entry) is { } button)
                    {
                        window.Controls.ReleaseBitmaps(button, free);
                        if (button.Icon is { } icon)
                        {
                            free?.Invoke(icon);
                        }
                    }
                    break;
                case GuiControlTag.Apfm:
                    if (ControlOf(window, entry) is { } afpm)
                    {
                        window.Controls.ReleaseBitmaps(afpm, free);
                    }
                    break;
                case GuiControlTag.Ebox:
                    (entry.Resource as GuiEbox)?.Destroy(Services.Highlight, free);
                    break;
            }
        }
        window.Controls.ReleaseBitmaps(window.Body, free);
        if (ReferenceEquals(Services.Windows.Active, window))
        {
            Services.Windows.Active = null;
        }
        if (ReferenceEquals(Services.KeyTarget.Window, window))
        {
            Services.KeyTarget.Window = null;
        }
        Services.Highlight.Box = null;
        Services.Highlight.Target = null;
        if (ReferenceEquals(Interaction.HitWindow, window))
        {
            Interaction.Target = null;
            Interaction.TargetTag = null;
            Interaction.HitWindow = null;
        }
        return 0;
    }

    /// <summary>
    /// Makes a window the active one: the previous active window is deactivated, the window is shown as not hidden with its origin and clip as the context, and every menu and text box
    /// of it is put in order: an open menu that the pointer is not in is closed and a highlighted text box loses the highlight.
    /// </summary>
    /// <param name="window">the window, or null to leave no window active</param>
    /// <returns>0, or -1 when deactivating the previous window, ending a highlight or closing a menu failed</returns>
    // orig: window activate sub_36C65 exe 0x2C065 asm (the tag table at 25EC:0F7E: MENU, EBOX); tests: GuiManagerWindowTests
    // C: nothing is deactivated when the window already is the active one; otherwise the previous one is (when there is one) and the window becomes the active one. A null window ends
    // there with 0. The hidden flag (4) is cleared, the origin and clip become the context. The entries are visited in order: for MENU the object under the pointer decides: when it is not
    // a submenu (its root word at +0x18 is zero) a menu with no open entry is left alone, a menu whose open entry is the one under the pointer has that entry's submenu closed (the entry
    // must exist, and have a submenu), any other open menu is closed; when it is a submenu its root being this menu leaves the menu alone, otherwise the menu is closed. Every close is
    // bracketed by the cursor's erase and draw. For EBOX the highlight is ended.
    // DIVERGENCE: an object under the pointer that is not a menu is taken as a menu with no root (the original reads +0x18 of whatever the record is).
    public int ActivateWindow(GuiOpenWindow? window)
    {
        if (!ReferenceEquals(Services.Windows.Active, window))
        {
            if (Services.Windows.Active is { } previous && DeactivateWindow(previous) != 0)
            {
                return -1;
            }
            Services.Windows.Active = window;
        }
        if (window is null)
        {
            return 0;
        }
        window.Flags &= unchecked((ushort)~GuiOpenWindow.HiddenFlag);
        Draw.Context.SetOrigin(window.X, window.Y);
        Draw.Context.LoadClip(window.Clip);
        foreach (var entry in window.Entries)
        {
            switch (entry.Tag)
            {
                case GuiControlTag.Ebox:
                    if (entry.Resource is GuiEbox box && Services.Highlight.End(box) != 0)
                    {
                        return -1;
                    }
                    break;
                case GuiControlTag.Menu:
                    if (entry.Resource is GuiMenu menu && CloseOpenMenuOnActivation(menu) != 0)
                    {
                        return -1;
                    }
                    break;
            }
        }
        return 0;
    }

    // the MENU case of the activation: see ActivateWindow
    private int CloseOpenMenuOnActivation(GuiMenu menu)
    {
        var focusRoot = (Interaction.Target as GuiMenu)?.Root;
        if (focusRoot is null)
        {
            if (menu.Selected == -1)
            {
                return 0;
            }
            if (menu.Selected == Interaction.Index)
            {
                if (menu.GetItem(Interaction.Index, 1, out _) is not { } open)
                {
                    return -1;
                }
                if (open.SubmenuLink == 0)
                {
                    return 0;
                }
                Draw.Cursor.EraseIfPagesAgree();
                if (open.Submenu is { } submenu && CloseMenu(submenu) != 0)
                {
                    return -1;
                }
                Draw.Cursor.DrawIfPagesAgree();
                return 0;
            }
        }
        else if (ReferenceEquals(focusRoot, menu))
        {
            return 0;
        }
        Draw.Cursor.EraseIfPagesAgree();
        if (CloseMenu(menu) != 0)
        {
            return -1;
        }
        Draw.Cursor.DrawIfPagesAgree();
        return 0;
    }

    /// <summary>
    /// Takes a window out of use as the active one without closing it: the highlight of its text boxes is ended and the menus of the active window are closed once for each menu entry.
    /// </summary>
    /// <param name="window">the window</param>
    /// <returns>0, or -1 when ending a highlight or closing the menus failed</returns>
    // orig: sub_36E4A exe 0x2C24A matched; tests: GuiManagerWindowTests
    // C: the entries are visited in order: for an EBOX the highlight is ended (a nonzero answer is -1); for a MENU the cursor is erased, all the menus of the ACTIVE window (DS:A147, which
    // is the window itself when the activation calls it) are closed and the cursor is drawn again. A null window does nothing.
    public int DeactivateWindow(GuiOpenWindow? window)
    {
        if (window is null)
        {
            return 0;
        }
        foreach (var entry in window.Entries)
        {
            switch (entry.Tag)
            {
                case GuiControlTag.Ebox:
                    if (entry.Resource is GuiEbox box && Services.Highlight.End(box) != 0)
                    {
                        return -1;
                    }
                    break;
                case GuiControlTag.Menu:
                    Draw.Cursor.EraseIfPagesAgree();
                    if (Services.Windows.Active is { } active && CloseAllMenus(active) != 0)
                    {
                        return -1;
                    }
                    Draw.Cursor.DrawIfPagesAgree();
                    break;
            }
        }
        return 0;
    }
}
