using DarkSun.Core.Text;

namespace DarkSun.Core.Frontend;

public sealed partial class GuiEbox
{
    private const int BorderReserve = 14;
    private const ushort BorderFlag = 1;

    /// <summary>
    /// Creates the text box in a window: the editor gets its buffer, the box's rectangles are worked out from the control's rectangle, the origin of the window is added to them,
    /// the selection is reset and the four lists are made.
    /// </summary>
    /// <param name="window">the window the box belongs to</param>
    /// <param name="dx">added to the box's rectangles (the window's origin x)</param>
    /// <param name="dy">added to the box's rectangles (the window's origin y)</param>
    /// <param name="resources">the resource loader and recolour gate the control's pictures go through</param>
    /// <param name="errors">the GUI error state a picture that did not load is reported to</param>
    /// <returns>0, or -1 when a picture of the control could not be loaded</returns>
    // orig: ebox create sub_3C7EE exe 0x31BEE asm; tests: GuiEboxCreateTests
    // C: the editor is emptied (operation 4), given the buffer of <see cref="TextSize"/> bytes (the capacity is the same word) and reset (operation 8); the replace-on-next-key word is set
    // before anything else is done and the first-line cache is cleared with it. A box with the border flag loses 14 columns on the right of its control. The text area is worked out only
    // when its left and top are both zero: it is then the control's rectangle (unless its right or bottom is already set), pulled in by 3 on each side for the frame (draw flag 1) and for
    // the inset panel (draw flag 2), and the bounds become the text area when they are all zero. A box that has a left or top of its own keeps its text area and bounds untouched. Then
    // the window's origin moves the bounds, the text area and the control's rectangle; the selection words (+0x8A..+0x92) are cleared; the lists are made (the capacity of the line lists is
    // ignored by both constructors).
    // C: every sum is a 16-bit word. The control's pictures are loaded before the rectangles are touched, so a failure leaves them as the border step left them.
    // DIVERGENCE: the original answers -1 first for a null box; the box here is the instance. The editor's buffer is the runtime's allocation (replaced.csv sub_3FBA4), which does not fail
    // here, and the list allocations (which ignore a failure in the original too) are not modelled.
    public int Create(GuiOpenWindow window, int dx, int dy, IGuiResources resources, GuiErrorState errors)
    {
        ArgumentNullException.ThrowIfNull(window);
        ScrollCache.ReplaceOnNextKey = true;
        Window = window;
        ScrollCache.FirstLine = -1;
        Text = new GapBuffer(new byte[(ushort)TextSize]) { Flags = 2 };
        Text.Command((int)GapOperation.Reset);
        if ((Flags & BorderFlag) != 0)
        {
            window.Controls.Update(Control, c => c with { Width = (short)(c.Width - BorderReserve), StoredRectangle = null });
        }
        if (window.Controls.InitializeBitmaps(Control, resources, errors) != 0)
        {
            return -1;
        }
        if (TextLeft == 0 && TextTop == 0)
        {
            if (TextRight == 0 && TextBottom == 0)
            {
                TextArea = ControlRectangle();
            }
            var frames = ((Control.DrawFlags & GuiControls.InsetFlag) != 0 ? 1 : 0) + ((Control.DrawFlags & GuiControls.FrameFlag) != 0 ? 1 : 0);
            var margin = frames * 3;
            TextArea = GuiRectangles.Set(TextLeft + margin, TextTop + margin, TextRight - margin, TextBottom - margin);
            if (GuiRectangles.IsZero(Bounds))
            {
                Bounds = TextArea;
            }
        }
        Bounds = GuiRectangles.Offset(Bounds, dx, dy);
        TextArea = GuiRectangles.Offset(TextArea, dx, dy);
        window.Controls.Update(Control, c => c with { Left = (short)(c.Left + dx), Top = (short)(c.Top + dy), StoredRectangle = null });
        SelectedLine = 0;
        CaretLineStart = 0;
        CaretPosition = 0;
        Word90 = 0;
        Word92 = 0;
        WordList.Create(out var starts, LineCapacity);
        LineStarts = starts!;
        GuiLists.CreatePairList(out var heights, LineCapacity);
        LineHeights = heights!;
        GuiLists.CreateRecordList(out var records, (ushort)RecordCapacity);
        Records = records;
        GuiLists.CreatePointList(out var points, (ushort)PointCapacity);
        Points = points;
        return 0;
    }

    // the control's rectangle as the record keeps it (+0x1E): left, top and the inclusive right and bottom
    private GuiRectangle ControlRectangle()
    {
        var control = Control;
        return GuiRectangles.Set(control.Left, control.Top, control.Left + control.Width - 1, control.Top + control.Height - 1);
    }
}
