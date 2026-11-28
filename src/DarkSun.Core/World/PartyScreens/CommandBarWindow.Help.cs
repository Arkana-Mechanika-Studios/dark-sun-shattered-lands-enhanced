using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

// The help line of the command bar (overlay 165): the part of the type that writes the text of the button under the pointer.
public sealed partial class CommandBarWindow
{
    /// <summary>Shows the text of the button under the pointer on the help line (the description line of the main window).</summary>
    /// <param name="window">The window the line is in.</param>
    /// <param name="control">The control the text is for (0x2843 in the verdict's reading of the callers); the line does not depend on it.</param>
    /// <param name="text">The text.</param>
    // orig: sub_6BB1A exe 0x61EBA (matched C; a0 the window, a4 an int, a6 the text far pointer): sub_7914D (HudText.DrawDescription) with the window, the control 0x2C06
    // (the description line) and the text
    // UNCERTAIN: the second argument is not read by the function; its name and value come from the callers as the gap audit read them
    public void ShowHelp(IWindowCanvas window, int control, string text) => World.HudText.DrawDescription(window, HudText.DescriptionControl, text);
}
