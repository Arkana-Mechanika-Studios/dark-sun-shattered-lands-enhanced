namespace DarkSun.Core.Frontend;

/// <summary>
/// One entry of a menu control: its name, its rectangle relative to the window, flags, and the submenu it opens. The original keeps the entries as
/// variable-size records one after the other (a size word, the rectangle at +2..+9, a pointer pair at +0x12 and +0x16, flags at +0x1C, the name as a length
/// byte at +0x22 and text from +0x23); here they are typed.
/// </summary>
/// <param name="Name">the entry's text (one char per original byte)</param>
/// <param name="Bounds">left, top, right and bottom (inclusive) relative to the window's origin: the words at +2, +4, +6 and +8</param>
/// <param name="Flags">the word at +0x1C; <see cref="GuiMenu.UnselectableFlag"/> makes a hit report no entry</param>
/// <param name="SubmenuLink">the dword at +0x12; the hit test descends into the submenu only when it is not zero</param>
/// <param name="Submenu">the menu the dword at +0x16 points to</param>
/// <param name="CommandId">the word at +0x1A: the command the entry sends (the lookups by command and the hotkey search read it)</param>
/// <param name="Hotkey">the byte at +0x1E: the entry's hotkey character, 0 for none (compared case-folded)</param>
/// <param name="BitmapId">the dword at +0x0A: the id of the entry's picture, 0 for none (the entry draw routine tests it against zero)</param>
/// <param name="Bitmap">the host bitmap loaded for <paramref name="BitmapId"/> (the far pointer at +0x0E), or null</param>
// orig: the item record walked by menu_get_item sub_374EA exe 0x2C8EA and read by menu_hit_test sub_3790A exe 0x2CD0A
// The dword at +0x12 is the id of the entry's MENU resource and the one at +0x0A the id of its ICON resource: the layout (GuiMenu.Layout) loads them into +0x16 and +0x0E; the other routines only compare them with zero
public sealed record GuiMenuItem(string Name, GuiRectangle Bounds, ushort Flags = 0, uint SubmenuLink = 0, GuiMenu? Submenu = null, ushort CommandId = 0, byte Hotkey = 0, uint BitmapId = 0, object? Bitmap = null);

/// <summary>
/// A menu control: its rectangle, the entry whose submenu is open, and its entries. Positions are relative to the active window's origin.
/// </summary>
// orig: the menu record of menu_get_item sub_374EA exe 0x2C8EA and menu_hit_test sub_3790A exe 0x2CD0A: the rectangle at +0x0C..+0x12, the item count at +0x20, the open entry at +0x22, the items from +0x25
// UNCERTAIN: the names of the fields are read from these two routines; the rest of the record (colours, the parent link at +0x16 of the menu) belongs to the routines not ported yet
public sealed partial class GuiMenu
{
    /// <summary>The flag (bit 2 of an entry's flags) that makes the hit test answer "no entry" even over the entry's rectangle.</summary>
    // UNCERTAIN: the meaning (a separator or a disabled entry) is guessed from the hit test's use
    public const ushort UnselectableFlag = 4;

    private readonly List<GuiMenuItem> _items = [];

    /// <summary>The menu's rectangle (the words at +0x0C, +0x0E, +0x10 and +0x12: left, top, right, bottom).</summary>
    public GuiRectangle Bounds { get; set; }

    /// <summary>The dword at +8: the menu's id (<see cref="FindById"/> compares it with a word).</summary>
    public uint Id { get; set; }

    /// <summary>The word at +0x1C: the menu's flags; bit 1 says the entries are drawn flush with their rectangle and a "-" entry is text, not a separator.</summary>
    // UNCERTAIN: the name and the meaning of bit 1 are read from the entry draw routine sub_37612 (exe 0x2CA12) only
    public ushort Flags { get; set; }

    /// <summary>The word at +0x22: the entry whose submenu is open.</summary>
    public int Selected { get; set; }

    /// <summary>The entries, in the record's order.</summary>
    public IReadOnlyList<GuiMenuItem> Items => _items;

    /// <summary>Appends an entry.</summary>
    public void Add(GuiMenuItem item) => _items.Add(item);

