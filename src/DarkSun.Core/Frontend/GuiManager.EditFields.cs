namespace DarkSun.Core.Frontend;

// The text boxes of a window reached by id: the three routines the screens use to give a box the keyboard, to put a text into it and to read its text back.
public sealed partial class GuiManager
{
    /// <summary>
    /// Gives the keyboard to the text box with an id in a window. A window without such a box leaves the lookup's error and nothing else happens.
    /// </summary>
    /// <param name="window">the window the box is in</param>
    /// <param name="id">the box's id</param>
    /// <returns>0 always</returns>
    // orig: sub_3D874 exe 0x32C74 matched; tests: GuiManagerEditFieldTests
    // C: the wrapper calls the activation by id (sub_3D837, GuiEboxHighlight.ActivateById), which has no answer, and returns 0.
    public int FocusEdit(GuiOpenWindow window, int id)
    {
        Services.Highlight.ActivateById(window, id, Services.Font, Draw, Services.Cursor.Page, Services.Errors);
        return 0;
    }

    /// <summary>
    /// Puts a text into the text box with an id in a window: the highlight is taken off the box, the text is loaded and laid out, the caret goes to the start and the box is drawn
    /// again with its caret.
    /// </summary>
    /// <param name="window">the window the box is in</param>
    /// <param name="id">the box's id</param>
    /// <param name="text">the new text; it ends at the first zero byte or at the end of the span</param>
    /// <returns>-1 when the window has no such box or the text could not be loaded or laid out; otherwise the box redraw's answer (0, or -1 when the editor failed)</returns>
    // orig: sub_3D896 exe 0x32C96 matched; tests: GuiManagerEditFieldTests
    // C: the steps are the box lookup (sub_357AE with the tag EBOX), the highlight removal (sub_3D610, GuiEboxHighlight.Remove: its answer is dropped), the text load and layout
    // (sub_3C73B, GuiEbox.SetText: nonzero is -1), the caret move to 0 (sub_3D733 with the long 0, so both of its words are 0 and they are equal: GuiEbox.MoveCaretWhenEqual, the
    // answer dropped), the caret draw (sub_3D406, GuiEboxHighlight.DrawCaret, the answer dropped) and the redraw (sub_3C4ED, GuiEbox.Redraw), whose answer is the result. The word
    // between the id and the text in the original's arguments is the high half of the id's dword and is not read.
    public int SetEditText(GuiOpenWindow window, int id, ReadOnlySpan<byte> text)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (window.FindEbox(id, Services.Errors) is not { } box)
        {
            return -1;
        }
        Services.Highlight.Remove(box);
        if (box.SetText(Services.Font, text) != 0)
        {
            return -1;
        }
        box.MoveCaretWhenEqual(Services.Font, 0, 0);
        Services.Highlight.DrawCaret(box, Services.Cursor.Page, Draw.Context, Draw.Shapes, Draw.Colors, Services.Errors);
        return box.Redraw(Draw, Services.Highlight, Services.Cursor.Page, Services.Errors);
    }

    /// <summary>
    /// Copies the text of the text box with an id in a window into a buffer.
    /// </summary>
    /// <param name="window">the window the box is in</param>
    /// <param name="id">the box's id</param>
    /// <param name="buffer">the destination; it must hold <paramref name="length"/> + 1 bytes</param>
    /// <param name="length">the most characters to copy</param>
    /// <returns>-1 when the window has no such box; otherwise the copy's answer (0, or -1 when the editor failed)</returns>
    // orig: sub_3D914 exe 0x32D14 matched; tests: GuiManagerEditFieldTests
    // C: the box lookup (sub_357AE with the tag EBOX) and the box's text copy (sub_3C7A4, GuiEbox.GetText) whose answer is returned; the length is a word.
    public int GetEditText(GuiOpenWindow window, int id, byte[] buffer, int length)
    {
        ArgumentNullException.ThrowIfNull(window);
        return window.FindEbox(id, Services.Errors) is { } box ? box.GetText(buffer, length) : -1;
    }
}
