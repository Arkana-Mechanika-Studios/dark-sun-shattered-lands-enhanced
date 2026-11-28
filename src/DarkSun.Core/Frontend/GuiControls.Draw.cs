namespace DarkSun.Core.Frontend;

public sealed partial class GuiControls
{
    /// <summary>Draw flag bit 1: the control has a raised frame.</summary>
    public const ushort FrameFlag = 1;

    /// <summary>Draw flag bit 2: the control has an inset panel (inside the frame, when there is one).</summary>
    public const ushort InsetFlag = 2;

    /// <summary>Draw flag bit 4: the control is a round button (a 7 x 7 rounded corner mark).</summary>
    public const ushort RoundButtonFlag = 4;

    /// <summary>Draw flag bit 8: the control is a square button (a 7 x 7 box with a cross).</summary>
    public const ushort SquareButtonFlag = 8;

    /// <summary>Control flag bit 0x2000: the control is drawn in the second colour set.</summary>
    public const ushort AltColorsFlag = 0x2000;

    /// <summary>Control flag bit 0x4000: the control is highlighted.</summary>
    public const ushort HighlightFlag = 0x4000;

    /// <summary>Control flag bit 0x8000: the control is checked.</summary>
    public const ushort CheckedFlag = 0x8000;

    /// <summary>
    /// Draws a control: its background bitmap at the control's top left, the raised frame, the inset panel (the inner rectangle is stored in the record), the
    /// caption, and the round or square button mark in the colours its state picks.
    /// </summary>
    /// <param name="control">the control record of this window</param>
    /// <param name="mode">0 and 3 draw the normal look, any other mode the pressed look</param>
    /// <param name="colors">the GUI colours (DS:A1BF..)</param>
    /// <param name="shapes">the line, rectangle, point and bitmap drawing</param>
    /// <param name="text">the text drawing the caption uses</param>
    /// <returns>0 always</returns>
    // orig: sub_38665 exe 0x2DA65 matched; tests: GuiWidgetDrawingTests
    // C: the coordinates are 16-bit ints (the 3-pixel margins and the 7-pixel button marks wrap at 16 bits); the right and bottom edges are the record's inclusive
    // ones. The inner rectangle starts as a copy of the outer one (the 8-byte structure copy) and is only touched when the inset panel is drawn; with a frame it
    // is pulled in by 3 on the left, right and bottom and by 3 (plus the caption font's height when the caption is drawn) on top, the inset panel is drawn
    // on it, and it is pulled in by 3 on each side once more. The caption is drawn after the panel, the button marks last.
    // The colours of a button mark: the base pair is (slot 6, slot 5) or, with the control flag 0x2000, (slot 0, slot 6); the outline is the first of the pair
    // when the control is highlighted (0x4000), the second in the normal modes 0 and 3, slot 4 in any other mode; the fill is the outline when the control is
    // checked (0x8000), else slot 2 (slot 1 with the flag 0x2000).
    // UNVERIFIED: no original case. UNCERTAIN: the mode meanings (0 and 3 normal, the others pressed) are read from the colour test only.
    public int DrawFrame(GuiControlRecord control, int mode, GuiColors colors, IGuiWidgetPainter shapes, IGuiTextPainter text)
    {
        ArgumentNullException.ThrowIfNull(control);
        var index = IndexOfRecord(control);
        var result = DrawFrame(control, mode, colors, shapes, text, out var drawn);
        _controls[index] = drawn;
        return result;
    }

