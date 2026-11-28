using System.Text;

namespace DarkSun.Core.Frontend;

// The layout of a menu and of the submenus below it, and the pass that gives every entry picture the recolour gate again.
public sealed partial class GuiMenu
{
    /// <summary>Menu flag bit 2: the entries are stacked one below the other; without it they run from left to right.</summary>
    public const ushort StackedFlag = 2;

    /// <summary>Menu flag bit 4: every entry is as wide as the widest glyph of the font times <see cref="EntryWidthChars"/>, not as wide as its text.</summary>
    public const ushort UniformWidthFlag = 4;

    /// <summary>The byte at +0x24: the entry width in characters when <see cref="UniformWidthFlag"/> is set.</summary>
    // UNCERTAIN: the name; the layout multiplies the widest glyph's width by it
    public byte EntryWidthChars { get; set; }

    /// <summary>
    /// The dword at +0x14: the window a top-level menu belongs to (set at the end of the layout when it was unset) or the menu a submenu hangs from (set by the parent's
    /// layout before the submenu's own).
    /// </summary>
    public object? Owner { get; set; }

    /// <summary>The dword at +0x18: the top-level menu above a submenu, null for a top-level menu.</summary>
    public GuiMenu? Root { get; set; }

    /// <summary>
    /// Lays the menu out. The menu's rectangle starts at (left, top); a right or bottom edge that is not negative is taken as given, a negative one is made from the
    /// entries (left + widest entry + 6, top + stacked heights + 4). The entries are placed from (left + 3, top + 2): a menu without <see cref="StackedFlag"/> runs them left
    /// to right with a gap of three spaces (a menu with <see cref="PlainFlag"/>; the width of a space is read only then), a stacked one top to bottom with 2 rows between; an
    /// entry is as wide as its text (or as <see cref="UniformWidthFlag"/> says) plus its ICON picture's width, as high as the font plus the picture's height. The second pass
    /// loads the MENU resource of every entry that has one and lays it out below the entry (in a menu with <see cref="PlainFlag"/>) or to the right of the menu (in any other),
    /// and gives the entries of a menu without <see cref="PlainFlag"/> the menu's inner width and the heights that fill it, the last one down to the menu's bottom edge.
    /// </summary>
    /// <param name="window">the window the menu belongs to, stored as <see cref="Owner"/> when the menu has no owner yet</param>
    /// <param name="left">the menu's left edge</param>
    /// <param name="top">the menu's top edge</param>
    /// <param name="right">the menu's right edge, or negative to size it from the entries</param>
    /// <param name="bottom">the menu's bottom edge, or negative to size it from the entries</param>
    /// <param name="metrics">the font and bitmap measures</param>
    /// <param name="resources">the ICON and MENU resource loader and the recolour gate</param>
    /// <param name="errors">the GUI error state a resource that did not load is reported to</param>
    /// <returns>0, or -1 when an ICON or MENU resource did not load, the gate refused a picture, or a submenu's layout failed</returns>
    // orig: sub_3711C exe 0x2C51C asm; tests: GuiMenuLayoutTests
    // C: every sum is a 16-bit word, every edge a signed one; the entry count is tested as an unsigned word. The first pass stores the entry's left and top before it looks at the
    // picture and stores the loaded picture before it tests it, so a failure leaves them in the record. The text's width is the sum of its glyph widths up to the first NUL and its
    // height the font's height, both zero for an empty name; with the plain flag the running width is the sum of the entries' widths and gaps, otherwise the widest entry and the
    // heights plus 2 each. A submenu's root is the menu itself when this menu has no owner yet (it is the top-level one) and this menu's root otherwise; its owner is this menu.
    // The entry rectangles of the second pass in a menu without the plain flag: left = menu left + 1, right = menu right - 1, top = menu top + 1 for the first entry (and when no
    // entry precedes it) and the previous entry's bottom + 1 otherwise; the bottom keeps the first pass's value except for the last entry (menu bottom - 1).
    // C: the gap between entries is read from a local that only the plain flag sets, so a menu that is neither plain nor stacked advances by the width plus stack residue; here that
    // residue is 0.
    // DIVERGENCE: the call that selects the text context (gfx_set_text_context with DS:A067) is the per-renderer font selection of replaced.csv and is not made; the call before each
    // message (sub_35944) only checks the stack (replaced.csv), and the error code word is not touched.
    // DIVERGENCE: the entry is read through the near item lookup (GetItem) without a null check; an entry beyond the count cannot occur here, as the loops stop at the count.
    // UNCERTAIN: the names of the flag bits (plain, stacked, uniform width) are read from this routine and the entry draw routine only.
    public int Layout(object? window, int left, int top, int right, int bottom, IGuiMenuMetrics metrics, IGuiResources resources, GuiErrorState errors)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentNullException.ThrowIfNull(errors);
        Bounds = Bounds with { Left = (short)left, Top = (short)top };
        var x = (short)(left + 3);
        var y = (short)(top + 2);
        if ((short)right >= 0)
        {
            Bounds = Bounds with { Right = (short)right };
        }
        if ((short)bottom >= 0)
        {
            Bounds = Bounds with { Bottom = (short)bottom };
        }
        short widest = 0;
        short stacked = 0;
        short gap = 0;
        if ((Flags & PlainFlag) != 0)
        {
            gap = (short)(metrics.GlyphWidth(0x20) * 3);
        }
        for (var index = 0; (ushort)_items.Count > index; index++)
        {
            var item = _items[index];
            item = item with { Bounds = item.Bounds with { Left = x, Top = y } };
            _items[index] = item;
            var name = NameBytes(item.Name);
            short textWidth = 0;
            short height = 0;
            if (name.Length != 0)
            {
                textWidth = (Flags & UniformWidthFlag) != 0 ? (short)(metrics.MaxGlyphWidth() * EntryWidthChars) : (short)metrics.TextWidth(name);
                height = (short)metrics.FontHeight;
            }
            if (item.BitmapId != 0)
            {
                var icon = resources.LoadBitmap(GuiControlTag.Icon, item.BitmapId);
                item = item with { Bitmap = icon };
                _items[index] = item;
                if (icon is null)
                {
                    errors.Message = $"ICON {(ushort)item.BitmapId}";
                    return -1;
                }
                if (resources.Prepare(icon) != 0)
                {
                    return -1;
                }
                textWidth = (short)(textWidth + metrics.BitmapWidth(icon, 0));
                height = (short)(height + metrics.BitmapHeight(icon, 0));
            }
            if ((Flags & PlainFlag) != 0)
            {
                widest = (short)(widest + (short)(textWidth + gap));
            }
            else
            {
                if (textWidth > widest)
                {
                    widest = textWidth;
                }
                stacked = (short)(stacked + (short)(height + 2));
            }
            _items[index] = item with { Bounds = item.Bounds with { Right = (short)(x + textWidth), Bottom = (short)(y + height) } };
            if ((Flags & StackedFlag) != 0)
            {
                y = (short)(y + (short)(height + 2));
            }
            else
            {
                x = (short)(x + (short)(textWidth + gap));
            }
        }
        if ((short)right < 0)
        {
            Bounds = Bounds with { Right = (short)(Bounds.Left + widest + 6) };
        }
        if ((short)bottom < 0)
        {
            Bounds = Bounds with { Bottom = (short)(Bounds.Top + stacked + 4) };
        }
        return LayoutSubmenus(window, resources, metrics, errors);
    }

    // the second pass: the submenus below the entries and, in a menu without the plain flag, the entries' rectangles filling the menu
    private int LayoutSubmenus(object? window, IGuiResources resources, IGuiMenuMetrics metrics, GuiErrorState errors)
    {
        var previous = -1;
        for (var index = 0; (ushort)_items.Count > index; index++)
        {
            var item = _items[index];
            if (item.SubmenuLink != 0)
            {
                var submenu = resources.LoadMenu(item.SubmenuLink);
                item = item with { Submenu = submenu };
                _items[index] = item;
                if (submenu is null)
                {
                    errors.Message = $"MENU {(ushort)item.SubmenuLink}";
                    return -1;
                }
                submenu.Root = Owner is null ? this : Root;
                submenu.Owner = this;
                var result = (Flags & PlainFlag) != 0
                    ? submenu.Layout(window, item.Bounds.Left, (short)(Bounds.Bottom + 1), -1, -1, metrics, resources, errors)
                    : submenu.Layout(window, (short)(Bounds.Right + 1), item.Bounds.Top, -1, -1, metrics, resources, errors);
                if (result == -1)
                {
                    return -1;
                }
            }
            if ((Flags & PlainFlag) == 0)
            {
                var edge = (index == 0 || previous < 0) ? Bounds.Top : _items[previous].Bounds.Bottom;
                var rectangle = item.Bounds with { Left = (short)(Bounds.Left + 1), Right = (short)(Bounds.Right - 1), Top = (short)(edge + 1) };
                if ((ushort)(_items.Count - 1) == index)
                {
                    rectangle = rectangle with { Bottom = (short)(Bounds.Bottom - 1) };
                }
                else
                {
                    previous = index;
                }
                _items[index] = _items[index] with { Bounds = rectangle };
            }
        }
        Owner ??= window;
        return 0;
    }

    /// <summary>
    /// Passes the picture of every entry that has one through the recolour gate, in the menu and in the submenus below it (depth first, each entry's picture before its
    /// submenu).
    /// </summary>
    /// <returns>0, or -1 when the gate refused a picture or a submenu answered -1 (which no path of the gate produces for a picture that exists)</returns>
    // orig: sub_37F78 exe 0x2D378 asm; tests: GuiMenuLayoutTests
    // C: the entries are read through menu_get_item (sub_374EA, mode 1) while the unsigned count is above the index; the picture is the far pointer at +0x0E, the submenu test is on
    // the dword at +0x12 and the submenu is the pointer at +0x16.
    // DORMANT: the -1 answers; the gate answers -1 only for a null bitmap, which is not tested here.
    // DIVERGENCE: an entry with a submenu link but no submenu (a null pointer in the original, which the recursion would dereference) is skipped.
    public int PrepareBitmaps(IGuiResources resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        for (var index = 0; (ushort)_items.Count > index; index++)
        {
            var item = _items[index];
            if (item.Bitmap is { } bitmap && resources.Prepare(bitmap) != 0)
            {
                return -1;
            }
            if (item.SubmenuLink != 0 && item.Submenu is { } submenu && submenu.PrepareBitmaps(resources) == -1)
            {
                return -1;
            }
        }
        return 0;
    }

    // the name as the original's buffer holds it: the characters up to the first NUL
    private static byte[] NameBytes(string name)
    {
        var bytes = Encoding.Latin1.GetBytes(name);
        var end = Array.IndexOf(bytes, (byte)0);
        return end < 0 ? bytes : bytes[..end];
    }
}
