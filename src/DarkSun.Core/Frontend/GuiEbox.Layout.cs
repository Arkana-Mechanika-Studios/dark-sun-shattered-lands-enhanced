using DarkSun.Core.Text;

namespace DarkSun.Core.Frontend;

public sealed partial class GuiEbox
{
    private const byte CarriageReturn = 0x0D;
    private const byte LineFeed = 0x0A;
    private const byte Space = 0x20;
    private const ushort NoPosition = 0xFFFF;
    private const ushort EmptyLineHeight = 7;

    /// <summary>
    /// Breaks the box's text into lines. The line table is rebuilt: <see cref="LineStarts"/> gets the index of the first character of every line and
    /// <see cref="LineHeights"/> the line's height. A character that does not fit the width (the right edge less the left edge less 1, spaces counted like any
    /// character) breaks the line before it, or, when a complete word precedes the word it ends, before that word; CR and LF break the line and start the next
    /// with themselves. The caret's line, the first character of that line and the caret position are stored for the drawing.
    /// </summary>
    /// <param name="font">the active font: a zero height or a zero glyph width fails the layout</param>
    /// <returns>0, or -1 when a list is full (64 lines), the editor fails, or the font gives a zero height or width</returns>
    // orig: ebox_layout sub_3C1E2 exe 0x315E2 asm (the near entry 2BF9:0252); tests: GuiEboxLayoutTests, EboxWrapReplayTests (oracle/contracts/ebox-wrap-186.json: the
    // original's line starts and heights for one script text at width 228)
    // C: the sums and tests are 16-bit words: the width test (x + glyph above the limit), the line height tests and the loop (index below the text length) are unsigned; the
    // caret tests (word start against the caret position) are signed. The word start and the previous word start use 0xFFFF for "none". The width and height routines are called
    // for every character that is not CR or LF, the height first, so a font with a zero height fails on the first printable character. The glyph width of a CR or LF is
    // never read; the glyph variable is only used on the paths that run for other characters.
    // C: the word state is cleared by every break (even a break before a character in the middle of a word), so the characters of a long word after a break start a new
    // "word" at the first of them. The word that was moved to the new line is not tracked as a word: a second overflow in it breaks before the character.
    // C: the caret line moves to the next line when the break moves the word that contains the caret, which is decided by the word start and the caret position.
    // UNCERTAIN: the roles of the caret cells stored at +0x8A, +0x8C and +0x8E are read from the code (the line of the caret, the first character of that line, and the position
    // of the caret); the readers (the drawing routine sub_3C4ED) are not ported.
    public int Layout(IGuiFontMetrics font)
    {
        ArgumentNullException.ThrowIfNull(font);
        ushort lineHeight = 0;
        ushort x = 0;
        ushort line = 0;
        ushort glyph = 0;
        ushort wordStart = NoPosition;
        ushort previousWordStart = NoPosition;
        ushort wordWidth = 0;
        var inWord = false;
        ushort caretLine = 0;
        ushort caretLineStart = 0;
        ushort caretPosition = 0;
        ushort caretTarget = 0;
        var limit = (ushort)(Right - Left - 1);
        var transfer = new GapTransfer(0, 1, new byte[2]);
        LineStarts.ResetCount();
        LineHeights.ResetCount();
        if (LineStarts.Set(0, 0) != 0)
        {
            return -1;
        }
        var length = (ushort)(Text.First + Text.Capacity - 1 - Text.Last);
        for (ushort index = 0; index < length; index++)
        {
            transfer.Start = index;
            if (Text.Command((int)GapOperation.CopyOut, 0, transfer) != 0)
            {
                return -1;
            }
            var character = transfer.Data[0];
            var lineBreak = character is CarriageReturn or LineFeed;
            if (!lineBreak)
            {
                var height = (ushort)font.FontHeight;
                if (height == 0)
                {
                    return -1;
                }
                if (height > lineHeight)
                {
                    lineHeight = height;
                }
                glyph = (ushort)font.GlyphWidth((sbyte)character);
                if (glyph == 0)
                {
                    return -1;
                }
            }
            if (lineBreak || (ushort)(x + glyph) > limit)
            {
                if (lineHeight == 0)
                {
                    lineHeight = EmptyLineHeight;
                }
                ushort nextStart;
                if (lineBreak)
                {
                    x = 0;
                    nextStart = index;
                }
                else if (previousWordStart == NoPosition || wordStart == NoPosition)
                {
                    x = glyph;
                    nextStart = index;
                }
                else
                {
                    x = (ushort)(wordWidth + glyph);
                    nextStart = wordStart;
                    if ((short)wordStart <= (short)caretPosition && (short)caretPosition < (short)index)
                    {
                        caretLine = (ushort)(line + 1);
                    }
                }
                if (LineStarts.Set((ushort)(line + 1), (short)nextStart) != 0 || LineHeights.Set(line, (short)lineHeight) != 0)
                {
                    return -1;
                }
                line++;
                lineHeight = 0;
                wordStart = NoPosition;
                previousWordStart = NoPosition;
                wordWidth = 0;
                inWord = false;
            }
            else
            {
                x = (ushort)(x + glyph);
                wordWidth = (ushort)(wordWidth + glyph);
                if (inWord)
                {
                    if (character == Space)
                    {
                        previousWordStart = wordStart;
                        wordStart = NoPosition;
                        inWord = false;
                    }
                }
                else if (character != Space)
                {
                    wordStart = index;
                    wordWidth = glyph;
                    inWord = true;
                }
            }
            if ((ushort)(Text.First - 1) == index)
            {
                caretTarget = (ushort)(index + 1);
                caretLine = line;
                caretLineStart = (ushort)LineStarts[line];
                caretPosition = (ushort)(index + 1);
            }
            if (index == caretTarget)
            {
                caretLine = line;
                caretLineStart = (ushort)LineStarts[line];
                caretPosition = index;
            }
        }
        SelectedLine = (short)caretLine;
        CaretLineStart = (short)caretLineStart;
        CaretPosition = (short)caretPosition;
        if (lineHeight == 0)
        {
            lineHeight = EmptyLineHeight;
        }
        if (LineHeights.Set(line, (short)lineHeight) != 0)
        {
            return -1;
        }
        ScrollCache.FirstLine = -1;
        return 0;
    }

