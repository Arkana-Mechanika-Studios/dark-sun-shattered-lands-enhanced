namespace DarkSun.Core.Frontend;

// The rest of the text box record: the words the creation, the drawing and the window builder read. The record holds a control sub-record (the flags, draw flags and
// rectangle of every control, from +0x1A); here that sub-record is the box's EBOX control in its window's control list.
public sealed partial class GuiEbox
{

    /// <summary>A text box that has not been created yet: its lists are empty placeholders until <see cref="Create"/> makes them.</summary>
    public GuiEbox() : this(EmptyWordList(), EmptyPairList())
    {
    }

    /// <summary>The window the box belongs to (the dword at +0x0C), or null.</summary>
    // orig: +0x0C, stored by sub_3C7EE (its fourth argument); sub_3C4ED reads the window's flags, origin and clip from it
    public GuiOpenWindow? Window { get; set; }

    /// <summary>The id of the box's EBOX control in its window: the box's own control sub-record (flags +0x1A, draw flags +0x1C, rectangle +0x1E) is that record.</summary>
    // DIVERGENCE: the original keeps the sub-record inside the box record; here it is a record of the window's control list, so the box finds it by its id
    public int ControlId { get; set; }

    /// <summary>The capacity asked for the line lists (the word at +0x10): both the starts and the heights are created with it.</summary>
    // orig: +0x10; sub_3C7EE passes it to the word list and the pair list constructors, which ignore it (both are 64 long)
    // UNCERTAIN: the name
    public int LineCapacity { get; set; }

    /// <summary>The capacity asked for the record list (the word at +0x12).</summary>
    // orig: +0x12; UNCERTAIN: the name and what the records are
    public int RecordCapacity { get; set; }

    /// <summary>The capacity asked for the point list (the word at +0x14).</summary>
    // orig: +0x14; UNCERTAIN: the name and what the points are
    public int PointCapacity { get; set; }

    /// <summary>The size of the text buffer in bytes (the word at +0x16).</summary>
    // orig: +0x16; the allocation of sub_3C7EE and the editor's capacity (+0x6E)
    public int TextSize { get; set; }

    /// <summary>The box's flags (the word at +0x96): bit 1 says the box has a border and reserves room for it.</summary>
    // orig: +0x96; sub_3C7EE takes 14 columns off the right edge when bit 1 is set
    // UNCERTAIN: the name; 14 is the width of the scroll bar a bordered box is guessed to reserve
    public ushort Flags { get; set; }

    /// <summary>The bottom edge of the box's bounds (the word at +0x80); <see cref="Left"/>, <see cref="Top"/> and <see cref="Right"/> are the other three.</summary>
    // orig: +0x80
    public int Bottom { get; set; }

    /// <summary>The right edge of the text area (the word at +0x86); <see cref="TextLeft"/> (+0x82), <see cref="TextTop"/> (+0x84) and <see cref="TextBottom"/> (+0x88) are the other three.</summary>
    // orig: +0x86
    public int TextRight { get; set; }

    /// <summary>The words at +0x90 and +0x92, which the creation clears and nothing ported reads.</summary>
    // UNCERTAIN: the names and use
    public int Word90 { get; set; }

    /// <inheritdoc cref="Word90"/>
    public int Word92 { get; set; }

    /// <summary>The record list (the pointer at +0xA0), created with <see cref="RecordCapacity"/>.</summary>
    public RecordList? Records { get; set; }

    /// <summary>The point list (the pointer at +0xA4), created with <see cref="PointCapacity"/>.</summary>
    public PointList? Points { get; set; }

    /// <summary>The box's bounds as a rectangle: the words at +0x7A, +0x7C, +0x7E and +0x80.</summary>
    public GuiRectangle Bounds
    {
        get => new(Left, Top, Right, Bottom);
        set => (Left, Top, Right, Bottom) = (value.Left, value.Top, value.Right, value.Bottom);
    }

    /// <summary>
    /// The text area as a rectangle: the words at +0x82, +0x84, +0x86 and +0x88 (left, top, right, bottom). The text starts at its left edge and the lines at its top;
    /// <see cref="TextTop"/> and <see cref="TextBottom"/> are its top and bottom edges.
    /// </summary>
    public GuiRectangle TextArea
    {
        get => new(TextLeft, TextTop, TextRight, TextBottom);
        set => (TextLeft, TextTop, TextRight, TextBottom) = (value.Left, value.Top, value.Right, value.Bottom);
    }

    private GuiControls ControlList => Window?.Controls ?? throw new InvalidOperationException("The text box has no window, so its control record cannot be found.");

    /// <summary>The box's control record (flags, draw flags and rectangle) in its window.</summary>
    public GuiControlRecord Control =>
        ControlList.Find(GuiControlTag.Ebox, ControlId) ?? throw new InvalidOperationException($"The window has no EBOX control {ControlId}.");

    private static WordList EmptyWordList()
    {
        WordList.Create(out var list, 0);
        return list!;
    }

    private static PairList EmptyPairList()
    {
        GuiLists.CreatePairList(out var list, 0);
        return list!;
    }
}
