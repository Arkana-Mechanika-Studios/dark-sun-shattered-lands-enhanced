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
    // UNVERIFIED: no original case; ported from the symbolic assembly.
    // C: the compares of coordinates are signed, the products and quotients unsigned 16 x 16 to 32 bits (a quotient of more than 16 bits would be a divide error
    // in the original; here it throws). The rounding tests after the clipping divisions compare a remainder of one span with the other span (the steep case
    // compares it with the row span, the shallow case with the column span), as the code does; the clipped line therefore does not always equal the unclipped
    // line's pixels inside the window.
    // DIVERGENCE: the coordinate differences are taken as 32-bit values (the original's are words and wrap beyond 15 bits); the shallow case's final
    // "xchg [active_bottom], si" leaves the row of the first pixel in the active bottom cell, which nothing reads before the next surface selection and is not kept.
    public void Line(short surface, short x1, short y1, short x2, short y2, ushort colour)
    {
        var target = Begin(surface);
        int xFrom = x1, xTo = x2, yFrom = y1, yTo = y2;
        if (!(yFrom < yTo))
        {
            (xFrom, xTo) = (xTo, xFrom);
            (yFrom, yTo) = (yTo, yFrom);
        }
        if (yFrom > target.Bottom || yTo < target.Top)
        {
            return;
        }
        var (leftmost, rightmost) = xFrom < xTo ? (xFrom, xTo) : (xTo, xFrom);
        if (rightmost < target.Left || leftmost > target.Right)
        {
            return;
        }
        var line = new Slope(xFrom, xTo, yFrom, yTo, xFrom - xTo, Math.Abs(xFrom - xTo), yTo - yFrom);
        if (line.Rows == 0)
        {
            Row(target, Math.Max(leftmost, target.Left), Math.Min(rightmost, target.Right), yFrom, (byte)colour);
        }
        else if (line.Columns == 0)
        {
            for (var y = Math.Max(yFrom, target.Top); y <= Math.Min(yTo, target.Bottom); y++)
            {
                Plot(target, xFrom, y, (byte)colour);
            }
        }
        else if (line.Columns < line.Rows)
        {
            Steep(target, line, (byte)colour);
        }
        else
        {
            Shallow(target, line, (byte)colour);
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
    // (left, bottom) to (right, bottom), (left, top) to (left, bottom), all in the colour
    // UNVERIFIED: no original case; ported from the symbolic assembly.
    // C: the corners are not reordered, so a rectangle given backwards draws the same four lines between the same points
    public void Outline(short surface, short left, short top, short right, short bottom, ushort colour)
    {
        surfaces.Select((ushort)surface);
        Line(surface, right, top, left, top, colour);
        Line(surface, right, bottom, right, top, colour);
        Line(surface, left, bottom, right, bottom, colour);
        Line(surface, left, top, left, bottom, colour);
    }

    // a line with its upper end first: the columns of the upper and lower end, their rows, the signed column step from the upper end to the lower one reversed (DS:1090,
    // positive when the line runs from right to left as it goes down), its length in columns (DS:1094) and in rows (DS:1098)
    private readonly record struct Slope(int XStart, int XEnd, int YStart, int YEnd, int Delta, int Columns, int Rows)
    {
        // the line runs toward smaller columns as it goes down
        public bool Leftward => Delta > 0;
    }

    // more rows than columns: one pixel a row, the column steps when the error passes the row count
    // the steep case of the line routine: its clipping at the top and then at the side the line starts beyond, and its two plot loops (one for each direction)
    private static void Steep(Target target, Slope line, byte colour)
    {
        var steps = line.Columns;
        var rows = line.Rows;
        var error = rows >> 1;
        var half = error;
        var (x, y) = (line.XStart, line.YStart);
        if (y < target.Top)
        {
            var skipped = target.Top - y;
            rows -= skipped;
            if (rows < 0)
            {
                return;
            }
            var (whole, rest) = MulDiv(skipped, line.Columns, line.Rows, 0);
            x += line.Leftward ? -whole : whole;
            steps -= whole;
            error += rest;
            if (error >= line.Rows)
            {
                error -= line.Rows;
                x += line.Leftward ? -1 : 1;
                steps--;
            }
            y = target.Top;
            if (line.Leftward ? x < target.Left : x > target.Right)
            {
                return;
            }
        }
        var (reach, outside) = line.Leftward
            ? (line.XStart - target.Right, x - target.Right)
            : (target.Left - line.XStart, target.Left - x);
        if (outside > 0)
        {
            // the start lies beyond the window's side: the number of rows to the side, rounded as the code does, replaces the start
            rows = line.Rows;
            var (rowsToSide, remainder) = MulDiv(reach, line.Rows, line.Columns, 0);
            var skippedRows = rowsToSide + (remainder + half >= line.Rows ? 1 : 0);
            var (_, rest) = MulDiv(skippedRows, line.Columns, line.Rows, half);
            error = rest % line.Columns;
            skippedRows -= rest / line.Columns;
            rows -= skippedRows;
            if (rows < 0)
            {
                return;
            }
            y = line.YStart + skippedRows;
            if (y > target.Bottom)
            {
                return;
            }
            x = line.Delta < 0 ? target.Left : target.Right;
        }
        var overshoot = line.XEnd - target.Left;
        if (overshoot >= 0)
        {
            overshoot = Math.Min(target.Right - line.XEnd, 0);
        }
        var stepLimit = steps + overshoot;
        if (line.YEnd - target.Bottom > 0)
        {
            rows -= line.YEnd - target.Bottom;
        }
        while (true)
        {
            Plot(target, x, y, colour);
            if (--rows < 0)
            {
                return;
            }
            y++;
            error += line.Columns;
            if (error < line.Rows)
            {
                continue;
            }
            if (--stepLimit < 0)
            {
                return;
            }
            error -= line.Rows;
            x += line.Leftward ? -1 : 1;
        }
    }

    // at least as many columns as rows: one pixel a column, the row steps when the error passes the column count
    // the shallow case of the line routine: its clipping at the side the line starts beyond and then at the top, and its two plot loops (one for each direction)
    private static void Shallow(Target target, Slope line, byte colour)
    {
        var rows = line.Columns;
        var error = rows >> 1;
        var half = error;
        var (x, y) = (line.XStart, line.YStart);
        var outside = line.Leftward ? x - target.Right : target.Left - x;
        if (outside > 0)
        {
            rows -= outside;
            if (rows < 0)
            {
                return;
            }
            var (whole, rest) = MulDiv(outside, line.Rows, line.Columns, 0);
            y += whole;
            error += rest;
            if (error >= line.Columns)
            {
                error -= line.Columns;
                y++;
            }
            if (y > target.Bottom)
            {
                return;
            }
            x = line.Leftward ? target.Right : target.Left;
        }
        if (y < target.Top)
        {
            // above the window: the columns to the top row, rounded as the code does, replace whatever the side clipping found
            (x, y, error, rows) = (line.XStart, line.YStart, half, line.Columns);
            var (columnsToTop, remainder) = MulDiv(target.Top - y, line.Columns, line.Rows, 0);
            var skippedColumns = columnsToTop + (remainder + half >= line.Columns ? 1 : 0);
            var (_, rest) = MulDiv(skippedColumns, line.Rows, line.Columns, half);
            error = rest % line.Rows;
            skippedColumns -= rest / line.Rows;
            rows -= skippedColumns;
            if (rows < 0)
            {
                return;
            }
            x += line.Leftward ? -skippedColumns : skippedColumns;
            if (line.Leftward ? x < target.Left : x > target.Right)
            {
                return;
            }
            y = target.Top;
        }
        if (target.Left - line.XEnd > 0)
        {
            rows -= target.Left - line.XEnd;
        }
        if (line.XEnd - target.Right > 0)
        {
            rows -= line.XEnd - target.Right;
        }
        var rowsLeft = target.Bottom - y;
        while (true)
        {
            Plot(target, x, y, colour);
            if (--rows < 0)
            {
                return;
            }
            x += line.Leftward ? -1 : 1;
            error += line.Rows;
            if (error < line.Columns)
            {
                continue;
            }
            error -= line.Columns;
            y++;
            if (--rowsLeft < 0)
            {
                return;
            }
        }
    }

    // the word instructions mul and div: (a * b + added) / divisor with the 32-bit product of the 16-bit operands; the quotient is the low word and the remainder
    // the other result
    private static (int Quotient, int Remainder) MulDiv(int a, int b, int divisor, int added)
    {
        var product = (uint)(ushort)a * (ushort)b + (uint)added;
        var quotient = product / (ushort)divisor;
        return quotient > ushort.MaxValue
            ? throw new OverflowException("The line routine's division overflows 16 bits (a divide error in the original).")
            : ((int)quotient, (int)(product % (ushort)divisor));
    }
}
