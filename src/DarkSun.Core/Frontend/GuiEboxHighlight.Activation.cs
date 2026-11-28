namespace DarkSun.Core.Frontend;

// Giving the keyboard to a text box and taking it away: the activation sets the highlight on a box and draws its caret, the end takes it off again.
public sealed partial class GuiEboxHighlight
{
    private const int DefaultCaretHeight = 9;
    private const ushort ClearActive = 0x7FFF;

    /// <summary>The blink counter (the word at DS:A1A5): the activation resets it, the blink timer counts it up to the on and off durations.</summary>
    // orig: DS:A1A5 (state_4356_A1A5_wor_N_3150ea), set to 0 by sub_3D152 and counted by sub_3D6AB (not ported: it posts an event through the input queue sub_3FE5A)
    // UNCERTAIN: the name
    public ushort BlinkCounter { get; set; }

    /// <summary>The command the last Enter key sent (the word at DS:A12B): the key handler clears it on every key and sets it from the box's Enter command.</summary>
    // orig: DS:A12B (mechanic_item_N_224158), written by the key handler sub_3CCE3 (GuiEbox.HandleKey) and read by the message poll sub_35C75 (not ported), which turns it into a control event
    // UNCERTAIN: the name
    public ushort PendingCommand { get; set; }

    /// <summary>
    /// Ends the highlight on a box: when the box has the active flag, the highlight is removed if it is on in its first phase (mode 1), the mode, the box and the target are cleared and
    /// the flag is cleared.
    /// </summary>
    /// <param name="box">the box the highlight is ended on</param>
    /// <returns>0, or -1 when the removal failed (it never does)</returns>
    // orig: ebox end highlight sub_3D23F exe 0x3263F matched; tests: GuiEboxActivationTests
    // C: the flag is tested with the mask 0x8000 and cleared with 0x7FFF; the removal (sub_3D610, Remove) is made only in mode 1 and a nonzero answer of it is -1. The mode, the box and the
    // target are cleared whichever box the highlight belonged to: a box with the flag set but another box's highlight clears the highlight of that other box.
    public int End(GuiEbox box)
    {
        ArgumentNullException.ThrowIfNull(box);
        if ((box.Flags & GuiEbox.ActiveFlag) != 0)
        {
            if (Mode == 1 && Remove(box) != 0)
            {
                return -1;
            }
            Mode = 0;
            Box = null;
            Target = null;
            box.Flags &= ClearActive;
        }
        return 0;
    }

    /// <summary>
    /// Gives the highlight to a box: a box that cannot take it answers 1, a box that has it already 0; the highlight of another box is ended first; then the box takes the active flag, the
    /// highlight starts in its first phase with the blink counter at 0 and the box's window as its target, the caret is placed at the box's caret position, its height is the height of the
    /// selected line (9 when that is 0) and the caret is drawn.
    /// </summary>
    /// <param name="box">the box to activate</param>
    /// <param name="font">the active font the caret position is measured with</param>
    /// <param name="draw">the drawing context, cursor, colours and shape and text drawing</param>
    /// <param name="page">the drawing page (DS:A05D), for the caret</param>
    /// <param name="errors">the GUI error state the caret reports to</param>
    /// <returns>0, 1 (the box is not selectable, or null), or -1 when ending the other highlight, placing the caret or drawing it failed</returns>
    // orig: ebox activate sub_3D152 exe 0x32552 asm; tests: GuiEboxActivationTests
    // C: the flag word is tested with the mask 2; the box that already has the highlight (mode nonzero and the same pointer) is left alone. The caret height is set to 9 before the position is
    // looked up, so a failed lookup leaves 9; the caret's x and y cells are written by the lookup whether it succeeds or not.
    // DIVERGENCE: the highlight of another box is ended only when that box is known (with the mode nonzero and no box the original reads the record at address 0).
    public int Activate(GuiEbox? box, IGuiFontMetrics font, GuiDrawServices draw, int page, GuiErrorState errors)
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentNullException.ThrowIfNull(errors);
        if (box is null || (box.Flags & GuiEbox.SelectableFlag) == 0)
        {
            return 1;
        }
        if (Mode != 0 && ReferenceEquals(Box, box))
        {
            return 0;
        }
        if (Mode != 0 && Box is not null && End(Box) != 0)
        {
            return -1;
        }
        box.Flags |= GuiEbox.ActiveFlag;
        Mode = 1;
        BlinkCounter = 0;
        Box = box;
        CaretHeight = DefaultCaretHeight;
        Target = box.Window;
        var result = box.CharacterPosition(font, box.CaretPosition, out var x, out var y);
        CaretX = x;
        CaretY = y;
        if (result != 0)
        {
            return -1;
        }
        SetCaretHeightFromSelectedLine(box);
        return DrawCaret(box, page, draw.Context, draw.Shapes, draw.Colors, errors) != 0 ? -1 : 0;
    }

    /// <summary>
    /// Gives the keyboard to the text box with an id in a window: the box is looked up like any control and activated; a missing box leaves the lookup's error and does nothing more.
    /// </summary>
    /// <param name="window">the window the box is in</param>
    /// <param name="id">the box's id</param>
    /// <param name="font">the active font the caret position is measured with</param>
    /// <param name="draw">the drawing context, cursor, colours and shape and text drawing</param>
    /// <param name="page">the drawing page (DS:A05D), for the caret</param>
    /// <param name="errors">the GUI error state the lookup and the caret report to</param>
    // orig: sub_3D837 exe 0x32C37 asm (find_control with the tag EBOX, then the activation); tests: GuiEboxActivationTests
    // C: the activation's answer is dropped (the routine is void).
    public void ActivateById(GuiOpenWindow window, int id, IGuiFontMetrics font, GuiDrawServices draw, int page, GuiErrorState errors)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (window.FindEbox(id, errors) is { } box)
        {
            Activate(box, font, draw, page, errors);
        }
    }

    // the caret is as high as the selected line (the first number of its pair), 9 when that is 0
    internal void SetCaretHeightFromSelectedLine(GuiEbox box)
    {
        CaretHeight = (short)box.SelectedLineHeight;
        if (CaretHeight == 0)
        {
            CaretHeight = DefaultCaretHeight;
        }
    }
}
