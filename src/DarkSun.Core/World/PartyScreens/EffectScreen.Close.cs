using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

// The effect screen's closing (overlay 187).
public sealed partial class EffectScreen
{

    /// <summary>The GUI dispatcher whose idle callback the screen had set; none means the idle callback is not held.</summary>
    public GuiDispatcher? Dispatcher { get; set; }

    /// <summary>
    /// Closes the effect screen: the member and the screen are remembered, the idle callback is cleared, the frame set is given up and the window is taken away.
    /// </summary>
    // orig: sub_8698A exe 0x7EB6A (matched C): DS:4970 = 3931:025B; DS:4971 + 2 * 3931:025B = 4; sub_35742 (0) (GuiDispatcher.SetIdleCallback); the frame set 3931:002F
    // freed (sub_3FB3C) and cleared when set; when DS:1FE8 is set sub_6BC8F (window, 0), DS:1FE8 and DS:11A4 cleared
    // DIVERGENCE: the memory of the frame set is the runtime's (replaced.csv sub_3FB3C), so it is only forgotten; the window's close is the host's (IPartyPresentation.CloseEffectWindow,
    // replaced.csv sub_6BC8F); DS:11A4 is not held by the rewrite's screens
    // UNCERTAIN: the spell screen's closer clears ScreenWindow.Controls with its window (40BC:0000 names the same window as DS:11A4); the effect screen's opener (sub_866C7) is not
    // ported, so ScreenWindow.Controls is cleared here only when it is the controls of the window being closed
    public void Close()
    {
        var screens = World.Screens;
        screens.RememberedActor = Member;
        screens.RememberedScreen[Member & 3] = RememberedScreenKind.Effects;
        Dispatcher?.SetIdleCallback(null);
        World.ScreenWindow.Frames = null;
        if (Window is { } window)
        {
            Presentation.CloseEffectWindow();
            if (ReferenceEquals(World.ScreenWindow.Controls, window.Controls))
            {
                World.ScreenWindow.Controls = null;
            }
            Window = null;
        }
    }
}
