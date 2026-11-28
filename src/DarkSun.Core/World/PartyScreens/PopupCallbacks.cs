namespace DarkSun.Core.World.PartyScreens;

/// <summary>The callbacks of the popup windows (overlay 154) that need nothing of the game's state.</summary>
// orig: overlay 154: sub_60B0B exe 0x561CB (matched C), sub_5F6D0 exe 0x54D90 (matched C); tests: PartyScreenRulesTests
public static class PopupCallbacks
{
    /// <summary>The interface bitmap the popup windows' frame is drawn from.</summary>
    public const int PopupFrameBitmap = 0xD;

    /// <summary>
    /// The popup callback that restores the screen and lets the popup go on: it returns 0.
    /// </summary>
    // orig: sub_60B0B exe 0x561CB (matched; far 41B4 table of the popup family): sub_7BA9D, then 0
    // DIVERGENCE: sub_7BA9D (exe 0x72DAD, the cursor and the scene mode of the screen the popup left) is the host's per-frame redraw of the active screen
    // (docs/source-map/replaced.csv), so nothing is called
    public static int RestoreScreen() => 0;

    /// <summary>
    /// The popup window's draw hook: it draws the popup frame, interface bitmap 0xD, with its corner at the window's corner, and returns 0.
    /// </summary>
    /// <param name="presentation">What draws the bitmap.</param>
    /// <param name="windowLeft">The window's left edge (the word at +150 of the window record).</param>
    /// <param name="windowTop">The window's top edge (the word at +152).</param>
    // orig: sub_5F6D0 exe 0x54D90 (matched; far 41B4 table of the popup family): sub_7BC93(0xD, window[+150], window[+152], 0), then 0
    // UNCERTAIN: that the hook is installed in the window's draw slot (sub_36C07 in sub_5F861, whose argument is 41B4:0061) is read from the functional lift of
    // overlay 154, which names this function there; the matched C only shows the call
    public static int DrawBackdrop(IPartyPresentation presentation, int windowLeft, int windowTop)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        presentation.DrawInterfaceBitmap(PopupFrameBitmap, windowLeft, windowTop, 0);
        return 0;
    }
}
