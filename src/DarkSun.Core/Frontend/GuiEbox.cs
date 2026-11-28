namespace DarkSun.Core.Frontend;

/// <summary>
/// The line table of a text box (an EBOX control): the layout pass records, for every line, the index of its first character (a word list at +0x98) and
/// its height (a pair list at +0x9C whose pairs hold the height in both coordinates), and the box keeps the geometry that selects which lines show. Only the
/// fields the ported routines read are modelled; the text itself is the gap buffer of GuiEbox.Text.cs, and the layout that fills the lists is GuiEbox.Layout.cs.
/// </summary>
// orig: the text box record of the layout (GuiEbox.Layout): +0x84 padding, +0x88 height, +0x8A selected line (the caret's line), +0x98 and +0x9C the line lists
// UNCERTAIN: the names TextTop, TextBottom and SelectedLine are read from how sub_3C48D and sub_3D7B9 use the words, not from a trace of the box's creation
public sealed partial class GuiEbox(WordList lineStarts, PairList lineHeights)
{
    /// <summary>The first-character index of every line (the word list at +0x98).</summary>
    public WordList LineStarts { get; private set; } = lineStarts;

    /// <summary>The height of every line (the pair list at +0x9C, read from the first coordinate of each pair).</summary>
    public PairList LineHeights { get; private set; } = lineHeights;

    /// <summary>The top edge of the text area (the word at +0x84); the line scan starts its running height from it and compares the running height with <see cref="TextBottom"/>.</summary>
    // UNCERTAIN: the earlier names Padding and Height (a margin and a height) are what the line scan makes of the top and bottom edges: it adds the heights to the top and stops at the bottom
    public int TextTop { get; set; }

    /// <summary>The bottom edge of the text area (the word at +0x88).</summary>
    public int TextBottom { get; set; }

    /// <summary>The earlier name of <see cref="TextTop"/>, kept for the differential host, whose state key is "padding".</summary>
    public int Padding
    {
        get => TextTop;
        set => TextTop = value;
    }

    /// <summary>The earlier name of <see cref="TextBottom"/>, kept for the differential host.</summary>
    public int Height
    {
        get => TextBottom;
        set => TextBottom = value;
    }

    /// <summary>The word at +0x8A: the line of the current selection, the first line of the visible range.</summary>
    public int SelectedLine { get; set; }

    /// <summary>
    /// Adds up the heights of the lines from <paramref name="first"/> to <paramref name="last"/> inclusive, clamped to the lines the layout recorded.
    /// </summary>
    /// <param name="first">the first line; a negative value counts as 0</param>
    /// <param name="last">the last line, an unsigned word: one beyond the last recorded line (or a negative value) counts as the last recorded line</param>
    /// <param name="total">the sum as a 16-bit word; 0 when no line is recorded or the range is empty</param>
    /// <returns>0 always</returns>
    // orig: sub_3C48D exe 0x3188D asm; tests: GuiEboxTests
    // C: first is compared signed (jge), last unsigned (jae), the loop counter against last unsigned (jbe), so a first above last adds nothing; the sum wraps at 16 bits.
    public int SumLineHeights(int first, int last, out int total)
    {
        total = 0;
        int count = LineHeights.Count;
        if (count == 0)
        {
            return 0;
        }
        var from = (short)first < 0 ? 0 : (ushort)first;
        var to = (ushort)last;
        if ((ushort)(count - 1) < to)
        {
            to = (ushort)(count - 1);
        }
        for (var line = from; line <= to; line++)
        {
            total = (ushort)(total + LineHeights[line].X);
        }
        return 0;
    }

    /// <summary>
    /// The first and last lines that show fully: the selected line is the first, and every following line joins as long as the heights from the selected line
    /// down to it, plus <see cref="TextTop"/>, still fit <see cref="TextBottom"/>. The last line is the first line when not even the next line fits.
    /// </summary>
    /// <param name="first">the selected line</param>
    /// <param name="last">the last line that fits</param>
    // orig: sub_3D7B9 exe 0x32BB9 matched; tests: GuiEboxTests
    // C: the sum and the comparison are 16-bit signed ints; the loop runs over every recorded line after the first (it does not stop at the first line that
    // does not fit, which only matters when a height is negative) and the count is compared unsigned against the loop counter.
    // DIVERGENCE: a selected line at or above the list's capacity (64) reads past the list in the original; here its height is 0.
    public void VisibleRange(out int first, out int last)
    {
        int padding = (short)TextTop;
        first = (short)SelectedLine;
        int running = HeightOf(first);
        last = first;
        for (var line = (short)(first + 1); (ushort)LineHeights.Count > (ushort)line; line++)
        {
            running = (short)(running + HeightOf(line));
            if (!((short)TextBottom < (short)(running + padding)))
            {
                last = line;
            }
        }
    }

    private int HeightOf(int line) => (uint)line < PairList.FixedCapacity ? LineHeights[line].X : 0;
}
