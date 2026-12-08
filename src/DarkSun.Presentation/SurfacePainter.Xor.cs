namespace DarkSun.Presentation;

// The exclusive-or line of the graphics driver (the rubber-band frame's edges and the cursor's drag line) and the sloped cases it shares with the plain line
// (SurfacePainter.Line.cs): the two routines have the same clipping and stepping, word for word, and differ in the pixel write.
public sealed partial class SurfacePainter
{
    /// <summary>
    /// Exclusive-ors a value into the pixels of a line between two points of a surface, ends included, clipped to the surface's rectangle. The line is drawn from
    /// its upper end (from the second point when the rows are equal) one pixel a step: one a row when it spans more rows than columns, one a column otherwise, the
    /// error term starting at half of the longer span. Each pixel is written as <see cref="XorPixel"/> writes it (through plane 0 of its group).
    /// </summary>
    /// <param name="surface">the surface handle</param>
    /// <param name="x1">the column of the first point</param>
    /// <param name="y1">the row of the first point</param>
    /// <param name="x2">the column of the second point</param>
    /// <param name="y2">the row of the second point</param>
    /// <param name="value">the word whose low byte is exclusive-ored in</param>
    // orig: sub_212B5 gfx_draw_line_alternate exe 0x166B5 asm (1,187 bytes): the surface selection of gfx_put_pixel, the points ordered by row (swapped unless the
    // first is above), refused when the upper point is below the surface, the lower one above it or the line wholly left or right of it; then the steep case
    // (CS:17E3, the column span below the row span, unsigned) or the shallow case (CS:19BA), each with the clipping of gfx_draw_line's sloped cases, and four plot
    // loops (two directions each) of `out` plane mask and `xor es:[di], ah`; tests: GuiPaintersTests, differential:vga-v1-1-2
    // C: every value is a 16-bit word: the spans are word differences (the column span negated when the first column is the smaller, as a signed compare says), the
    // direction is the sign of the word difference of the columns, coordinate compares are signed, the products and quotients unsigned 16 x 16 to 32 bits, the
    // rounding tests after the clipping divisions unsigned and the loop counters tested by their sign after each decrement (js), except the shallow case's
    // row budget, which continues while it was at least 1 (dec, jge). A divide whose quotient passes 16 bits is a divide error in the original; here it throws.
    // BUG: the pixels go through the exclusive-or of XorPixel, so a second drawing does not erase columns 1 to 3 of a group (see XorPixel)
    // DIVERGENCE: when the column span passes 32767 (an end at -32768 and the other right of 0) the word arithmetic sends the original outside the clip rectangle:
    // it then writes video memory past the surface (the campaign rejects those cases) or the padding pixels of the root's last group of four; the canvas holds
    // only the root's own pixels, so neither is kept here (vga-v1-1-2 lists them)
    public void XorLine(short surface, short x1, short y1, short x2, short y2, ushort value)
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
            (short)xs >= (short)xe ? (ushort)(xs - xe) : (ushort)(xe - xs), (ushort)(ye - ys), left, top, right, bottom, (byte)value);
        if (line.Columns < line.Rows)
        {
            Steep(target, line, xor: true);
        }
        else
        {
            Shallow(target, line, xor: true);
        }
    }

    // the words of the line routine: the upper end (DS:1072, 1076), the lower end (1074, 1078), the column difference upper minus lower (1090, its sign the direction),
    // the column span (1094), the row span (1098), the clip rectangle (the active cells) and the value's low byte (1070)
    private readonly record struct Slope(ushort XStart, ushort XEnd, ushort YStart, ushort YEnd, ushort Delta, ushort Columns, ushort Rows,
        short Left, short Top, short Right, short Bottom, byte Value)
    {
        // `cmp [1090], 0; jg`: the line runs toward smaller columns as it goes down
        public bool Leftward => (short)Delta > 0;
    }

    // the steep case (exclusive-or line CS:17E3, plain line exe 0x11C07): one pixel a row; the column steps when the error reaches the row span
    private static void Steep(Target target, Slope line, bool xor)
    {
        var steps = line.Columns;                        // 1080
        var count = line.Rows;                           // cx
        var error = (ushort)(count >> 1);                // bx
        var half = error;                                // 107E
        ushort y = line.YStart, x = line.XStart;         // si, di
        if (!((short)y >= line.Top))
        {
            var skipped = (ushort)(line.Top - y);
            count = (ushort)(count - skipped);
            if ((short)count < 0)
            {
                return;
            }
            var (whole, rest) = WordMulDiv(skipped, line.Columns, line.Rows, 0);
            x = line.Leftward ? (ushort)(x - whole) : (ushort)(x + whole);
            steps = (ushort)(steps - whole);
            error = (ushort)(error + rest);
            if (!((short)error < (short)line.Rows))
            {
                error = (ushort)(error - line.Rows);
                x = line.Leftward ? (ushort)(x - 1) : (ushort)(x + 1);
                steps--;
            }
            y = (ushort)line.Top;
            if (line.Leftward ? !((short)x >= line.Left) : !((short)x <= line.Right))
            {
                return;
            }
        }
        // CS:185F: a start beyond the side the line leaves from is replaced by the row where the line reaches that side
        ushort reach;
        bool outside;
        if ((short)line.Delta < 0)
        {
            reach = (ushort)(line.Left - line.XStart);
            outside = !(line.Left <= (short)x);
        }
        else
        {
            reach = (ushort)(line.XStart - line.Right);
            outside = !((short)x <= line.Right);
        }
        if (outside)
        {
            error = half;
            count = line.Rows;
            y = line.YStart;
            var (rows, remainder) = WordMulDiv(reach, line.Rows, line.Columns, 0);
            if ((ushort)(remainder + error) >= line.Rows)
            {
                rows++;
            }
            var product = (uint)rows * line.Columns + error;
            var (back, rest) = WordDivide(product, line.Rows);
            _ = back;
            error = (ushort)(rest % line.Columns);
            rows = (ushort)(rows - rest / line.Columns);
            count = (ushort)(count - rows);
            if ((short)count < 0)
            {
                return;
            }
            y = (ushort)(y + rows);
            if ((short)y > line.Bottom)
            {
                return;
            }
            x = (short)line.Delta < 0 ? (ushort)line.Left : (ushort)line.Right;
        }
        // CS:18E2: the column steps left before the lower end leaves the window
        var limit = (ushort)(line.XEnd - line.Left);
        if (!((short)line.XEnd < line.Left))
        {
            limit = (ushort)(line.Right - line.XEnd);
            if (!(line.Right < (short)line.XEnd))
            {
                limit = 0;
            }
        }
        var budget = (ushort)(limit + steps);            // 107A
        if (!((short)line.YEnd <= line.Bottom))
        {
            count = (ushort)(count - (ushort)(line.YEnd - line.Bottom));
        }
        while (true)
        {
            Put(target, (short)x, (short)y, line.Value, xor);
            count--;
            if ((short)count < 0)
            {
                return;
            }
            y++;
            error = (ushort)(error + line.Columns);
            if ((short)error < (short)line.Rows)
            {
                continue;
            }
            budget--;
            if ((short)budget < 0)
            {
                return;
            }
            error = (ushort)(error - line.Rows);
            x = line.Leftward ? (ushort)(x - 1) : (ushort)(x + 1);
        }
    }

    // the shallow case (exclusive-or line CS:19BA, plain line exe 0x11DDE): one pixel a column; the row steps when the error reaches the column span
    private static void Shallow(Target target, Slope line, bool xor)
    {
        var count = line.Columns;                        // cx
        var error = (ushort)(count >> 1);                // bx
        var half = error;                                // 107E
        ushort y = line.YStart, x = line.XStart;         // si, di
        ushort beyond;
        bool outside;
        if ((short)line.Delta >= 0)
        {
            beyond = (ushort)(x - line.Right);
            outside = (short)x > line.Right;
        }
        else
        {
            beyond = (ushort)(line.Left - x);
            outside = line.Left > (short)x;
        }
        if (outside)
        {
            count = (ushort)(count - beyond);
            if ((short)count < 0)
            {
                return;
            }
            var (whole, rest) = WordMulDiv(beyond, line.Rows, line.Columns, 0);
            y = (ushort)(y + whole);
            error = (ushort)(error + rest);
            if (!((short)error < (short)line.Columns))
            {
                error = (ushort)(error - line.Columns);
                y++;
            }
            if ((short)y > line.Bottom)
            {
                return;
            }
            x = line.Leftward ? (ushort)line.Right : (ushort)line.Left;
        }
        // CS:1A1C: a start above the window is replaced by the column where the line reaches the top row
        if (!((short)y >= line.Top))
        {
            (x, y, error, count) = (line.XStart, line.YStart, half, line.Columns);
            var (columns, remainder) = WordMulDiv((ushort)(line.Top - y), line.Columns, line.Rows, 0);
            if ((ushort)(remainder + error) >= line.Columns)
            {
                columns++;
            }
            var product = (uint)columns * line.Rows + error;
            var (back, rest) = WordDivide(product, line.Columns);
            _ = back;
            error = (ushort)(rest % line.Rows);
            columns = (ushort)(columns - rest / line.Rows);
            count = (ushort)(count - columns);
            if ((short)count < 0)
            {
                return;
            }
            if (line.Leftward)
            {
                x = (ushort)(x - columns);
                if (!((short)x >= line.Left))
                {
                    return;
                }
            }
            else
            {
                x = (ushort)(x + columns);
                if (!((short)x <= line.Right))
                {
                    return;
                }
            }
            y = (ushort)line.Top;
        }
        // CS:1A90: the columns the lower end lies beyond either side
        if (!(line.Left <= (short)line.XEnd))
        {
            count = (ushort)(count - (ushort)(line.Left - line.XEnd));
        }
        if (!((short)line.XEnd <= line.Right))
        {
            count = (ushort)(count - (ushort)(line.XEnd - line.Right));
        }
        var rowsLeft = (ushort)(line.Bottom - y);        // the xchg with the active bottom cell
        while (true)
        {
            Put(target, (short)x, (short)y, line.Value, xor);
            count--;
            if ((short)count < 0)
            {
                return;
            }
            x = line.Leftward ? (ushort)(x - 1) : (ushort)(x + 1);
            error = (ushort)(error + line.Rows);
            if ((short)error < (short)line.Columns)
            {
                continue;
            }
            error = (ushort)(error - line.Columns);
            y++;
            // dec si; jge: continues while the count was at least 1 before the decrement (0x8000 stops, as the overflow flag says)
            if (!((short)rowsLeft >= 1))
            {
                return;
            }
            rowsLeft--;
        }
    }

    // one pixel of a line: the exclusive-or line's read-modify-write through plane 0 or the plain line's write
    private static void Put(Target target, int x, int y, byte value, bool xor)
    {
        if (xor)
        {
            XorPlanar(target, x, y, value);
        }
        else
        {
            Plot(target, x, y, value);
        }
    }

    // mul and div of words: (a * b + added) / divisor, the 32-bit product of the 16-bit operands; a quotient of more than 16 bits is a divide error in the original
    private static (ushort Quotient, ushort Remainder) WordMulDiv(ushort a, ushort b, ushort divisor, ushort added) =>
        WordDivide((uint)a * b + added, divisor);

    private static (ushort Quotient, ushort Remainder) WordDivide(uint dividend, ushort divisor)
    {
        if (divisor == 0)
        {
            throw new DivideByZeroException("The line routine divides by a zero span (a divide error in the original).");
        }
        var quotient = dividend / divisor;
        return quotient > ushort.MaxValue
            ? throw new OverflowException("The line routine's division overflows 16 bits (a divide error in the original).")
            : ((ushort)quotient, (ushort)(dividend % divisor));
    }
}