    /// <summary>
    /// The draw routine on a record that is not in a window's control list (the window's own sub-record, which the window show draws the same way): the record with its inner rectangle
    /// stored is answered through <paramref name="drawn"/>.
    /// </summary>
    /// <param name="drawn">the record after the drawing (its inner rectangle is set when the inset panel was drawn)</param>
    public int DrawFrame(GuiControlRecord control, int mode, GuiColors colors, IGuiWidgetPainter shapes, IGuiTextPainter text, out GuiControlRecord drawn)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(colors);
        ArgumentNullException.ThrowIfNull(shapes);
        ArgumentNullException.ThrowIfNull(text);
        int left = (short)control.Left, top = (short)control.Top;
        int right = (short)(control.Left + control.Width - 1), bottom = (short)(control.Top + control.Height - 1);
        var drawFlags = control.DrawFlags;
        if (control.BitmapId != 0)
        {
            shapes.DrawBitmap(left, top, 0, control.Bitmap, 0);
        }
        if ((drawFlags & FrameFlag) != 0)
        {
            GuiBevel.Draw(left, top, right, bottom, GuiBevel.Raised, colors, shapes);
        }
        if ((drawFlags & InsetFlag) != 0)
        {
            var inner = new GuiRectangle(left, top, right, bottom);
            if ((drawFlags & FrameFlag) != 0)
            {
                var innerTop = (drawFlags & CaptionFlag) == 0 ? top + 3 : top + (3 + shapes.CaptionFontHeight);
                inner = new GuiRectangle((short)(left + 3), (short)innerTop, (short)(right - 3), (short)(bottom - 3));
            }
            GuiBevel.Draw(inner.Left, inner.Top, inner.Right, inner.Bottom, GuiBevel.Inset, colors, shapes);
            inner = new GuiRectangle((short)(inner.Left + 3), (short)(inner.Top + 3), (short)(inner.Right - 3), (short)(inner.Bottom - 3));
            control = control with { Inner = inner };
        }
        if ((drawFlags & CaptionFlag) != 0)
        {
            DrawCaption(control, colors, text);
        }
        if ((drawFlags & (RoundButtonFlag | SquareButtonFlag)) != 0)
        {
            DrawButtonMark(control, left, top, mode, colors, shapes);
        }
        drawn = control;
        return 0;
    }

    /// <summary>
    /// Releases the two bitmaps a control holds (its background and its second picture), each only when it is set. The pointers stay in the record, as in the
    /// original, which frees the blocks and leaves them dangling.
    /// </summary>
    /// <param name="control">the control record</param>
    /// <param name="free">called with each bitmap that is released, in order; the host's memory release (may be null)</param>
    /// <returns>0 always</returns>
    // orig: sub_38ACF exe 0x2DECF matched; tests: GuiWidgetDrawingTests
    // DIVERGENCE: the memory is the runtime's (replaced.csv sub_3FB3C); the callback only lets the host drop its own resource. The original tests the far
    // pointers at +0x30 and +0x38, here the bitmaps; a bitmap set without its id (or the reverse) is treated by the pointer alone.
    public int ReleaseBitmaps(GuiControlRecord control, Action<object>? free)
    {
        ArgumentNullException.ThrowIfNull(control);
        if (control.Bitmap is { } background)
        {
            free?.Invoke(background);
        }
        if (control.SecondBitmap is { } second)
        {
            free?.Invoke(second);
        }
        return 0;
    }

    // the part of the draw routine after the caption: the colours of the button states, then the round or the square mark
    private static void DrawButtonMark(GuiControlRecord control, int left, int top, int mode, GuiColors colors, IGuiWidgetPainter shapes)
    {
        int flags = control.Flags;
        int baseDark, baseLight;
        if ((flags & AltColorsFlag) == 0)
        {
            baseDark = colors[6];
            baseLight = colors[5];
        }
        else
        {
            baseDark = colors[0];
            baseLight = colors[6];
        }
        int outline;
        if ((flags & HighlightFlag) != 0)
        {
            outline = baseDark;
        }
        else if (mode == 0 || mode == 3)
        {
            outline = baseLight;
        }
        else
        {
            outline = colors[4];
        }
        int fill;
        if ((flags & CheckedFlag) != 0)
        {
            fill = outline;
        }
        else if ((flags & AltColorsFlag) == 0)
        {
            fill = colors[2];
        }
        else
        {
            fill = colors[1];
        }
        if ((control.DrawFlags & RoundButtonFlag) != 0)
        {
            shapes.Line(Plus(left, 2), top, Plus(left, 4), top, outline);
            shapes.Point(Plus(left, 5), Plus(top, 1), outline);
            shapes.Line(Plus(left, 6), Plus(top, 2), Plus(left, 6), Plus(top, 4), outline);
            shapes.Point(Plus(left, 5), Plus(top, 5), outline);
            shapes.Line(Plus(left, 4), Plus(top, 6), Plus(left, 2), Plus(top, 6), outline);
            shapes.Point(Plus(left, 1), Plus(top, 5), outline);
            shapes.Line(left, Plus(top, 4), left, Plus(top, 2), outline);
            shapes.Point(Plus(left, 1), Plus(top, 1), outline);
            shapes.FillRect(Plus(left, 2), Plus(top, 2), Plus(left, 4), Plus(top, 4), fill);
        }
        else if ((control.DrawFlags & SquareButtonFlag) != 0)
        {
            shapes.FrameRect(left, top, Plus(left, 6), Plus(top, 6), outline);
            shapes.Line(Plus(left, 1), Plus(top, 1), Plus(left, 5), Plus(top, 5), fill);
            shapes.Line(Plus(left, 5), Plus(top, 1), Plus(left, 1), Plus(top, 5), fill);
        }
    }

    private static int Plus(int value, int delta) => (short)(value + delta);
}
