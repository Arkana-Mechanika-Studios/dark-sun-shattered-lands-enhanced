using System.Text;

namespace DarkSun.Core.Frontend;

/// <summary>
/// What the mouse is over when a menu entry is drawn: the object under the mouse and the entry of it, and the word the draw routine tests for the value 1.
/// </summary>
/// <param name="Target">the object under the mouse (the dword at DS:A14F); the entry shows the hover colour only when it is the menu being drawn</param>
/// <param name="Index">the entry under the mouse (the word at DS:A157)</param>
/// <param name="Flag">the word at DS:048017, which must be 1 for the hover colour</param>
// UNCERTAIN: the role of the word at DS:048017 is not traced (the draw routine is its only reader found; it reads like "the mouse button is down")
public readonly record struct GuiMenuHover(object? Target, int Index, int Flag);

public sealed partial class GuiMenu
{
    /// <summary>Menu flag bit 1: entries sit flush with their rectangle, and an entry whose text starts with "-" is shown as text.</summary>
    public const ushort PlainFlag = 1;

    /// <summary>Entry flag bit 4: the entry is disabled (drawn in the disabled colour).</summary>
    public const ushort DisabledFlag = 4;

    /// <summary>
    /// Draws one entry of the menu: its text (an underlined-by-colour hotkey when the entry's hotkey is the text's first character), a separator for a text
    /// that starts with "-", and its picture.
    /// </summary>
    /// <param name="index">the entry, compared unsigned against the count; an index beyond the entries draws nothing</param>
    /// <param name="mode">1 draws the entry in the selected colour and picks the picture's frame 1 (or 0 when it has no such frame); the other values the frame of that number when the picture has it</param>
    /// <param name="hover">the mouse state: the hover colour is used when the mouse is over this entry</param>
    /// <param name="screenRight">the right edge of the screen (the word at DS:D2A1F5): above 319 a separator is two pixels thick</param>
    /// <param name="colors">the GUI colours: slot 4 selected, slot 5 normal, slot 6 disabled</param>
    /// <param name="shapes">the line, point and bitmap drawing</param>
    /// <param name="text">the text drawing and measure</param>
    /// <returns>0 always</returns>
    // orig: menu_draw_item sub_37612 exe 0x2CA12 asm; tests: GuiMenuDrawTests
    // C: every position is a 16-bit int. The text goes to (left + 3, top + 2) of the entry, to (left, top) when the menu has the plain flag; the colour is the
    // disabled slot 6 for a disabled entry, else slot 4 when the mode is 1 or the mouse is over the entry (the same menu, the same index, flag word 1), else slot
    // 5; an entry with a submenu that is the menu's open entry is also slot 4. The hotkey is highlighted only when it equals the first character of the text:
    // then the text is split in the empty part before it, the one character in slot 4 and the rest (in the entry colour at the same line, to the right of the
    // character, whose width moves the pen). A separator is a row of points (one-pixel thickness) or short lines of the thickness at the middle row
    // (top + (bottom - top) >> 1) from the menu's left edge + 1 to its right edge, every second thickness-wide step. The picture is drawn last.
    // The text is drawn with the font colour map entry 0 transparent and entry 0xFD set to the colour (IGuiTextPainter.DrawText), as the format "%C%C%s" does.
    // DORMANT: when the text is empty the original's second length test (before the separator test) sends it to the text path, which has nothing to draw.
    // DIVERGENCE: the original reads the entry through the near item lookup, which for an index equal to the count returns the address after the last entry;
    // here that index draws nothing. A picture that is set (its id is not zero) but not loaded is not drawn (the original reads the frame count through the null
    // pointer).
    // VERIFIED: differential gui-menu-v1, 544 of 544 equal against the original.
    public int DrawItem(int index, int mode, GuiMenuHover hover, int screenRight, GuiColors colors, IGuiWidgetPainter shapes, IGuiTextPainter text)
    {
        ArgumentNullException.ThrowIfNull(colors);
        ArgumentNullException.ThrowIfNull(shapes);
        ArgumentNullException.ThrowIfNull(text);
        if (GetItem(index, 0, out var name) is not { } item)
        {
            return 0;
        }
        var bytes = Encoding.Latin1.GetBytes(name ?? "");
        if (bytes.Length != 0)
        {
            var plain = (Flags & PlainFlag) != 0;
            int x = plain ? (short)item.Bounds.Left : (short)(item.Bounds.Left + 3);
            int y = plain ? (short)item.Bounds.Top : (short)(item.Bounds.Top + 2);
            int color;
            if ((item.Flags & DisabledFlag) != 0)
            {
                color = colors[6];
            }
            else if (mode == 1)
            {
                color = colors[4];
            }
            else
            {
                color = ReferenceEquals(hover.Target, this) && (ushort)hover.Index == (ushort)index && hover.Flag == 1 ? colors[4] : colors[5];
                if (item.SubmenuLink != 0 && Selected == index)
                {
                    color = colors[4];
                }
            }
            if (bytes[0] == (byte)'-' && !plain)
            {
                DrawSeparator(item, screenRight, color, shapes);
            }
            else
            {
                DrawText(item, bytes, x, y, color, colors, text);
            }
        }
        if (item.BitmapId != 0 && item.Bitmap is { } bitmap)
        {
            var frame = shapes.FrameCount(bitmap) < (short)mode ? 0 : (short)mode;
            shapes.DrawBitmap(item.Bounds.Left, item.Bounds.Top, 0, bitmap, frame);
        }
        return 0;
    }

    // the row of points or short lines at the middle row of the entry
    private void DrawSeparator(GuiMenuItem item, int screenRight, int color, IGuiWidgetPainter shapes)
    {
        var thickness = (short)screenRight > 0x13F ? 2 : 1;
        var middle = (short)(item.Bounds.Top + ((short)(item.Bounds.Bottom - item.Bounds.Top) >> 1));
        var right = (short)Bounds.Right;
        for (var x = (short)(Bounds.Left + 1); right > x; x = (short)(x + thickness * 2))
        {
            if (thickness == 1)
            {
                shapes.Point(x, middle, color);
            }
            else
            {
                var end = (short)(thickness + x - 1);
                shapes.Line(x, middle, (short)(right - 1) > end ? end : (short)(right - 1), middle, color);
            }
        }
    }

    // the text of the entry in one piece, or in three when the hotkey is its first character
    private static void DrawText(GuiMenuItem item, byte[] bytes, int x, int y, int color, GuiColors colors, IGuiTextPainter text)
    {
        if (item.Hotkey == 0)
        {
            text.DrawText(x, y, GuiControls.CaptionInkIndex, (short)color, bytes);
            return;
        }
        int before = bytes.Length, key = 0, after = 0;
        if (item.Hotkey == bytes[0])
        {
            before = 0;
            key = 1;
            after = bytes.Length - 1;
        }
        if (before != 0)
        {
            var part = bytes.AsSpan(0, before);
            text.DrawText(x, y, GuiControls.CaptionInkIndex, (short)color, part);
            x = (short)(x + text.TextWidth(part));
        }
        if (key != 0)
        {
            var part = bytes.AsSpan(before, key);
            text.DrawText(x, y, GuiControls.CaptionInkIndex, colors[4], part);
            x = (short)(x + text.TextWidth(part));
        }
        if (after != 0)
        {
            text.DrawText(x, y, GuiControls.CaptionInkIndex, (short)color, bytes.AsSpan(before + key, after));
        }
    }
}
