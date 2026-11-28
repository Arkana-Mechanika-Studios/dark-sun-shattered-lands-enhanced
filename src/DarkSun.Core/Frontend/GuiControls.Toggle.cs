namespace DarkSun.Core.Frontend;

public sealed partial class GuiControls
{
    /// <summary>Status bit 2 of a control: the toggle-on-release routine leaves a control that has it alone.</summary>
    // UNCERTAIN: the meaning; SetState state 0 sets it together with the highlight flag
    public const ushort InertStatus = 2;

    /// <summary>Status bit 8 of a control: the toggle-on-release routine leaves a control that has it alone.</summary>
    // UNCERTAIN: the name (disabled); only the toggle routine tests this bit
    public const ushort DisabledStatus = 8;

    /// <summary>
    /// Toggles the checked flag (0x8000) of the control under the mouse when the argument is 1 and the control is neither inert (status bit 2) nor disabled (status bit 8);
    /// a button (draw flag 4 or 8) is then redrawn in mode 1 with the software cursor taken off the screen around the drawing.
    /// </summary>
    /// <param name="underMouse">the control under the mouse (the dword DS:A14F), or null</param>
    /// <param name="argument">only the value 1 toggles</param>
    /// <param name="cursor">the software cursor, erased before and drawn after the redraw (when the pages agree)</param>
    /// <param name="painter">the widget draw routine</param>
    /// <returns>0, or -1 when the draw routine failed (the cursor is then left erased)</returns>
    // orig: sub_3A851 exe 0x2FC51 asm; tests: GuiControlToggleTests
    // C: the flag word is tested with the mask 0x8000 and then cleared with 0x7FFF or set with 0x8000, which is an exclusive-or; the draw is called with the address of the flag
    // word (the drawing sub-record at +0x0C), which is the control. The status tests come first, then the argument (a signed word compared with 1).
    // DIVERGENCE: a null control (the original reads the record at address 0) does nothing and answers 0.
    // Verified against generated original calls with the draw flags fixed to zero (differential gui-v1-20, 6,360 cases); the redraw branch has no original case.
    public int ToggleOnRelease(GuiControlRecord? underMouse, int argument, IGuiCursor cursor, IGuiControlPainter painter)
    {
        ArgumentNullException.ThrowIfNull(cursor);
        ArgumentNullException.ThrowIfNull(painter);
        if (underMouse is null || (underMouse.Status & InertStatus) != 0 || (short)argument != 1 || (underMouse.Status & DisabledStatus) != 0)
        {
            return 0;
        }
        var index = IndexOfRecord(underMouse);
        var toggled = underMouse with { Flags = (ushort)(underMouse.Flags ^ CheckedFlag) };
        _controls[index] = toggled;
        if ((toggled.DrawFlags & (RoundButtonFlag | SquareButtonFlag)) != 0)
        {
            cursor.EraseIfPagesAgree();
            if (painter.Draw(toggled, 1))
            {
                return -1;
            }
            cursor.DrawIfPagesAgree();
        }
        return 0;
    }
}
