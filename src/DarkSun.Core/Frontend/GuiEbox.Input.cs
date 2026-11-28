using DarkSun.Core.Text;

namespace DarkSun.Core.Frontend;

// The input of a text box: a key, a click.
public sealed partial class GuiEbox
{
    private const int InsertCharacterOperation = (int)GapOperation.Insert;
    private const int FirstPrintable = 0x20;
    private const int LastPrintable = 0x7E;
    private const int PixelsPerRow = 320;
    private const int FirstBestX = 0x270F;
    private const int FirstBestY = 0xFDE8;
    private const int CaretMargin = 5;

    /// <summary>The height of the selected line (the first number of its pair), 0 for a line the list does not hold.</summary>
    // orig: the word at +0x04 + 4 * the selected line of the height list (+0x9C), which the activation, the key handler and the click read for the caret height
    // DIVERGENCE: a selected line at or above the list's capacity (64) reads past the list in the original; here its height is 0.
    public int SelectedLineHeight => HeightOf(SelectedLine);

    /// <summary>
    /// Handles a key: the cursor keys, the editing keys and the characters of the text. Keys that move or edit act on the text and then the box is laid out, drawn again and the caret
    /// placed and drawn; the modifier codes and Escape do nothing; Enter sends the box's command or, in a box of several lines, is a character.
    /// </summary>
    /// <param name="key">the key word (the BIOS key: scan code in the high byte, character in the low byte; the modifier codes are small numbers)</param>
    /// <param name="font">the active font the layout and the caret position are measured with</param>
    /// <param name="draw">the drawing context, cursor, colours and shape and text drawing</param>
    /// <param name="highlight">the highlight state of the box that has the keyboard; the pending command is set here</param>
    /// <param name="page">the drawing page (DS:A05D), for the caret</param>
    /// <param name="errors">the GUI error state the caret reports to</param>
    /// <returns>0 when the key was taken, 1 when it was not (up on the first line, down on the last, a character that is not printable), -1 when the editor, the layout or the caret failed</returns>
    // orig: ebox key sub_3CCE3 exe 0x320E3 asm (the 27-entry key table at 2BF9:0FAD and its jump table, read from the bytes); tests: GuiEboxInputTests
    // C: the pending command is cleared first. The keys are looked up as words: 0x0001..0x0080 (the powers of two), 0x011B (Escape) and 0x0801..0x0880 do nothing and answer 0; 0x0052 and
    // 0x0E08 (Backspace), 0x4B00 / 0x4D00 (left / right), 0x5300 (Delete), 0x4700 / 0x4F00 (Home / End: the gap moves by the whole capacity, which stops at the ends), 0x4800 / 0x5000 (up / down: the
    // caret goes to the start of the previous / next line, which is the position the move compares with itself) all go on to the redraw. A key that is not in the table, or Enter in a
    // box of several lines, is a character: the first one after the box was created empties the text (the replace word is cleared by the redraw step), a character below 0x20 or above
    // 0x7E other than line feed and carriage return answers 1, the others are inserted. The redraw step: the highlight is removed, the layout made again, the box drawn, the position of the caret
    // looked up into the caret cells, the caret height set from the selected line (9 when it is 0) and the caret drawn.
    // C: Enter in a box with flag 8 and a command ends the highlight and sets the pending command; in a box without flag 4 it does nothing; the cursor keys at the ends of the lines answer 1
    // before anything is done. The answers of the redraw and of the caret drawing are dropped; the layout's and the position lookup's are -1.
    // UNCERTAIN: what the codes 0x0001..0x0080, 0x0801..0x0880 and 0x0052 are (they look like modifier and state codes of the key packet, and 0x0052 like an Insert key without its scan code)
    public int HandleKey(int key, IGuiFontMetrics font, GuiDrawServices draw, GuiEboxHighlight highlight, int page, GuiErrorState errors)
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentNullException.ThrowIfNull(highlight);
        ArgumentNullException.ThrowIfNull(errors);
        highlight.PendingCommand = 0;
        var code = (ushort)key;
        var handled = false;
        switch (code)
        {
            case 0x0001 or 0x0002 or 0x0004 or 0x0008 or 0x0010 or 0x0020 or 0x0040 or 0x0080 or BiosKey.Escape:
            case 0x0801 or 0x0802 or 0x0804 or 0x0808 or 0x0810 or 0x0820 or 0x0840 or 0x0880:
                return 0;
            case 0x0052:
                handled = true;
                break;
            case BiosKey.Backspace:
                Text.Command((int)GapOperation.GrowGapStart);
                handled = true;
                break;
            case BiosKey.Left:
                Text.Command((int)GapOperation.GapLeft);
                handled = true;
                break;
            case BiosKey.Right:
                Text.Command((int)GapOperation.GapRight);
                handled = true;
                break;
            case BiosKey.Delete:
                Text.Command((int)GapOperation.GrowGapEnd);
                handled = true;
                break;
            case BiosKey.Home:
                Text.MoveGap(-Text.Capacity);
                handled = true;
                break;
            case BiosKey.End:
                Text.MoveGap(Text.Capacity);
                handled = true;
                break;
            case BiosKey.Up:
                if (SelectedLine == 0)
                {
                    return 1;
                }
                MoveCaretToLineStart(font, (ushort)(SelectedLine - 1));
                handled = true;
                break;
            case BiosKey.Down:
                if ((ushort)SelectedLine == (ushort)(LineStarts.Count - 1))
                {
                    return 1;
                }
                MoveCaretToLineStart(font, (ushort)(SelectedLine + 1));
                handled = true;
                break;
            case BiosKey.Enter:
                if ((Flags & EnterCommandFlag) != 0 && EnterCommand != 0)
                {
                    highlight.End(this);
                    highlight.PendingCommand = EnterCommand;
                    return 0;
                }
                if ((Flags & MultiLineFlag) == 0)
                {
                    return 0;
                }
                break;
        }
        if (!handled)
        {
            if (ScrollCache.ReplaceOnNextKey)
            {
                Text.Command((int)GapOperation.Reset);
            }
            var character = code & 0xFF;
            if (character != LineFeed && character != CarriageReturn && (character < FirstPrintable || character > LastPrintable))
            {
                return 1;
            }
            if (Text.Command(InsertCharacterOperation, character) != 0)
            {
                return -1;
            }
        }
        ScrollCache.ReplaceOnNextKey = false;
        highlight.Remove(this);
        if (Layout(font) != 0)
        {
            return -1;
        }
        Redraw(draw, highlight, page, errors);
        var result = PlaceCaret(font, highlight);
        if (result != 0)
        {
            return -1;
        }
        highlight.DrawCaret(this, page, draw.Context, draw.Shapes, draw.Colors, errors);
        return 0;
    }

    /// <summary>
    /// Handles a click at a point: the box takes the highlight when it does not have it, the caret goes to the character nearest to the point, and the box is drawn.
    /// </summary>
    /// <param name="x">the click's x</param>
    /// <param name="y">the click's y</param>
    /// <param name="font">the active font the layout and the caret position are measured with</param>
    /// <param name="draw">the drawing context, cursor, colours and shape and text drawing</param>
    /// <param name="highlight">the highlight state of the box that has the keyboard</param>
    /// <param name="page">the drawing page (DS:A05D), for the caret</param>
    /// <param name="errors">the GUI error state the caret reports to</param>
    /// <returns>the answer of the box's drawing</returns>
    // orig: ebox mouse click sub_3CFA9 exe 0x323A9 asm; tests: GuiEboxInputTests
    // C: the activation is made when the highlight has no box or another box (the pointer is tested, not the mode); the answers of the activation and of the placement are dropped.
    // DIVERGENCE: the original answers -1 first for a null box; the box here is the instance.
    public int Click(int x, int y, IGuiFontMetrics font, GuiDrawServices draw, GuiEboxHighlight highlight, int page, GuiErrorState errors)
    {
        ArgumentNullException.ThrowIfNull(highlight);
        if (!ReferenceEquals(highlight.Box, this))
        {
            highlight.Activate(this, font, draw, page, errors);
        }
        PlaceCaretAt(x, y, font, draw, highlight, page, errors, out _, out _, out _);
        return Redraw(draw, highlight, page, errors);
    }

    /// <summary>
    /// Moves the caret to the character nearest to a point: every position of the text is tried and the one whose distance (the horizontal distance plus 320 times the vertical one, measured
    /// from the middle of a caret-high line) is smallest wins; the caret is moved there, looked up and drawn.
    /// </summary>
    /// <param name="x">the point's x</param>
    /// <param name="y">the point's y</param>
    /// <param name="font">the active font the layout and the caret position are measured with</param>
    /// <param name="draw">the drawing context, cursor, colours and shape and text drawing</param>
    /// <param name="highlight">the highlight state of the box that has the keyboard (its target window and caret height are read)</param>
    /// <param name="page">the drawing page (DS:A05D), for the caret</param>
    /// <param name="errors">the GUI error state the caret reports to</param>
    /// <param name="line">the selected line after the move (the word at +0x8A)</param>
    /// <param name="lineStart">the first character of the caret's line after the move (+0x8C)</param>
    /// <param name="position">the caret's position after the move (+0x8E)</param>
    /// <returns>0 always</returns>
    // orig: sub_3D012 exe 0x32412 asm (the three out pointers are the caller's locals); tests: GuiEboxInputTests
    // C: the positions run from 0 to the length of the text inclusive (16-bit words, the length is capacity + first - last - 1). For each the place is looked up (its answer is dropped), the
    // horizontal distance is the absolute value of x minus the place's x and the vertical one the absolute value of y minus the place's y, minus the clip top of the highlight's window, plus
    // half the caret height (a signed division by 2): all 16-bit words whose absolute value keeps -32768. The distance is the first plus 320 times the second, as a 32-bit number; it is
    // compared with the best so far, which starts as 9999 + 65000. The branch that adds one to the chosen position when the previous best plus 5 is below the new distance can never run,
    // because the new distance is below the previous best there (DORMANT). The caret height is the one the activation or the last key set.
    // DIVERGENCE: with no target window the clip top is taken as 0 (the original reads the record at address 0).
    public int PlaceCaretAt(int x, int y, IGuiFontMetrics font, GuiDrawServices draw, GuiEboxHighlight highlight, int page, GuiErrorState errors, out int line, out int lineStart, out int position)
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(highlight);
        var clipTop = highlight.Target is GuiOpenWindow window ? window.Clip.Bounds.Top : 0;
        ushort best = 0;
        long bestX = FirstBestX;
        long bestY = FirstBestY;
        var length = (ushort)TextLength();
        for (ushort index = 0; index <= length; index++)
        {
            CharacterPosition(font, index, out var cx, out var cy);
            long distanceX = AbsoluteWord((short)(x - cx));
            long distanceY = AbsoluteWord((short)((short)(y - cy) - (short)clipTop + (short)(highlight.CaretHeight / 2))) * PixelsPerRow;
            if (distanceX + distanceY < bestX + bestY)
            {
                best = index;
                if (bestX + bestY + CaretMargin < distanceX + distanceY)
                {
                    best++;
                }
                bestX = distanceX;
                bestY = distanceY;
            }
            if (index == ushort.MaxValue)
            {
                break;
            }
        }
        MoveCaretWhenEqual(font, best, best);
        PlaceCaret(font, highlight, setHeight: false);
        highlight.DrawCaret(this, page, draw.Context, draw.Shapes, draw.Colors, errors);
        line = SelectedLine;
        lineStart = CaretLineStart;
        position = CaretPosition;
        return 0;
    }

    // up and down: the caret goes to the first character of a line
    private void MoveCaretToLineStart(IGuiFontMetrics font, ushort line)
    {
        var start = LineStarts[line];
        MoveCaretWhenEqual(font, start, start);
    }

    // the caret's place into the highlight's cells, and (with the height) the caret as high as the selected line
    private int PlaceCaret(IGuiFontMetrics font, GuiEboxHighlight highlight, bool setHeight = true)
    {
        var result = CharacterPosition(font, CaretPosition, out var cx, out var cy);
        highlight.CaretX = cx;
        highlight.CaretY = cy;
        if (result != 0)
        {
            return result;
        }
        if (setHeight)
        {
            highlight.SetCaretHeightFromSelectedLine(this);
        }
        return 0;
    }

    // the absolute value of a word the way "xor ax, dx; sub ax, dx" makes it: -32768 stays negative
    private static int AbsoluteWord(short value) => value < 0 ? (short)-value : value;
}
