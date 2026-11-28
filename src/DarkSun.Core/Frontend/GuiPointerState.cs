namespace DarkSun.Core.Frontend;

/// <summary>
/// The pointer selection state of the widget layer: which AFPM control the pointer is over, the press state the control's handlers should see next and the
/// control the last press was remembered for.
/// </summary>
// orig: the words DS:A167 (state_4356_A167_wor_N_a944d1), DS:A169 (state_4356_A169_wor_N_bba54e), DS:A16B (state_4356_A16B_wor_N_c2d246) and the dword DS:E2D733
// (mechanic_item_N_e2d733) that button_hover_select sub_39340 exe 0x2E740 sets and reads
// UNCERTAIN: the names are read from the one routine that sets them; the readers (the AFPM event state machine sub_38D14, exe 0x2E114, not ported) are what would
// confirm the meanings
public sealed class GuiPointerState
{
    /// <summary>The press state when the pointer is not over a control that takes presses.</summary>
    public const int Idle = 0;

    /// <summary>The press state when the control has both of its handlers (the words at +0x5A and +0x5E).</summary>
    public const int HasHandlers = 2;

    /// <summary>The press state when the control is the one the last press was remembered for and the repeat word is set.</summary>
    public const int Repeat = 3;

    /// <summary>The id of the control under the pointer: the word at +0x66 of the control, 0 when there is none (DS:A169).</summary>
    public int HoverId { get; set; }

    /// <summary>The press state: <see cref="Idle"/>, <see cref="HasHandlers"/> or <see cref="Repeat"/> (DS:A167).</summary>
    public int PressState { get; set; }

    /// <summary>The word DS:A16B: while it is nonzero a control that is the remembered one gets the <see cref="Repeat"/> state.</summary>
    public int RepeatWord { get; set; }

    /// <summary>The control the last press was remembered for, or null (DS:E2D733); compared and stored as the original does its pointer.</summary>
    public GuiControlRecord? Remembered { get; set; }

    /// <summary>
    /// Selects the press state of the focus control for the pointer position: when the control is an AFPM control and the pointer lies inside its inner
    /// rectangle (edges included), its +0x66 word becomes the hover id and the press state is <see cref="Repeat"/> (the control is the remembered one and
    /// the repeat word is set), else <see cref="HasHandlers"/> (both handlers are set), else <see cref="Idle"/>; the control is remembered in the first two
    /// cases. Outside the rectangle, or for another kind of control, the hover id is 0 and the press state <see cref="Idle"/>.
    /// </summary>
    /// <param name="focus">the control the pointer is over (the dword DS:A14F, with its tag cached at DS:A153), or null</param>
    /// <param name="mouseX">the pointer's x (DS:5396F9)</param>
    /// <param name="mouseY">the pointer's y (DS:CE1D89)</param>
    // orig: button_hover_select sub_39340 exe 0x2E740 matched; tests: GuiPointerStateTests
    // C: the four words at +32, +34, +36, +38 and the pointer coordinates are signed 16-bit ints. The hover id is cleared first, so it is 0 on every path that does
    // not hit; the press state is written on every path. The remembered control is compared by identity, as the original compares the far pointers.
    // DIVERGENCE: the original tests the tag cached in DS:A153, which the routines that set the focus store with it; here the focus record's own tag is the test.
    public void SelectFocus(GuiControlRecord? focus, int mouseX, int mouseY)
    {
        HoverId = 0;
        if (focus is { Tag: GuiControlTag.Apfm } control
            && (short)control.Inner.Left <= (short)mouseX
            && (short)control.Inner.Right >= (short)mouseX
            && (short)control.Inner.Top <= (short)mouseY
            && (short)control.Inner.Bottom >= (short)mouseY)
        {
            HoverId = (short)control.HoverId;
            if (RepeatWord != 0 && ReferenceEquals(Remembered, control))
            {
                PressState = Repeat;
                Remembered = focus;
            }
            else if (control.HasHandlerPair)
            {
                PressState = HasHandlers;
                Remembered = focus;
            }
            else
            {
                PressState = Idle;
            }
        }
        else
        {
            PressState = Idle;
        }
    }
}