    /// <summary>
    /// The entry at an index; with a mode other than 1 the entry's name is also copied out, as the original copies it into the caller's buffer.
    /// </summary>
    /// <param name="index">the entry, compared unsigned against the count</param>
    /// <param name="mode">1 to skip the name</param>
    /// <param name="name">the entry's name when the mode is not 1, otherwise null</param>
    /// <returns>the entry, or null when the index is beyond the count</returns>
    // orig: menu_get_item sub_374EA exe 0x2C8EA matched; tests: GuiMenuTests
    // C: the index is compared as an unsigned word (a negative index is null); the original walks the records by their size words from +0x25.
    // DIVERGENCE: an index equal to the count walks to the address after the last record and returns it (a pointer to whatever follows); here it is null,
    // as no entry exists there. The name is copied with the string copy sub_s0_2f2d (strcpy) into the buffer the caller named.
    public GuiMenuItem? GetItem(int index, int mode, out string? name)
    {
        name = null;
        if ((ushort)index >= _items.Count)
        {
            return null;
        }
        var item = _items[(ushort)index];
        if (mode != 1)
        {
            name = item.Name;
        }
        return item;
    }

    /// <summary>
    /// Finds the menu and the entry under the mouse. The index starts at -1; when the mouse is inside this menu's rectangle (offset by the window's origin,
    /// edges included) the menu is reported; the first entry whose rectangle holds the mouse ends the search with this menu and the entry's index (-1 for
    /// an unselectable entry); an entry that has a submenu link and is the open entry sends the search into its submenu.
    /// </summary>
    /// <param name="mouseX">the mouse position (DS:5396F9)</param>
    /// <param name="mouseY">the mouse position (DS:CE1D89)</param>
    /// <param name="windowX">the active window's origin (the word at +0x96 of the window record DS:C6FA1F)</param>
    /// <param name="windowY">the active window's origin (the word at +0x98)</param>
    /// <param name="hitMenu">set to the menu the mouse is in; left as it was when the mouse is in none</param>
    /// <param name="index">the entry under the mouse, or -1</param>
    /// <returns>0; -1 only if the search of a submenu answered -1, which no path of the routine produces</returns>
    // orig: menu_hit_test sub_3790A exe 0x2CD0A asm; tests: GuiMenuTests
    // C: every sum and comparison is signed 16-bit. The routine reads the mouse and the window origin from globals; they are parameters here. It is recursive:
    // a submenu is tested only for the entry that is the open one, after that entry's own rectangle failed.
    // DORMANT: the submenu's answer -1 is passed up, but the routine returns 0 on every path, so it never happens.
    // DIVERGENCE: an entry with a submenu link but no submenu (a null pointer in the original, which would then be dereferenced) is skipped.
    public int HitTest(int mouseX, int mouseY, int windowX, int windowY, ref GuiMenu? hitMenu, out int index)
    {
        index = -1;
        if (InsideWindowRectangle(Bounds, mouseX, mouseY, windowX, windowY))
        {
            hitMenu = this;
        }
        for (var entry = 0; (ushort)_items.Count > entry; entry++)
        {
            var item = _items[entry];
            if (InsideWindowRectangle(item.Bounds, mouseX, mouseY, windowX, windowY))
            {
                hitMenu = this;
                index = (item.Flags & UnselectableFlag) != 0 ? -1 : entry;
                return 0;
            }
            if (item.SubmenuLink != 0 && Selected == entry && item.Submenu is { } submenu
                && submenu.HitTest(mouseX, mouseY, windowX, windowY, ref hitMenu, out index) == -1)
            {
                return -1;
            }
        }
        return 0;
    }

    // the routine's four compares: window origin + the rectangle's edge against the mouse, left and right, top and bottom, all inclusive, 16-bit
    private static bool InsideWindowRectangle(GuiRectangle rectangle, int mouseX, int mouseY, int windowX, int windowY) =>
        !((short)(windowX + rectangle.Left) > (short)mouseX || (short)(windowX + rectangle.Right) < (short)mouseX
          || (short)(windowY + rectangle.Top) > (short)mouseY || (short)(windowY + rectangle.Bottom) < (short)mouseY);
}
