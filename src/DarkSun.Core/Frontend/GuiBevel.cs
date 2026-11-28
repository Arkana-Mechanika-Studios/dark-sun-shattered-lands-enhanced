namespace DarkSun.Core.Frontend;

/// <summary>The three-dimensional rectangle frame the GUI widgets are drawn in.</summary>
public static class GuiBevel
{
    /// <summary>The frame raised from the surface: slot 3 along the top and left, slot 0 along the bottom and right, filled with slot 2.</summary>
    public const int Raised = 0;

    /// <summary>The frame sunk into the surface: slot 2 along the top and left, slot 3 along the bottom and right, filled with slot 0.</summary>
    public const int Sunken = 1;

    /// <summary>The frame of an inset panel: slot 0 along the top and left, slot 4 along the bottom and right, filled with slot 1.</summary>
    public const int Inset = 2;

    /// <summary>
    /// Draws the rectangle (x1, y1)..(x2, y2), edges included, as four lines and a fill of the area inside them; the style picks the colours (see
    /// <see cref="Raised"/>, <see cref="Sunken"/> and <see cref="Inset"/>), another style draws nothing.
    /// </summary>
    /// <param name="colors">the GUI colour slots (the words at DS:A1BF.., slot 0 first)</param>
    // orig: sub_38BAA exe 0x2DFAA matched; tests: GuiWidgetDrawingTests
    // C: each coordinate is a 16-bit int and every sum (x1 + 1, y2 - 1, ...) wraps at 16 bits. The four lines are drawn in the order left, top, right, bottom and
    // the fill last. The lines differ a little between the styles: the raised frame's left edge runs from the row above the bottom to the top and its right edge
    // covers the whole height; the sunken frame's top edge reaches the right edge and its right edge starts below the top; the inset frame's left edge runs from
    // the bottom row.
    // UNCERTAIN: the slot roles (light and dark) follow the names of the three styles in the caller sub_38665; no screen was compared
    public static void Draw(int x1, int y1, int x2, int y2, int style, GuiColors colors, IGuiWidgetPainter painter)
    {
        ArgumentNullException.ThrowIfNull(colors);
        ArgumentNullException.ThrowIfNull(painter);
        int left = (short)x1, top = (short)y1, right = (short)x2, bottom = (short)y2;
        switch (style)
        {
            case Raised:
                painter.Line(left, Sub(bottom, 1), left, top, colors[3]);
                painter.Line(Add(left, 1), top, Sub(right, 1), top, colors[3]);
                painter.Line(right, top, right, bottom, colors[0]);
                painter.Line(Sub(right, 1), bottom, left, bottom, colors[0]);
                painter.FillRect(Add(left, 1), Add(top, 1), Sub(right, 1), Sub(bottom, 1), colors[2]);
                break;
            case Sunken:
                painter.Line(left, bottom, left, top, colors[2]);
                painter.Line(Add(left, 1), top, right, top, colors[2]);
                painter.Line(right, Add(top, 1), right, bottom, colors[3]);
                painter.Line(Sub(right, 1), bottom, Add(left, 1), bottom, colors[3]);
                painter.FillRect(Add(left, 1), Add(top, 1), Sub(right, 1), Sub(bottom, 1), colors[0]);
                break;
            case Inset:
                painter.Line(left, bottom, left, top, colors[0]);
                painter.Line(Add(left, 1), top, Sub(right, 1), top, colors[0]);
                painter.Line(right, top, right, bottom, colors[4]);
                painter.Line(Sub(right, 1), bottom, Add(left, 1), bottom, colors[4]);
                painter.FillRect(Add(left, 1), Add(top, 1), Sub(right, 1), Sub(bottom, 1), colors[1]);
                break;
        }
    }

    private static int Add(int value, int delta) => (short)(value + delta);

    private static int Sub(int value, int delta) => (short)(value - delta);
}
