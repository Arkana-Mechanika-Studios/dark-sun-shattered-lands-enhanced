namespace DarkSun.Core.Frontend;

/// <summary>The states <see cref="GuiControls.SetState"/> puts a button in.</summary>
// orig: button_set_state, its jump table at 2A1D:07EE (GuiControls.SetState)
public static class GuiButtonState
{
    /// <summary>The button reacts to the mouse and is drawn enabled (clears status bit 1 and flag 0x4000); the screens also call this showing or lighting a button.</summary>
    public const int Enable = 0;

    /// <summary>The button is inert and drawn disabled (sets status bit 1 and flag 0x4000); the screens also call this hiding or dimming a button.</summary>
    public const int Disable = 1;

    /// <summary>Sets the flag 0x8000 (the checked look).</summary>
    public const int Check = 2;

    /// <summary>Clears the flag 0x8000.</summary>
    public const int Uncheck = 3;

    /// <summary>Sets the pressed bit (status bit 0).</summary>
    public const int Press = 4;

    /// <summary>Clears the pressed bit.</summary>
    public const int Release = 5;
}
