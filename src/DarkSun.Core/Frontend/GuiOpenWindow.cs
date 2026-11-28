namespace DarkSun.Core.Frontend;

/// <summary>One entry of an accelerator table (ACCL resource): the key code it answers and the value it sends.</summary>
/// <param name="Key">the word at +1 of the 5-byte entry, compared with the low byte of the message's key word</param>
/// <param name="Command">the word at +3: stored into the request's word 1 (the command the key sends)</param>
// orig: the AccelEntry of sub_3BC4E (a reserved byte, then the id word and the value word)
// UNCERTAIN: the names Key and Command are read from the lookup (an id matched against a key byte, a value handed back); the reserved byte's role is unknown
public readonly record struct GuiAccelerator(ushort Key, short Command);

/// <summary>The keys of an accelerator table, in the resource's order.</summary>
// orig: the ACCL resource sub_3BC4E reads: a count word at +0x0C and the entries from +0x0E
public sealed record GuiAcceleratorTable(IReadOnlyList<GuiAccelerator> Entries);

/// <summary>
/// An open GUI window as the shortcut and drawing code sees it: its origin, its flag word, the controls it holds, and the resources that carry shortcuts
/// (menus and accelerator tables). The original keeps all of these as 30-byte resource entries after the window name inside the window record; here the
/// entries of one kind are kept in order, which is the only order the lookups depend on (each looks at one kind of entry).
/// </summary>
// orig: the window record read by sub_3ADC8, sub_3BC4E and window_draw_bitmap sub_3B8BA: the origin words at +0x96 and
// +0x98, the flags at +0x9E, the name length byte at +0xF2, the entry count at +0xF3, the entries (pointer at +0, tag at +4) from +0x105 + name length, 30 bytes each
// UNCERTAIN: the rest of the record (the next-window link at +0xEE, the colours, the frame) belongs to the routines not ported yet
public sealed partial class GuiOpenWindow(GuiControls controls)
{
    /// <summary>Flag bit 0x40 of the window flags: the window's buttons answer their hotkeys.</summary>
    public const ushort HotkeysFlag = 0x40;

    /// <summary>Flag bit 0x80 of the window flags: the window has accelerator tables to consult.</summary>
    public const ushort AcceleratorsFlag = 0x80;

    /// <summary>The window's id: the dword at +8 of its record, which the lookup of a window by id compares (see <see cref="GuiWindowList.Find"/>).</summary>
    // the dword at +8 of the window record, compared by the WIND branch of find_control (sub_357AE)
    public uint Id { get; set; }

    /// <summary>The window's origin, x: the word at +0x96.</summary>
    public int X { get; set; }

    /// <summary>The window's origin, y: the word at +0x98.</summary>
    public int Y { get; set; }

    /// <summary>The window flags: the word at +0x9E.</summary>
    public ushort Flags { get; set; }

    /// <summary>The window's message callback: the far pointer at +0xF5, which the dispatcher calls with every message (see <see cref="GuiDispatcher.Dispatch"/>).</summary>
    // orig: the dword at +0xF5 of the window record: set to the global handler DS:A11B when the window is created (sub_3617E), stored by sub_36BA7
    public Func<GuiMessage, int>? MessageCallback { get; set; }

    /// <summary>The callback at +0xF9, called with the window after its controls were drawn when it was opened; a nonzero result aborts the open.</summary>
    // orig: the dword at +0xF9 of the window record: cleared when the window is created (sub_3617E), stored by sub_36BD7, called by sub_364D8 after its control loop
    // UNCERTAIN: the name is read from where sub_364D8 calls it (after the loop over the window's controls); what the callbacks do belongs to the screens that set them
    public Func<GuiOpenWindow, int>? AfterControlsCallback { get; set; }

    /// <summary>The callback at +0xFD, called with the window before its controls were drawn when it was opened; a nonzero result aborts the open.</summary>
    // orig: the dword at +0xFD of the window record: cleared when the window is created (sub_3617E), stored by sub_36C07, called by sub_364D8 before its control loop
    // UNCERTAIN: see AfterControlsCallback
    public Func<GuiOpenWindow, int>? BeforeControlsCallback { get; set; }

    /// <summary>The window's controls (the BUTN and other entries).</summary>
    public GuiControls Controls { get; } = controls ?? throw new ArgumentNullException(nameof(controls));

    /// <summary>The window's MENU entries, in order.</summary>
    public List<GuiMenu> Menus { get; } = [];

    /// <summary>The window's ACCL entries, in order.</summary>
    public List<GuiAcceleratorTable> Accelerators { get; } = [];
}

/// <summary>
/// The window a resolved shortcut belongs to: the lookups store the window they matched in (a global of the original) and the message poll reads it back
/// to route the command.
/// </summary>
// orig: the dword DS:B1B224 (mechanic_item_N_b1b224), stored by sub_3ADC8, sub_3BC4E and sub_38303
// UNCERTAIN: the name and role are read from the writers; the dispatcher (GuiDispatcher) reads it; the poll sub_35C75 (exe 0x2B075), the other reader, is not ported yet
public sealed class GuiKeyTarget
{
    /// <summary>The window of the last matched shortcut, or null.</summary>
    public GuiOpenWindow? Window { get; set; }
}
