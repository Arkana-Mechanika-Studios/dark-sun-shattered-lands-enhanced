namespace DarkSun.Core.Frontend;

// The parts of the window record the clipping, the builder and the drawing of the controls read: the clip region, the window rectangle, the window's own control sub-record
// and the resource entries.
public sealed partial class GuiOpenWindow
{
    /// <summary>Flag bit 4 of the window flags: the window is hidden and nothing in it is drawn.</summary>
    public const ushort HiddenFlag = 4;

    /// <summary>
    /// The window's clip region: the part of the screen the window shows, which the clip pass computes (GuiWindowClips) and the controls draw through. The 138 bytes at +0x0C of
    /// the window record, which end where the origin words (+0x96, +0x98) begin.
    /// </summary>
    // orig: the region at +0x0C of the window record (sub_3E94B / sub_3E983 take the window pointer + 0x0C for it), read and written by the window clip pass sub_35ECE (GuiWindowClips) and the control draw routines
    public GuiRegion Clip { get; } = new();

    /// <summary>The window's rectangle in window coordinates: the words at +0xA6, +0xA8, +0xAA and +0xAC (the clip pass copies it and moves it by the origin).</summary>
    // orig: +0xA6..+0xAC of the window record, set by the window builder sub_3617E (GuiWindowList.Build) to (0, 0, width, height)
    // UNCERTAIN: the name; the right and bottom edges are the window's width and height as the builder stores them, not width - 1
    public GuiRectangle Frame { get; set; }

    /// <summary>
    /// The window's own control sub-record: its flags (+0xA2), draw flags (+0xA4), size (+0xBE and +0xC0) and background pictures (+0xC2..). The window is initialised like a
    /// control by the builder; the draw flag 2 makes its buttons use the second colour set.
    /// </summary>
    // orig: the sub-record at +0xA2 of the window record that sub_3617E passes to the widget initialiser sub_38591 and whose word at +0xA4 it tests; the window and the control
    // records share the layout of that part
    // UNCERTAIN: the tag WIND is the window's own; the record is not one of the window's controls
    public GuiControlRecord Body { get; set; } = new(GuiControlTag.Window, 0, 0, 0, 0, 0);

    /// <summary>The window's resource entries, in the order of the window template: the controls, menus, accelerator tables and text boxes the builder loads.</summary>
    // orig: the 30-byte entries after the window name, from +0x105 + the length of the name, their number at +0xF3
    public List<GuiWindowEntry> Entries { get; } = [];
}

/// <summary>One resource entry of a window record: what the window template names and what the builder works out for it.</summary>
/// <param name="Tag">the kind of resource (the dword at +4: "ACCL", "APFM", "BUTN", "MENU" or "EBOX")</param>
/// <param name="Id">the resource id (the dword at +8)</param>
// orig: the 30-byte entry of the window record that the window builder sub_3617E (GuiWindowList.Build) walks: the resource pointer at +0, the tag at +4, the id at +8, four words of the template at +0x0C..+0x12,
// four words the builder stores at +0x14..+0x1A and a flag word at +0x1C
public sealed class GuiWindowEntry(string tag, uint id)
{
    /// <summary>The kind of resource.</summary>
    public string Tag { get; } = tag ?? throw new ArgumentNullException(nameof(tag));

    /// <summary>The resource id.</summary>
    public uint Id { get; } = id;

    /// <summary>The loaded resource (the dword at +0): a control record, a menu, an accelerator table or a text box.</summary>
    public object? Resource { get; set; }

    /// <summary>The position the template gives (the word at +0x0C): a control's left edge, a menu's left edge.</summary>
    public short Left { get; set; }

    /// <summary>The word at +0x0E: a control's top edge, a menu's top edge.</summary>
    public short Top { get; set; }

    /// <summary>The word at +0x10: a menu's right edge (negative: sized from its entries).</summary>
    public short Right { get; set; }

    /// <summary>The word at +0x12: a menu's bottom edge (negative: sized from its entries).</summary>
    public short Bottom { get; set; }

    /// <summary>What the builder stores at +0x14..+0x1A: a menu's bounds or a text box's text area (left, top, right, bottom).</summary>
    public GuiRectangle Result { get; set; }

    /// <summary>The word at +0x1C; the bit 0x8000 makes the clip pass skip a menu entry.</summary>
    // UNCERTAIN: the meaning of the bit (read from the clip pass only); nothing ported sets it
    public ushort Flags { get; set; }
}
