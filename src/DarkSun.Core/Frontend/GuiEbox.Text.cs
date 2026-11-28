using DarkSun.Core.Text;

namespace DarkSun.Core.Frontend;

/// <summary>
/// The cell the text box layout and drawing share: the first visible line the last drawing used. Every box of the GUI uses the one cell, as the original keeps
/// it in one word of its data segment; the layout sets it to -1, which makes the next drawing repaint the box.
/// </summary>
// orig: the word DS:80F382 (mechanic_item_N_80f382): written -1 by the layout (GuiEbox.Layout), sub_3C7EE and sub_3D774, and compared with the first visible line by sub_3C4ED
// UNCERTAIN: the name; the drawing routine sub_3C4ED (not ported) compares it with the first line of the visible range and repaints the control when they differ
public sealed class GuiEboxScrollCache
{
    /// <summary>The first visible line the last drawing used, or -1 when the box has to be drawn again.</summary>
    public short FirstLine { get; set; } = -1;

    /// <summary>
    /// Whether the text of the box that was just created is replaced by the first key typed into it: the creation sets the word, the key handler empties the editor before it
    /// inserts the character and clears the word.
    /// </summary>
    // orig: the word 6460FF of the overlay manager's data segment (mechanic_item_6460ff): set to 1 by the box creation sub_3C7EE (GuiEbox.Create), tested and cleared by the key handler sub_3CCE3 (exe 0x320E3)
    // UNCERTAIN: the name; read from the handler's use (operation 8, the editor reset, before the first insert)
    public bool ReplaceOnNextKey { get; set; }
}

public sealed partial class GuiEbox
{
    /// <summary>The text of the box: a gap buffer, the record at +0x6A (the original's "text queue").</summary>
    // orig: the editor record at +0x6A of the box that every text_queue_operation call of the box routines takes (GapBuffer.Command)
    public GapBuffer Text { get; set; } = new([]);

    /// <summary>The cell the drawing and the layout share (DS:80F382); the GUI hands every box the same one.</summary>
    public GuiEboxScrollCache ScrollCache { get; set; } = new();

    /// <summary>The left edge of the box (the word at +0x7A).</summary>
    // orig: +0x7A; the layout wraps at right - left - 1 (the recorder (not published) reads the four words 0x7A..0x80 as the bounds)
    // UNCERTAIN: the name; read from the layout's wrap width and the oracle capture's bounds
    public int Left { get; set; }

    /// <summary>The top edge of the box (the word at +0x7C).</summary>
    // orig: +0x7C; sub_3D29B adds it to the height of the lines above a character
    public int Top { get; set; }

    /// <summary>The right edge of the box (the word at +0x7E).</summary>
    // orig: +0x7E
    public int Right { get; set; }

    /// <summary>The word at +0x82: where the text starts horizontally, the x of the first character of a line.</summary>
    // orig: +0x82; the x that sub_3D29B starts the sum of the glyph widths from
    // UNCERTAIN: the name
    public int TextLeft { get; set; }

    /// <summary>The index of the first character of the caret's line (the word at +0x8C).</summary>
    // orig: +0x8C, stored by the layout (GuiEbox.Layout)
    // UNCERTAIN: the name; no reader traced
    public int CaretLineStart { get; set; }

    /// <summary>The caret's position in the text (the word at +0x8E): the number of characters before it.</summary>
    // orig: +0x8E, stored by the layout (GuiEbox.Layout)
    // UNCERTAIN: the name; no reader traced
    public int CaretPosition { get; set; }

    /// <summary>
    /// Copies the box's text into a buffer: up to <paramref name="length"/> characters from the start of the text, then a NUL. The original names it "queue
    /// text", but the operation it sends (5) is the editor's copy-out.
    /// </summary>
    /// <param name="destination">the buffer; it must hold <paramref name="length"/> + 1 bytes</param>
    /// <param name="length">the most characters to copy</param>
    /// <returns>0, or -1 when the editor reports a failure (it never does)</returns>
    // orig: ui_queue_text sub_3C7A4 exe 0x31BA4 matched (builds {start 0, length, buffer} and sends operation 5 to the editor record at +0x6A); tests: GuiEboxTextTests
    // UNCERTAIN: the original's name says the text is queued; the record it builds is the one GapBuffer's copy-out reads (start, length, destination), which fits "get text"
    // C: the length is a word
    public int GetText(byte[] destination, int length)
    {
        var transfer = new GapTransfer(0, (ushort)length, destination);
        return Text.Command((int)GapOperation.CopyOut, 0, transfer) != 0 ? -1 : 0;
    }

    /// <summary>
    /// Replaces the box's text with a NUL-ended string (the editor's load puts the gap at the start) and lays the box out again.
    /// </summary>
    /// <param name="font">the active font the layout measures with</param>
    /// <param name="text">the text; it ends at the first zero byte or at the end of the span</param>
    /// <returns>0, or -1 when the load or the layout fails</returns>
    // orig: ebox set text sub_3C73B exe 0x31B3B asm; tests: GuiEboxTextTests
    // DIVERGENCE: the original answers -1 first when the box pointer is null; a box here is the instance the method is called on, so that path does not exist.
    public int SetText(IGuiFontMetrics font, ReadOnlySpan<byte> text)
    {
        var length = text.IndexOf((byte)0);
        if (length < 0)
        {
            length = text.Length;
        }
        var transfer = new GapTransfer(0, (ushort)length, text[..length].ToArray());
        if (Text.Command((int)GapOperation.Load, 0, transfer) != 0)
        {
            return -1;
        }
        return Layout(font) != 0 ? -1 : 0;
    }

    /// <summary>
    /// Moves the caret to a position, and lays the box out, but only when two words are equal; otherwise nothing happens.
    /// </summary>
    /// <param name="font">the active font the layout measures with</param>
    /// <param name="position">the position (a word); the editor's move-to command takes it zero-extended</param>
    /// <param name="check">the word it is compared with</param>
    /// <returns>0 when the words differ; otherwise the layout's answer (0, or -1 on failure)</returns>
    // orig: sub_3D733 exe 0x32B33 asm (operation 0xF on the editor record, then the layout); tests: GuiEboxTextTests
    // UNCERTAIN: why callers pass the same value twice and what the second word is; the compare is the routine's whole condition
    // C: the compare is on 16-bit words; the editor's answer to the move is ignored and the layout's is returned.
    public int MoveCaretWhenEqual(IGuiFontMetrics font, int position, int check)
    {
        if ((short)position != (short)check)
        {
            return 0;
        }
        Text.Command((int)GapOperation.MoveTo, (ushort)position);
        return Layout(font);
    }
}
