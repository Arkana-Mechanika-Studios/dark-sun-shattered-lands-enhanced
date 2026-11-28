namespace DarkSun.Core.Frontend;

/// <summary>The pass that works out what each open window shows of the screen, from the topmost window down, and what the open menus cover.</summary>
/// <param name="windows">the open windows, the topmost first, and the active window</param>
/// <param name="state">the menus' region and the desktop region</param>
/// <param name="context">the drawing context the topmost window's clip and origin are set into</param>
// orig: window clip pass sub_35ECE exe 0x2B2CE asm (the name of the original is not known; it is called after a window opens, closes or moves); tests: GuiWindowClipsTests
public sealed class GuiWindowClips(GuiWindowList windows, GuiClipState state, IGuiDrawContext context)
{
    /// <summary>The bit of the GUI flag word (DS:9E18) that keeps the pass from setting the topmost window's clip and origin as the drawing context.</summary>
    // UNCERTAIN: the meaning of the bit; only this routine tests it
    public const int KeepContextFlag = 0x400;

    private const ushort EntrySkipFlag = 0x8000;
    private const short NoSelection = -1;

    private readonly GuiWindowList _windows = windows ?? throw new ArgumentNullException(nameof(windows));
    private readonly GuiClipState _state = state ?? throw new ArgumentNullException(nameof(state));
    private readonly IGuiDrawContext _context = context ?? throw new ArgumentNullException(nameof(context));

    /// <summary>
    /// Works out the regions. The menus' region becomes the union of the rectangles of the open menus of the topmost window (each menu, then the submenu of its open entry, and so
    /// on), moved by the active window's origin, cut to the desktop. Then, from the topmost window down, every window that is not hidden gets as its clip its own rectangle (moved by
    /// its origin) cut to what is left of the desktop after the menus and the windows above it, and that is taken off what is left. The topmost window's clip and origin become the
    /// drawing context unless <see cref="KeepContextFlag"/> is set.
    /// </summary>
    /// <param name="guiFlags">the GUI flag word (DS:9E18)</param>
    /// <returns>0, or -1 when a region needed more than sixteen rectangles</returns>
    // orig: sub_35ECE exe 0x2B2CE asm; tests: GuiWindowClipsTests
    // C: the menus are collected only from the topmost window (the original's loop visits the windows but acts on the first), and only if it is not hidden (window flag 4); the entries of the
    // window are walked in order, those with the flag 0x8000 and those that are not menus are skipped. A menu's rectangle is its bounds moved by the active window's origin (DS:A147,
    // not the window the menu is in), added with the union (sub_3E7D7). The next menu is the submenu of the entry the menu has open (-1: none). The second loop treats every window
    // that is not hidden (the order of the list); an error in any region operation ends the pass with -1 and leaves the regions as far as they were changed.
    // C: the menus' region is cleared before the first loop; it is cut to the desktop after it (sub_3E5E5), the cut is made on a copy of the desktop (sub_3D9D1), which the later subtractions use.
    // C: a menu entry whose resource is null (not loaded) is skipped: the loop over a chain of menus ends at once.
    // DIVERGENCE: an entry whose resource is not a menu is skipped, and without an active window the menus' rectangles are not moved (the original reads the window record at the null pointer).
    public int Recompute(int guiFlags)
    {
        _state.MenuClip.Clear();
        var list = _windows.Windows;
        var active = _windows.Active;
        if (list.Count > 0 && (list[0].Flags & GuiOpenWindow.HiddenFlag) == 0)
        {
            foreach (var entry in list[0].Entries)
            {
                if ((entry.Flags & EntrySkipFlag) != 0 || entry.Tag != GuiControlTag.Menu)
                {
                    continue;
                }
                for (var menu = entry.Resource as GuiMenu; menu is not null;)
                {
                    var rectangle = GuiRectangles.Offset(menu.Bounds, active?.X ?? 0, active?.Y ?? 0);
                    if (GuiRegion.UnionRectangle(_state.MenuClip, rectangle, _state.MenuClip) == -1)
                    {
                        return -1;
                    }
                    menu = menu.Selected == NoSelection ? null : menu.GetItem(menu.Selected, 1, out _)?.Submenu;
                }
            }
        }
        GuiRegion.Intersect(_state.MenuClip, _state.Desktop, _state.MenuClip);
        var remaining = new GuiRegion();
        GuiRegion.Copy(_state.Desktop, remaining);
        GuiRegion.SubtractRegion(remaining, _state.MenuClip, remaining);
        for (var position = 0; position < list.Count; position++)
        {
            var window = list[position];
            if ((window.Flags & GuiOpenWindow.HiddenFlag) != 0)
            {
                continue;
            }
            var frame = GuiRectangles.Offset(window.Frame, window.X, window.Y);
            if (window.Clip.SetToRectangle(frame) == -1
                || GuiRegion.Intersect(window.Clip, remaining, window.Clip) == -1
                || GuiRegion.SubtractRegion(remaining, window.Clip, remaining) == -1)
            {
                return -1;
            }
            if ((guiFlags & KeepContextFlag) == 0 && position == 0)
            {
                _context.SetOrigin(window.X, window.Y);
                _context.LoadClip(window.Clip);
            }
        }
        return 0;
    }
}
