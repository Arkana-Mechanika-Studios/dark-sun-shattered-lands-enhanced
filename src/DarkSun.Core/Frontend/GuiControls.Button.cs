using System.Text;

namespace DarkSun.Core.Frontend;

public sealed partial class GuiControls
{
    private const ushort RoundOrSquare = RoundButtonFlag | SquareButtonFlag;

    /// <summary>The window state (the low five bits of its flags) from which a button draws: lower states mean the window is not shown yet.</summary>
    public const int ShownWindowState = 8;

    // the colour slots the button look picks from
    private const int SlotDark = 0;
    private const int SlotSelected = 4;
    private const int SlotNormal = 5;
    private const int SlotDisabled = 6;
    private const int SlotPressed = 9;

    /// <summary>
    /// Initialises a button: it takes its window and position, works out its right and bottom edges, loads its pictures (the background ones and the icon), and places the icon and
    /// the label inside it according to the alignment bits of its status word.
    /// </summary>
    /// <param name="control">the button record of this window</param>
    /// <param name="window">the window the button belongs to (stored at +0x54)</param>
    /// <param name="left">the button's left edge</param>
    /// <param name="top">the button's top edge</param>
    /// <param name="resources">the resource loader and recolour gate</param>
    /// <param name="metrics">the measures of the GUI font, the space glyph and the icon</param>
    /// <param name="errors">the GUI error state a picture that did not load is reported to</param>
    /// <returns>0, or -1 when a picture did not load or the gate refused it (the placement is kept)</returns>
    // orig: button init sub_3A1D3 exe 0x2F5D3 asm; tests: GuiButtonInitTests
    // C: every sum is a 16-bit word and the halves are arithmetic shifts. The label (its length byte and characters) is copied to a local buffer with a NUL after it before anything else.
    // A round or square button (draw flag 4 or 8) is 7 x 7 plus, with a label, twice the space glyph's width and the label's width on the right; any other button is its size words
    // wide and high. The inner area is the rectangle pulled in by 2 on each side, by 1 more for the frame (draw flag 1) and for the inset panel (2), and by 2 more when both are set.
    // The centre column is left + half the width - 1 (one less again for an odd width), the centre row top + half the height. Status bits 8-9 place the icon horizontally and
    // bits 10-11 vertically (0 the outer edge, 1 the inner one, 3 flush right or bottom, 2 centred, an odd icon size putting the extra pixel left or up); bits 4-5 and 6-7 place the
    // label the same way (centred without the odd-size correction), except in a round or square button, where the label starts 6 + min(2 space widths, 4) from the left and 3 rows
    // below the top less half the font's height. The pictures are loaded in the order background, second picture, icon; the icon's failure message is "ICON " and its id as an
    // unsigned word. An icon is placed only when it has an id; a label only when it has text.
    // DIVERGENCE: the record keeps the inclusive right and bottom edges as the width and height (right - left + 1); the original keeps the edges apart from the size words at
    // +0x28 and +0x2A, which it leaves as loaded (the size words are read by this routine only for the buttons that are not round or square).
    // DIVERGENCE: the call that precedes the error message (sub_35944) only checks the stack (replaced.csv).
    // The word at +0x54 is called Callback in the record (GuiControls.Place stores its third argument there); the window builder (GuiWindowList.Build) passes the window to both Place and this routine,
    // and the draw routine reads the word as the window, so it is the window.
    public int InitializeButton(GuiControlRecord control, GuiOpenWindow window, int left, int top, IGuiResources resources, IGuiMenuMetrics metrics, GuiErrorState errors)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentNullException.ThrowIfNull(metrics);
        ArgumentNullException.ThrowIfNull(errors);
        var index = IndexOfRecord(control);
        var label = LabelBytes(control);
        var hasLabel = label.Length != 0;
        var round = (control.DrawFlags & RoundOrSquare) != 0;
        left = (short)left;
        top = (short)top;
        short right, bottom;
        if (round)
        {
            right = (short)(left + 6);
            if (hasLabel)
            {
                right = (short)(right + (short)(metrics.GlyphWidth(0x20) * 2) + (short)metrics.TextWidth(label));
            }
            bottom = (short)(top + 6);
        }
        else
        {
            right = (short)(left + control.Width - 1);
            bottom = (short)(top + control.Height - 1);
        }
        control = control with { Callback = window, Left = left, Top = top, StoredRectangle = null };
        if (round)
        {
            control = control with { Width = (short)(right - left + 1), Height = (short)(bottom - top + 1), StoredRectangle = null };
        }
        _controls[index] = control;
        if (InitializeBitmaps(control, resources, errors) != 0)
        {
            return -1;
        }
        control = _controls[index];
        if (control.IconId != 0)
        {
            var icon = resources.LoadBitmap(GuiControlTag.Icon, control.IconId);
            control = control with { Icon = icon };
            _controls[index] = control;
            if (icon is null)
            {
                errors.Message = $"{GuiControlTag.Icon} {(ushort)control.IconId}";
                return -1;
            }
            if (resources.Prepare(icon) != 0)
            {
                return -1;
            }
        }
        var width = (short)(right - left);
        var centreX = (short)(left + (width >> 1) - 1);
        if ((width & 1) != 0)
        {
            centreX--;
        }
        var centreY = (short)(top + ((short)(bottom - top) >> 1));
        var innerLeft = (short)(left + 2);
        var innerRight = (short)(right - 2);
        var innerTop = (short)(top + 2);
        var innerBottom = (short)(bottom - 2);
        var frame = (control.DrawFlags & FrameFlag) != 0;
        var inset = (control.DrawFlags & InsetFlag) != 0;
        if (frame)
        {
            (innerLeft, innerRight, innerTop, innerBottom) = Shrink(innerLeft, innerRight, innerTop, innerBottom, 1);
        }
        if (inset)
        {
            (innerLeft, innerRight, innerTop, innerBottom) = Shrink(innerLeft, innerRight, innerTop, innerBottom, 1);
        }
        if (frame && inset)
        {
            (innerLeft, innerRight, innerTop, innerBottom) = Shrink(innerLeft, innerRight, innerTop, innerBottom, 2);
        }
        if (control.IconId != 0)
        {
            var icon = control.Icon!;
            control = control with
            {
                IconX = PlaceIcon((control.Status >> 8) & 3, left, innerLeft, innerRight, centreX, metrics.BitmapWidth(icon, 0)),
                IconY = PlaceIcon((control.Status >> 10) & 3, top, innerTop, innerBottom, centreY, metrics.BitmapHeight(icon, 0)),
            };
        }
        if (hasLabel)
        {
            if (round)
            {
                var space = (short)(metrics.GlyphWidth(0x20) * 2);
                control = control with
                {
                    LabelX = (short)(left + 6 + (space < 4 ? space : 4)),
                    LabelY = (short)(top + 3 - (metrics.FontHeight >> 1)),
                };
            }
            else
            {
                var textWidth = (short)metrics.TextWidth(label);
                control = control with
                {
                    LabelX = PlaceLabel((control.Status >> 4) & 3, left, innerLeft, innerRight, centreX, textWidth),
                    LabelY = PlaceLabel((control.Status >> 6) & 3, top, innerTop, innerBottom, centreY, (short)metrics.FontHeight),
                };
            }
        }
        _controls[index] = control;
        return 0;
    }

    /// <summary>
    /// Draws a button in a mode: the control is drawn through <see cref="DrawFrame"/> (a round or square button, or any button in the hover mode), the icon in the frame and the colour
    /// its state picks, and the label. The software cursor is taken off the screen around each drawing in the hover mode. Nothing is drawn while the window is below the shown state.
    /// </summary>
    /// <param name="control">the button record of this window</param>
    /// <param name="mode">0 normal, 1 pressed, 2 the hover mode (the control's own mode is 1 when it is under the mouse, 0 otherwise; the cursor is hidden around the drawing), any other value: see the remarks</param>
    /// <param name="underMouse">the control under the mouse (the dword DS:A14F), or null</param>
    /// <param name="draw">the drawing context, cursor, colours and shape and text drawing</param>
    /// <returns>0, or -1 when the frame could not be drawn (the cursor is then left erased and the context not restored)</returns>
    // orig: button draw sub_3A5F6 exe 0x2F9F6 asm; tests: GuiButtonDrawTests
    // C: a window whose state (low five flag bits) is below 8 draws nothing at all. Otherwise the context is saved, the clip list is the window's and the origin the window's. The
    // frame is drawn when the button is round or square or the mode is 2. The look: with status bit 2 the icon frame is 2 and the ink GUI colour 6 (colour 0 with the control flag 0x2000);
    // otherwise mode 0 gives frame 0 and the ink 5 (0 for a button with the inset draw flag, 6 for one with the control flag 0x2000 only), mode 1 frame 1 and the ink 4; status bit 0 then
    // makes it frame 3 and ink 9. The icon's frame is cut to 0 when the icon has fewer frames than the number (a frame number equal to the count is accepted). The label is drawn in the ink
    // with colour entry 0 transparent, as the format "%C%C%s" does; the bitmap, the label and the frame each hide the cursor in the hover mode.
    // BUG (changed): a mode other than 0, 1 and 2 (3, the normal look of DrawControl) with status bit 2 clear leaves the frame number and the ink unset in the original (stack and register residue)
    // until status bit 0 sets them; here they are taken as for mode 0.
    // UNCERTAIN: the mode meanings follow the colour test only.
    // DIVERGENCE: a button without a window throws; the hover test compares the tag and id (the original compares the record pointers).
    public int DrawButton(GuiControlRecord control, int mode, GuiControlRecord? underMouse, GuiDrawServices draw)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(draw);
        var window = control.Callback as GuiOpenWindow ?? throw new InvalidOperationException("The button has no window.");
        if ((window.Flags & 0x1F) < ShownWindowState)
        {
            return 0;
        }
        var hover = mode == 2;
        var saved = new SavedDrawContext();
        draw.Context.Save(saved);
        draw.Context.LoadClip(window.Clip);
        draw.Context.SetOrigin(window.X, window.Y);
        var look = hover ? (underMouse is not null && underMouse.Tag == control.Tag && underMouse.Id == control.Id ? 1 : 0) : mode;
        if ((control.DrawFlags & RoundOrSquare) != 0 || hover)
        {
            if (hover)
            {
                draw.Cursor.EraseIfPagesAgree();
            }
            if (DrawFrame(control, look, draw.Colors, draw.Shapes, draw.Text) != 0)
            {
                return -1;
            }
            if (hover)
            {
                draw.Cursor.DrawIfPagesAgree();
            }
        }
        var frame = 0;
        int ink;
        var alternate = (control.Flags & AltColorsFlag) != 0;
        if ((control.Status & InertStatus) != 0)
        {
            frame = 2;
            ink = draw.Colors[alternate ? SlotDark : SlotDisabled];
        }
        else
        {
            if (look == 1)
            {
                frame = 1;
                ink = draw.Colors[SlotSelected];
            }
            else if (!alternate && (control.DrawFlags & InsetFlag) == 0)
            {
                ink = draw.Colors[SlotNormal];
            }
            else
            {
                ink = draw.Colors[(control.DrawFlags & InsetFlag) != 0 ? SlotDark : SlotDisabled];
            }
            if ((control.Status & 1) != 0)
            {
                frame = 3;
                ink = draw.Colors[SlotPressed];
            }
        }
        if (control.IconId != 0)
        {
            if (hover)
            {
                draw.Cursor.EraseIfPagesAgree();
            }
            var icon = control.Icon!;
            if ((ushort)draw.Shapes.FrameCount(icon) < (ushort)frame)
            {
                frame = 0;
            }
            draw.Shapes.DrawBitmap(control.IconX, control.IconY, 0, icon, frame);
            if (hover)
            {
                draw.Cursor.DrawIfPagesAgree();
            }
        }
        var label = LabelBytes(control);
        if (label.Length != 0)
        {
            if (hover)
            {
                draw.Cursor.EraseIfPagesAgree();
            }
            draw.Text.DrawText(control.LabelX, control.LabelY, CaptionInkIndex, (short)ink, label);
            if (hover)
            {
                draw.Cursor.DrawIfPagesAgree();
            }
        }
        draw.Context.Restore(saved);
        return 0;
    }

    // the label as bytes (the characters of the length-prefixed text at +0x6D, at most 255)
    private static byte[] LabelBytes(GuiControlRecord control)
    {
        var bytes = Encoding.Latin1.GetBytes(control.Label);
        return bytes.Length > 255 ? bytes[..255] : bytes;
    }

    private static (short Left, short Right, short Top, short Bottom) Shrink(short left, short right, short top, short bottom, int by) =>
        ((short)(left + by), (short)(right - by), (short)(top + by), (short)(bottom - by));

    // the position of an icon along one axis: align 0 the outer edge, 1 the inner start, 3 flush with the inner end, anything else centred (one less for an odd size)
    private static int PlaceIcon(int align, int outer, int innerStart, int innerEnd, int centre, int size)
    {
        switch (align)
        {
            case 0:
                return outer;
            case 1:
                return innerStart;
            case 3:
                return (short)(innerEnd - (short)size + 1);
            default:
                var position = (short)(centre - ((short)size >> 1));
                return (size & 1) != 0 ? (short)(position - 1) : position;
        }
    }

    // the position of a label along one axis: as for an icon, but centred without the odd-size correction
    private static int PlaceLabel(int align, int outer, int innerStart, int innerEnd, int centre, short size) => align switch
    {
        0 => outer,
        1 => innerStart,
        3 => (short)(innerEnd - size + 1),
        _ => (short)(centre - (size >> 1)),
    };
}
