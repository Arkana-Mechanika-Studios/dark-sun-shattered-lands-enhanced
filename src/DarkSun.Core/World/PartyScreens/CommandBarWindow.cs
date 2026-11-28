namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The command bar of the game screen (window 0x2904 of overlay 165): the row of buttons that open the load and save selectors, the map and the character,
/// spell, psionic and effect screens, with the help line that names the button under the mouse. This type holds whether the bar is up and its closing; the
/// opener and the main callback are not part of it yet (the hover callback and the help line are in CommandBarWindow.Hover.cs).
/// </summary>
// orig: overlay 165: sub_6B8E7 exe 0x61C87 (matched C); the window pointer is 38CC:0000 (DS:11A4 also names it while it is the active window); tests:
// CommandBarWindowTests
// UNCERTAIN: "command bar" is this rewrite's name for the window; the original has none. Its buttons 0x27D9..0x27E3 and 0x27E5..0x27EB are the ones sub_6B2B0's
// callback sends to the load / save selectors (sub_7CBF0, sub_7CC06), the automap (sub_86094), the statistics screen (sub_916D2), the inventory (sub_7536B),
// the spell screen (sub_8F535) and the effect screen (sub_866C7)
public sealed partial class CommandBarWindow(GameWorld world)
{
    /// <summary>The world whose screen the bar belongs to.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>Whether the bar's window exists (its pointer is not null).</summary>
    // orig: 38CC:0000
    public bool IsOpen { get; set; }

    /// <summary>Takes the bar away: the window, when there is one, is closed and its pointer is cleared, and so is the pointer of the active window.</summary>
    // orig: sub_6B8E7 exe 0x61C87 (matched): the window, when its pointer is not null, is closed (sub_6BC8F with 1); the pointer 38CC:0000 and DS:11A4
    // are cleared whether or not there was one (the differential oracle, contracts/differential/party-v1-20: 2,015 cases where the bar was absent and DS:11A4 was not)
    // DS:11A4 is HudText.Window (the main window of the interface): every screen that needs it sets it again when it opens
    public void Close()
    {
        if (IsOpen)
        {
            World.PartyPresentation.CloseCommandBar();
        }
        IsOpen = false;
        World.HudText.Window = null;
    }
}
