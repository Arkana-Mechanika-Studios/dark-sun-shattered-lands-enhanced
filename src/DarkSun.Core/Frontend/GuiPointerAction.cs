namespace DarkSun.Core.Frontend;

/// <summary>The notifications in word 2 of the message a control with handlers gets from the GUI manager's mouse event.</summary>
// orig: the notification words of the mouse event (the manager sends 2 and 4 when the pointer enters and leaves a control, 0x40 and 0x100 when the left and right
// buttons go down on it, 0x20 and 0x80 when they come up) and the action tables of the screens' callbacks that read them
// NOTE: the callbacks of the object menu, the inventory cells, the pickers and the quick-spell window used to call 0x20 "Press", 0x40 "Arm", 0x80 "RightPress" and
// 0x100 "SecondArm", and 4 "Leave", "Motion" or "Moved"; the sender's own words are used here
public static class GuiPointerAction
{
    /// <summary>The pointer enters the control.</summary>
    public const int Enter = 2;

    /// <summary>The pointer leaves the control.</summary>
    public const int Leave = 4;

    /// <summary>The left button comes up over the control (what a click is acted on at).</summary>
    public const int Release = 0x20;

    /// <summary>The left button goes down on the control.</summary>
    public const int Press = 0x40;

    /// <summary>The right button comes up over the control.</summary>
    public const int RightRelease = 0x80;

    /// <summary>The right button goes down on the control.</summary>
    public const int RightPress = 0x100;
}
