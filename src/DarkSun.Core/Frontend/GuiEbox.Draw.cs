using DarkSun.Core.Text;

namespace DarkSun.Core.Frontend;

public sealed partial class GuiEbox
{
    private const int FrameMode = 3;

    /// <summary>
    /// Draws the text box unless its window is hidden: the drawing context is set to the box's text area inside the window, the highlight is taken off, and, when the first visible
    /// line changed since the last drawing, the control's frame is drawn again; then the visible lines are drawn one below the other, the caret is drawn, and the context is put back.
    /// </summary>
    /// <param name="draw">the drawing context, cursor, colours and shape and text drawing</param>
    /// <param name="highlight">the highlight state of the box that has the keyboard</param>
    /// <param name="page">the drawing page (DS:A05D), for the caret</param>
    /// <param name="errors">the GUI error state the caret reports to</param>
    /// <returns>0, or -1 when the editor failed to copy a line out (the context and the cursor are then left as they were set)</returns>
    // orig: ebox redraw sub_3C4ED exe 0x318ED asm; tests: GuiEboxDrawTests
    // C: a box in a hidden window (window flag 4) draws nothing and does not touch the context. Otherwise the context is saved, the clip list is the text area moved by the window's origin
    // and cut to the window's clip, the origin is the window's and the software cursor is erased (when the pages agree). The frame is drawn (mode 3) only when the box has lines and the
    // first visible line differs from the cache the layout clears; the cache then takes the line. The ink is GUI colour slot 5 in font entry 0xFD, entry 0 transparent. The lines are
    // visited from the first to the last visible one (unsigned compares); the start and length of each come from the line starts (the last line runs to the end of the text, the
    // others to the next start); a line of no characters draws nothing; each is copied out of the editor and drawn at the text area's left edge, then the pen goes down by the line's
    // height. After the lines the caret is drawn (GuiEboxHighlight.DrawCaret), the cursor drawn again and the context restored.
    // C: the line's text is passed to the original's printf-like draw routine as its format string, so a '%' in the text would be read as a conversion there; the text here is drawn as it is.
    // DIVERGENCE: the font colour entries are set with each line (IGuiTextPainter.DrawText); the original sets them once before the lines, also when there are none. The line buffer of the
    // original holds 256 bytes; here it is as long as the line.
    public int Redraw(GuiDrawServices draw, GuiEboxHighlight highlight, int page, GuiErrorState errors)
    {
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentNullException.ThrowIfNull(highlight);
        ArgumentNullException.ThrowIfNull(errors);
        var window = Window ?? throw new InvalidOperationException("The text box has no window.");
        if ((window.Flags & GuiOpenWindow.HiddenFlag) != 0)
        {
            return 0;
        }
        var saved = new SavedDrawContext();
        draw.Context.Save(saved);
        var clip = new GuiRegion();
        clip.SetToRectangle(TextArea);
        GuiRegion.Translate(clip, window.X, window.Y, clip);
        GuiRegion.Intersect(clip, window.Clip, clip);
        draw.Context.LoadClip(clip);
        draw.Context.SetOrigin(window.X, window.Y);
        draw.Cursor.EraseIfPagesAgree();
        highlight.Remove(this);
        var first = 0;
        var last = 0;
        short y = 0;
        if (LineHeights.Count != 0)
        {
            y = (short)TextTop;
            VisibleRange(out first, out last);
            if ((short)first != ScrollCache.FirstLine)
            {
                ScrollCache.FirstLine = (short)first;
                window.Controls.DrawFrame(Control, FrameMode, draw.Colors, draw.Shapes, draw.Text);
            }
        }
        if (LineHeights.Count != 0)
        {
            // the lines
            for (var line = (ushort)first; line <= (ushort)last; line++)
            {
                var start = (ushort)LineStarts[line];
                var isLast = (ushort)(LineStarts.Count - 1) == line;
                var length = (ushort)(isLast ? TextLength() - start : LineStarts[line + 1] - LineStarts[line]);
                if (length != 0)
                {
                    var transfer = new GapTransfer(start, length, new byte[length + 1]);
                    if (Text.Command((int)GapOperation.CopyOut, 0, transfer) != 0)
                    {
                        return -1;
                    }
                    draw.Text.DrawText(TextLeft, y, GuiControls.CaptionInkIndex, draw.Colors[5], transfer.Data.AsSpan(0, length));
                }
                y = (short)(y + HeightOf(line));
            }
        }
        highlight.DrawCaret(this, page, draw.Context, draw.Shapes, draw.Colors, errors);
        draw.Cursor.DrawIfPagesAgree();
        draw.Context.Restore(saved);
        return 0;
    }

    /// <summary>
    /// Moves the selected line back by a number of lines when the result is a line of the box, forgets the line the last drawing started at, and draws the box.
    /// </summary>
    /// <param name="count">how many lines to go back</param>
    /// <param name="draw">the drawing context, cursor, colours and shape and text drawing</param>
    /// <param name="highlight">the highlight state of the box that has the keyboard</param>
    /// <param name="page">the drawing page (DS:A05D), for the caret</param>
    /// <param name="errors">the GUI error state the caret reports to</param>
    // orig: sub_3D774 exe 0x32B74 asm; tests: GuiEboxDrawTests
    // C: the new line is the selected line minus the count, a 16-bit word; it is taken when it is not negative (signed) and the line list's count is above it (unsigned); otherwise the
    // selection stays. The cache is cleared either way, so the redraw draws the frame again. The answer of the redraw is dropped (the routine is void).
    public void ScrollBack(int count, GuiDrawServices draw, GuiEboxHighlight highlight, int page, GuiErrorState errors)
    {
        var line = (short)(SelectedLine - count);
        if (line >= 0 && (ushort)LineHeights.Count > (ushort)line)
        {
            SelectedLine = line;
        }
        ScrollCache.FirstLine = -1;
        Redraw(draw, highlight, page, errors);
    }

    // the number of characters of the text: the capacity less the gap (the editor's first, last and capacity words)
    private int TextLength() => (ushort)(Text.First + Text.Capacity - 1 - Text.Last);
}
