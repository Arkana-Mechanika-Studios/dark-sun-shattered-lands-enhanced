namespace DarkSun.Core.Frontend;

/// <summary>A control's rectangle as the record keeps it at +0x10: left, top and the inclusive right and bottom.</summary>
public readonly record struct GuiRectangle(int Left, int Top, int Right, int Bottom);

/// <summary>
/// What the widget code behind a control's drawing sub-record does (the initialiser exe 0x2D991 and the draw routine exe 0x2DA65, not ported): both answer
/// non-zero on failure. The control wrappers call them through this seam.
/// </summary>
public interface IGuiControlPainter
{
    /// <summary>Loads the control's resources (the initialiser); true when it failed.</summary>
    bool Initialize(GuiControlRecord control);

    /// <summary>Draws the control in a mode; true when it failed.</summary>
    bool Draw(GuiControlRecord control, int mode);
}

public sealed partial class GuiControls
{

    /// <summary>
    /// Places a control: stores its callback, moves it to (left, top) with the inclusive right and bottom at left + width - 1 and top + height - 1, then
    /// has the widget code initialise its drawing sub-record.
    /// </summary>
    /// <param name="control">the control record of this window</param>
    /// <param name="callback">the handler stored at +0x54</param>
    /// <returns>-1 when the initialiser failed, otherwise 0 (the placement is kept either way)</returns>
    // orig: sub_3AF56 exe 0x30356 matched (the lookup-free setter: it takes the control itself); tests: PrimitivesTests
    // UNVERIFIED: no original case; ported from the matched C. The initialiser sub_38591 (exe 0x2D991) is behind IGuiControlPainter.
    // DIVERGENCE: the original takes a pointer to the control record; here the record is found by reference in this window (a record of another window throws).
    // UNCERTAIN: the width and height are the words at +0x28 and +0x2A of the record, taken here to be Width and Height.
    public int Place(GuiControlRecord control, object? callback, int left, int top, IGuiControlPainter painter)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(painter);
        var index = _controls.FindIndex(c => ReferenceEquals(c, control));
        if (index < 0)
        {
            throw new ArgumentException("The control is not one of this window's records.", nameof(control));
        }
        // orig: +0x10 = left, +0x12 = top, +0x14 = left + (+0x28) - 1, +0x16 = top + (+0x2A) - 1 are stored as four words
        var placed = control with { Callback = callback, Left = (short)left, Top = (short)top };
        placed = placed with { StoredRectangle = new GuiRectangle(placed.Left, placed.Top, (short)(placed.Left + placed.Width - 1), (short)(placed.Top + placed.Height - 1)) };
        _controls[index] = placed;
        return painter.Initialize(placed) ? -1 : 0;
    }

    /// <summary>Draws a control through the widget code with mode 3 (its normal look).</summary>
    /// <returns>-1 when the draw routine answered non-zero, otherwise 0</returns>
    // orig: sub_3AFB3 exe 0x303B3 matched; tests: PrimitivesTests
    // UNVERIFIED: no original case; the draw routine sub_38665 (exe 0x2DA65) is behind IGuiControlPainter.
    public int DrawControl(GuiControlRecord control, IGuiControlPainter painter)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(painter);
        return painter.Draw(control, 3) ? -1 : 0;
    }

    /// <summary>
    /// Reads the rectangle of an AFPM control. The destination is zeroed before the lookup, so a missing control leaves zeros and answers -1.
    /// </summary>
    // orig: sub_3B0F1 exe 0x304F1 matched; tests: PrimitivesTests
    // VERIFIED: original cases oracle/contracts/unverified/numeric-boundaries.json (getter zeroing, missing control), NumericBoundariesReplayTests.
    // VERIFIED: verification-followup.json afpm-stored-corners-disagree (stored (-5,7,19,31) with dimensions 13 by 17 is copied as stored), VerificationFollowupReplayTests.
    // The record keeps the four words (GuiControlRecord.StoredRectangle, set by Place); a record built without them has the ones its position and size give.
    public int GetRectangle(int id, out GuiRectangle rectangle)
    {
        rectangle = default;
        if (Find(GuiControlTag.Apfm, id) is not { } control)
        {
            return -1;
        }
        rectangle = control.Rectangle;
        return 0;
    }

    /// <summary>Stores the 32-bit user field of an AFPM control (at +0x62).</summary>
    /// <returns>-1 when the window has no such AFPM control, otherwise 0</returns>
    // orig: sub_3B1F6 exe 0x305F6 matched; tests: PrimitivesTests
    // VERIFIED: original cases oracle/contracts/unverified/numeric-boundaries.json, NumericBoundariesReplayTests.
    public int SetUserData(int id, uint value)
    {
        var index = FindIndex(GuiControlTag.Apfm, id);
        if (index < 0)
        {
            return -1;
        }
        _controls[index] = _controls[index] with { UserData = value };
        return 0;
    }

    /// <summary>
    /// Changes the status word (at +0x58) of an AFPM control: operation 1 sets the mask's bits, 2 clears them, 3 clears the whole word, anything else leaves it.
    /// </summary>
    /// <returns>-1 when the window has no such AFPM control, otherwise 0 (also for an unknown operation)</returns>
    // orig: sub_3B243 exe 0x30643 matched; tests: PrimitivesTests
    // VERIFIED: 12 original cases oracle/contracts/unverified/numeric-boundaries.json (the operations 0..4 and 65535, a missing control), NumericBoundariesReplayTests.
    // C: the mask is a 16-bit int ORed into / complemented against the word at +0x58, so only its low 16 bits matter.
    public int ChangeStatus(int id, int mask, int operation)
    {
        var index = FindIndex(GuiControlTag.Apfm, id);
        if (index < 0)
        {
            return -1;
        }
        var control = _controls[index];
        var status = control.Status;
        switch (operation)
        {
            case 1:
                status |= (ushort)mask;
                break;
            case 2:
                status &= (ushort)~mask;
                break;
            case 3:
                status = 0;
                break;
        }
        _controls[index] = control with { Status = status };
        return 0;
    }

    private int FindIndex(string tag, int id) => _controls.FindIndex(c => c.Tag == tag && c.Id == id);
}
