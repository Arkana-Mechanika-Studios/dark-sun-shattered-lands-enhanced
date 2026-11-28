namespace DarkSun.Core.Frontend;

public sealed partial class GuiControls
{
    /// <summary>The draw mode a button is redrawn in after its state changed (the hover mode of DrawButton).</summary>
    public const int RedrawMode = 2;

    /// <summary>The state <see cref="GetButtonState"/> reports for a button whose flag 0x8000 is set (the look <see cref="SetState"/> state 2 gives it).</summary>
    public const int ButtonSetState = GuiButtonState.Check;

    /// <summary>The state <see cref="GetButtonState"/> reports for a button whose flag 0x8000 is clear (the look <see cref="SetState"/> state 3 gives it).</summary>
    public const int ButtonClearState = GuiButtonState.Uncheck;

    /// <summary>
    /// Reads whether a button has its flag 0x8000 set: the counterpart of <see cref="SetState"/> for the states 2 and 3.
    /// </summary>
    /// <param name="id">the button id</param>
    /// <param name="state"><see cref="ButtonSetState"/> or <see cref="ButtonClearState"/>; left as it was when the window has no such button</param>
    /// <param name="errors">the GUI error state a missing button is reported to</param>
    /// <returns>0, or -1 when the window has no such button (the error state then holds code 0x10 and the text "BUTN" and the id)</returns>
    // orig: button_get_state sub_3AAE6 exe 0x2FEE6 matched; tests: GuiButtonStateTests
    // C: the flag word at +0x0C is tested with the mask 0x8000 (-32768); the id is printed with "%u", as its low 16 bits.
    public int GetButtonState(int id, ref int state, GuiErrorState errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (Button(id) is not { } button)
        {
            errors.ReportMissingButton(id);
            return -1;
        }
        state = (button.Flags & CheckedFlag) == 0 ? ButtonClearState : ButtonSetState;
        return 0;
    }
}