    /// <summary>
    /// The place of a character of the text on the box: its x (the text's left edge plus the widths of the printable characters before it on its line) and the y
    /// of its line (the heights of the visible lines down to it plus the box's top). Nothing is found for a character whose line is not in the visible range.
    /// </summary>
    /// <param name="font">the active font</param>
    /// <param name="offset">the index of the character (an unsigned word)</param>
    /// <param name="x">the x, or 0 when the character is not on a visible line</param>
    /// <param name="y">the y, or, when the character is not on a visible line, the sum of the heights from the first visible line to its line</param>
    /// <returns>0, or -1 when the editor fails or a printable character has no width</returns>
    // orig: sub_3D29B exe 0x3269B asm (its original name is not known; it is the screen place of a character); tests: GuiEboxLayoutTests
    // C: the line is the last one that starts at or before the offset (the scan compares the starts with the offset as unsigned words and stops at the first start above
    // it; it runs for as many lines as the height list holds). The visible range is sub_3D7B9 and the sum sub_3C48D; the sum is stored in y before the range test, so
    // an invisible line leaves it there. A sum of 0 is replaced by the font height. y is (sum, or the font height) - (padding - top) + padding, 16-bit; the glyph
    // sum adds the width of every character from the line start up to (not including) the offset whose signed byte is within 0x20..0x7E, and a zero width fails.
    // UNCERTAIN: the roles of the words at +0x7C, +0x82 and +0x84 (top, text left, padding) are read from this routine and the layout
    public int CharacterPosition(IGuiFontMetrics font, int offset, out short x, out short y)
    {
        ArgumentNullException.ThrowIfNull(font);
        x = 0;
        y = 0;
        var target = (ushort)offset;
        var count = (ushort)LineHeights.Count;
        ushort line = 0;
        if (line < count)
        {
            do
            {
                if ((ushort)LineStarts[line] > target)
                {
                    break;
                }
                line++;
            }
            while (line < count);
        }
        if (line != 0)
        {
            line--;
        }
        VisibleRange(out var first, out var last);
        if (SumLineHeights(first, line, out var total) != 0)
        {
            return -1;
        }
        y = (short)total;
        if (line < (ushort)first || line > (ushort)last)
        {
            return 0;
        }
        if (y == 0)
        {
            y = (short)font.FontHeight;
        }
        y = (short)(y - (short)(TextTop - Top));
        x = (short)TextLeft;
        y = (short)(y + TextTop);
        var transfer = new GapTransfer(0, 1, new byte[2]);
        for (var index = (ushort)LineStarts[line]; index < target; index++)
        {
            transfer.Start = index;
            if (Text.Command((int)GapOperation.CopyOut, 0, transfer) != 0)
            {
                return -1;
            }
            var character = (sbyte)transfer.Data[0];
            if (character is >= 0x20 and <= 0x7E)
            {
                var width = (ushort)font.GlyphWidth(character);
                if (width == 0)
                {
                    return -1;
                }
                x = (short)(x + width);
            }
        }
        return 0;
    }
}
