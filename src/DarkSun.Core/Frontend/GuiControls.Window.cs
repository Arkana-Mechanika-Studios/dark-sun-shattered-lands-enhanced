namespace DarkSun.Core.Frontend;

public sealed partial class GuiControls
{
    /// <summary>
    /// The window setup the front-end overlays use: gives an AFPM control its 32-bit user field and sets flag bits in its status word. A missing window does
    /// nothing; a window without that control changes nothing (both inner calls answer -1, which this ignores).
    /// </summary>
    /// <param name="window">the window the control belongs to, or null</param>
    /// <param name="id">the control id</param>
    /// <param name="value">stored in the control's user field</param>
    /// <param name="flagMask">ORed into the control's status word (only its low 16 bits matter)</param>
    // orig: sub_6BD48 exe 0x621F8 matched (sub_3B1F6 then sub_3B243 with operation 1); tests: GuiWindowHelpersTests
    // UNVERIFIED: no original case for the wrapper; its two callees are covered by PrimitivesTests.
    // DIVERGENCE: the window is the GuiControls instance; the original takes a far pointer and tests it for null first, so the null is a parameter here.
    public static void SetControlData(GuiControls? window, int id, uint value, int flagMask)
    {
        if (window is null)
        {
            return;
        }
        window.SetUserData(id, value);
        window.ChangeStatus(id, flagMask, 1);
    }

    /// <summary>
    /// Cycles an options button through two states in a row: with the flag set, state 4 then state 5 (the "pressed" bit set and cleared again); otherwise
    /// state 1 then state 0 (the highlight cleared and set again). Each call is a full <see cref="SetState"/>, so the redraw notification fires twice.
    /// </summary>
    /// <param name="id">the button id</param>
    /// <param name="flag">nonzero for states 4 and 5, zero for states 1 and 0</param>
    // orig: sub_87910 exe 0x7FBF0 matched (two sub_3A8EA calls, exe 0x2FCEA); tests: GuiWindowHelpersTests
    // UNVERIFIED: no original case. UNCERTAIN: the name; the net effect of each pair is what the state table gives (4 then 5 leaves the pressed bit as it was,
    // 1 then 0 leaves the highlight set).
    public void CycleButton(int id, int flag)
    {
        if (flag != 0)
        {
            SetState(id, 4);
            SetState(id, 5);
            return;
        }
        SetState(id, 1);
        SetState(id, 0);
    }
}
