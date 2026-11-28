namespace DarkSun.Core.Frontend;

// Taking a window off the screen without closing it.
public sealed partial class GuiManager
{
    private const ushort WindowStateMask = 0xFFE0;

    /// <summary>
    /// Hides a window: it is taken out of use as the active one, its state becomes hidden, it goes to the end of the window list, the windows that showed through are worked out and
    /// drawn again where it was, and it is forgotten as the window under the pointer.
    /// </summary>
    /// <param name="window">the window</param>
    /// <returns>0, or -1 when there is no window, deactivating it failed or the redraw of the screen under it failed</returns>
    // orig: window hide sub_367C6 exe 0x2BBC6 asm (the three near calls are 25EC:0F8A sub_36E4A, 25EC:000E sub_35ECE and 25EC:0C86 sub_36B46); tests: GuiManagerHideTests
    // C: the window is deactivated first (DeactivateWindow). The low five bits of its flags are cleared and the hidden bit (4) is set. A window that has a next link (it is in the list and
    // not the last one) is appended behind the last window and unlinked from its place, which moves it to the end; a window without one is left where it is. When the window is the active
    // one the active window becomes the head of the list. The clip pass runs (its answer is dropped), then the screen is redrawn inside the window's clip region (RepaintRegion), whose
    // nonzero answer ends the routine with -1 before the pointer cells are cleared. When the window is the one under the pointer the object under the pointer, its tag and the window
    // are cleared.
    // DIVERGENCE: the list is the managed list, so the window's "next link is not zero" is its being in the list at any place but the last; the original's walk would run off the list for a
    // window that is not in it.
    public int HideWindow(GuiOpenWindow? window)
    {
        if (window is null || DeactivateWindow(window) != 0)
        {
            return -1;
        }
        window.Flags = (ushort)((window.Flags & WindowStateMask) | GuiOpenWindow.HiddenFlag);
        var list = Services.Windows.Windows;
        var at = list.IndexOf(window);
        if (at >= 0 && at < list.Count - 1)
        {
            list.RemoveAt(at);
            list.Add(window);
        }
        if (ReferenceEquals(Services.Windows.Active, window))
        {
            Services.Windows.Active = list.Count > 0 ? list[0] : null;
        }
        Services.Clips.Recompute(Interaction.Flags);
        if (RepaintRegion(window.Clip) != 0)
        {
            return -1;
        }
        if (ReferenceEquals(Interaction.HitWindow, window))
        {
            Interaction.Target = null;
            Interaction.TargetTag = null;
            Interaction.HitWindow = null;
        }
        return 0;
    }
}
