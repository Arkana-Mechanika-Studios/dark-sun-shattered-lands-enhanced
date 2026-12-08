namespace DarkSun.Presentation;

// The line of the graphics library and the rectangle outline drawn with four of them.
public sealed partial class SurfacePainter
{
    /// <summary>
    /// Draws a line between two points of a surface, ends included, clipped to the surface's rectangle. The line is drawn from its upper end to its lower end whichever
    /// way the points are given, so a line and its reverse are the same pixels. A level line and a plumb line are runs of pixels; any other line steps along its longer
    /// axis, the error term starting at half of that axis.
    /// </summary>
    /// <param name="surface">the surface handle</param>
    /// <param name="x1">the column of the first point</param>
    /// <param name="y1">the row of the first point</param>
    /// <param name="x2">the column of the second point</param>
    /// <param name="y2">the row of the second point</param>
    /// <param name="colour">the palette index (the low byte of the word)</param>
    // orig: gfx_draw_line sub_1C544 exe 0x11944 asm (1,592 bytes): the points ordered by row; refused when the lower point is above the surface, the upper one below it
    // or the line wholly left or right of it; the level case (a row clipped to the left and right corners), the plumb case (a column clipped to the top and bottom
    // ones) and the two sloped cases, steep (the row span longer than the column span: a step in x when the error passes the row span) and shallow (the reverse),
    // each with its own clipping of the start and the end
    // tests: SurfacePainterTests, differential:vga-v1-2-1
    // C: every value is a 16-bit word, as in the exclusive-or line (SurfacePainter.Xor.cs), whose sloped cases this routine shares word for word: coordinate
    // compares signed, the spans word differences, the steep/shallow choice and the products and quotients unsigned, the counters tested by their sign. The
    // level and plumb runs are the clipped corners' columns or rows. A quotient of more than 16 bits is a divide error in the original; here it throws.
    // DIVERGENCE: when the column or row span passes 32767 (an end at -32768 or 32767 and the other inside) the word arithmetic sends the original outside the
    // clip rectangle: it then writes video memory past the surface (the campaign rejects those cases) or the padding pixels of the root's last group of four,
    // which the canvas does not hold; the clipping of a sloped line's ends can also overshoot a clip window narrower than the line's steps, into pixels right of
    // or below the root (the same arithmetic here, but no canvas pixels there: vga-v1-3-1 lists such lines); a sub-surface whose right corner lies left of its left corner makes the level run's count negative, and the original
    // writes 64 KB of video memory where nothing is drawn here
    public void Line(short surface, short x1, short y1, short x2, short y2, ushort colour)
    {
        var target = Begin(surface);
        short left = (short)target.Left, top = (short)target.Top, right = (short)target.Right, bottom = (short)target.Bottom;
        ushort xs = (ushort)x1, xe = (ushort)x2, ys = (ushort)y1, ye = (ushort)y2;
        if (!((short)ys < (short)ye))
        {
            (xs, xe) = (xe, xs);
            (ys, ye) = (ye, ys);
        }
        if ((short)ys > bottom || (short)ye < top)
        {
            return;
        }
        var (low, high) = (short)xs < (short)xe ? (xs, xe) : (xe, xs);
        if ((short)high < left || (short)low > right)
        {
            return;
        }
        var line = new Slope(xs, xe, ys, ye, (ushort)(xs - xe),
            (short)xs >= (short)xe ? (ushort)(xs - xe) : (ushort)(xe - xs), (ushort)(ye - ys), left, top, right, bottom, (byte)colour);
        if (line.Rows == 0)
        {
            // exe 0x11A70: the row from the larger of the low column and the left corner to the smaller of the high column and the right corner
            Row(target, Math.Max((short)low, left), Math.Min((short)high, right), (short)ys, (byte)colour);
        }
        else if (line.Columns == 0)
        {
            // exe 0x11B29: the column from the larger of the upper row and the top corner to the smaller of the lower row and the bottom corner
            for (int y = Math.Max((short)ys, top), end = Math.Min((short)ye, bottom); y <= end; y++)
            {
                Plot(target, (short)xs, y, (byte)colour);
            }
        }
        else if (line.Columns < line.Rows)
        {
            Steep(target, line, xor: false);
        }
        else
        {
            Shallow(target, line, xor: false);
        }
    }

    /// <summary>Draws the outline of a rectangle of a surface: its four edges as lines, top, right, bottom and left.</summary>
    /// <param name="surface">the surface handle</param>
    /// <param name="left">the left column</param>
    /// <param name="top">the top row</param>
    /// <param name="right">the right column</param>
    /// <param name="bottom">the bottom row</param>
    /// <param name="colour">the palette index</param>
    // orig: sub_1CB7C exe 0x11F7C asm: selects the surface, then four calls of the line routine: (right, top) to (left, top), (right, bottom) to (right, top),
    // (left, bottom) to (right, bottom), (left, top) to (left, bottom), all in the colour; tests: SurfacePainterTests, differential:vga-v1-2-1
    // C: the corners are not reordered, so a rectangle given backwards draws the same four lines between the same points
    public void Outline(short surface, short left, short top, short right, short bottom, ushort colour)
    {
        surfaces.Select((ushort)surface);
        Line(surface, right, top, left, top, colour);
        Line(surface, right, bottom, right, top, colour);
        Line(surface, left, bottom, right, bottom, colour);
        Line(surface, left, top, left, bottom, colour);
    }
}
