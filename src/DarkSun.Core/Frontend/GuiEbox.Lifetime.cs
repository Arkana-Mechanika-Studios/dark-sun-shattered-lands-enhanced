using DarkSun.Core.Text;

namespace DarkSun.Core.Frontend;

// The flag bits of the box (the word at +0x96), the word the Enter key sends, and the two routines that bracket the life of a box after its creation: the full draw and the destruction.
public sealed partial class GuiEbox
{
    /// <summary>Flag bit 2 of <see cref="Flags"/>: the box can take the keyboard (the highlight can be activated on it).</summary>
    // UNCERTAIN: the name; only the highlight activation (sub_3D152) tests it
    public const ushort SelectableFlag = 2;

    /// <summary>Flag bit 4 of <see cref="Flags"/>: the Enter key is a character of the text (a box of several lines).</summary>
    // UNCERTAIN: the name; read from the key handler (sub_3CCE3), which inserts the character when the bit is set and ignores Enter when it is clear
    public const ushort MultiLineFlag = 4;

    /// <summary>Flag bit 8 of <see cref="Flags"/>: the Enter key ends the editing and sends <see cref="EnterCommand"/> (when that is set).</summary>
    // UNCERTAIN: the name; read from the key handler (sub_3CCE3)
    public const ushort EnterCommandFlag = 8;

    /// <summary>Flag bit 0x8000 of <see cref="Flags"/>: the highlight is on this box (set by the activation, cleared when the highlight ends).</summary>
    public const ushort ActiveFlag = 0x8000;

    /// <summary>The command the Enter key sends when <see cref="EnterCommandFlag"/> is set (the word at +0x18 of the box record, before the control sub-record).</summary>
    // orig: +0x18, read by the key handler sub_3CCE3 (GuiEbox.HandleKey), which stores it in the pending-command cell DS:A12B
    // UNCERTAIN: the name; the template that sets it is not read
    public ushort EnterCommand { get; set; }

    /// <summary>
    /// Draws the box as a control: its frame (the control's draw routine in mode 3) and then the box itself (<see cref="Redraw"/>).
    /// </summary>
    /// <param name="draw">the drawing context, cursor, colours and shape and text drawing</param>
    /// <param name="highlight">the highlight state of the box that has the keyboard</param>
    /// <param name="page">the drawing page (DS:A05D), for the caret</param>
    /// <param name="errors">the GUI error state the caret reports to</param>
    /// <returns>0, or -1 when the frame or the redraw failed</returns>
    // orig: ebox draw sub_3CA51 exe 0x31E51 asm; tests: GuiEboxLifetimeTests
    // C: the control's drawing sub-record (+0x1A) is drawn with mode 3 first; a nonzero answer of either step is -1.
    // DIVERGENCE: the original answers -1 first for a null box; the box here is the instance.
    public int Draw(GuiDrawServices draw, GuiEboxHighlight highlight, int page, GuiErrorState errors)
    {
        ArgumentNullException.ThrowIfNull(draw);
        var window = Window ?? throw new InvalidOperationException("The text box has no window.");
        if (window.Controls.DrawFrame(Control, FrameMode, draw.Colors, draw.Shapes, draw.Text) != 0)
        {
            return -1;
        }
        return Redraw(draw, highlight, page, errors) != 0 ? -1 : 0;
    }

    /// <summary>
    /// Destroys the box: the highlight is ended first when it is on this box; the text buffer and the four lists are released; the control's pictures are released; and, when this
    /// was the box the highlight belonged to, the highlight forgets it and its window.
    /// </summary>
    /// <param name="highlight">the highlight state of the box that has the keyboard</param>
    /// <param name="free">called with each picture of the control that is released (the host's memory release); may be null</param>
    /// <returns>0, or -1 when ending the highlight failed</returns>
    // orig: ebox destroy sub_3CA96 exe 0x31E96 matched; tests: GuiEboxLifetimeTests
    // C: the highlight is ended only when the box is the highlight's (the pointers are compared); each of the five blocks (the editor's text at +0x6A, the line starts, the line heights,
    // the record list and the point list) is released only when its pointer is set, and the pointer is cleared; the control is released (sub_38ACF, GuiControls.ReleaseBitmaps); the
    // highlight's box and window are cleared when the box is still the highlight's (it always is after the first step, since ending the highlight does not clear them when it was not on).
    // DIVERGENCE: the original answers -1 first for a null box; the box here is the instance. The memory is the runtime's (replaced.csv sub_3FB3C): the blocks are replaced by the empty
    // placeholders a box has before it is created, and the editor by an empty one (the original clears only the pointer, so its capacity and gap words stay).
    public int Destroy(GuiEboxHighlight highlight, Action<object>? free = null)
    {
        ArgumentNullException.ThrowIfNull(highlight);
        var window = Window ?? throw new InvalidOperationException("The text box has no window.");
        if (ReferenceEquals(highlight.Box, this) && highlight.End(this) != 0)
        {
            return -1;
        }
        Text = new GapBuffer([]);
        LineStarts = EmptyWordList();
        LineHeights = EmptyPairList();
        Records = null;
        Points = null;
        if (window.Controls.ReleaseBitmaps(Control, free) != 0)
        {
            return -1;
        }
        if (ReferenceEquals(highlight.Box, this))
        {
            highlight.Target = null;
            highlight.Box = null;
        }
        return 0;
    }
}
