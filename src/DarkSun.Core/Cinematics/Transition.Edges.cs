namespace DarkSun.Core.Cinematics;

// The builders of the edge tables: they trace the shape of an effect with the line generator and record, row by row, where its edge is.
public sealed partial class Transition
{
    /// <summary>
    /// Builds the left-edge table of a corner slide: traces the line from one screen edge to the other end of the slide, writes each point's x as the
    /// left edge of its row, and leaves the line's end points, limited to the screen, as the current wipe rectangle.
    /// </summary>
    /// <param name="direction">the corner slide, 2 to 5</param>
    /// <param name="table">the table to fill (only the left words are written)</param>
    /// <returns>1, or 0 for another direction or when the line generator has nothing</returns>
    // orig: sub_96348 exe 0x8F458 asm (checked against the disassembly); the buffer allocation (3024 bytes, sub_3FBA4) is the garbage collector's;
    // tests: TransitionTests
    // C: the current wipe rectangle is written before the line is traced, so it is left holding the unclamped corners when the generator has nothing;
    // the loop ends when a point equals the line's end, whether or not the point is on the screen
    // DIVERGENCE: the original reads past the generator's points when the end is never reached; here the loop stops at the last point
    public int BuildSlideEdge(byte direction, EdgeTable table)
    {
        var state = _state;
        short x0;
        short y0;
        short x1;
        short y1;
        switch (direction)
        {
            case 2:
                x0 = 0;
                y0 = state.ExtentY;
                x1 = state.ExtentX;
                y1 = 0;
                break;
            case 3:
                x0 = (short)(Screen320.LastColumn - state.ExtentX);
                y0 = 0;
                x1 = Screen320.LastColumn;
                y1 = state.ExtentY;
                break;
            case 4:
                x0 = 0;
                y0 = (short)(Screen320.LastRow - state.ExtentY);
                x1 = state.ExtentX;
                y1 = Screen320.LastRow;
                break;
            case 5:
                x0 = (short)(Screen320.LastColumn - state.ExtentX);
                y0 = Screen320.LastRow;
                x1 = Screen320.LastColumn;
                y1 = (short)(Screen320.LastRow - state.ExtentY);
                break;
            default:
                return 0;
        }
        state.Current = new ScreenRect(x0, y0, x1, y1);
        var points = _tracer.Trace(x0, y0, x1, y1, 0xBD0);
        if (points is null)
        {
            return 0;
        }
        Clamp(ref x0, Screen320.Width);
        Clamp(ref y0, Screen320.LastRow);
        table.SetLeft(y0, x0);
        for (var index = 0; index < points.Count; index++)
        {
            var (x, y) = points[index];
            var reached = x == x1 && y == y1;
            if (y <= Screen320.LastRow && y >= 0)
            {
                Clamp(ref x, Screen320.Width);
                table.SetLeft(y, x);
            }
            if (reached)
            {
                break;
            }
        }
        var left = state.Current.Left;
        var top = state.Current.Top;
        var right = state.Current.Right;
        var bottom = state.Current.Bottom;
        Clamp(ref left, Screen320.Width);
        Clamp(ref top, Screen320.Height);
        Clamp(ref right, Screen320.Width);
        Clamp(ref bottom, Screen320.Height);
        state.Current = new ScreenRect(left, top, right, bottom);
        return 1;
    }

    /// <summary>
    /// Builds the edge table of the iris: traces one quarter of an ellipse around the screen's centre (159, 99) and writes, for every point and its
    /// three mirror images, the left and right edge of the row, limited to the screen; then sets the two octant words to half the iris size.
    /// </summary>
    /// <param name="table">the table to fill</param>
    /// <returns>1, or 0 when the line generator has nothing</returns>
    // orig: sub_960E6 exe 0x8F1F6 asm (checked against the disassembly); the buffer (8 bytes per unit of the horizontal extent, sub_3FBA4) is the
    // garbage collector's; tests: TransitionTests
    // C: the quarter is traced from the left end of the middle row (159 - horizontal extent, 99) to the top (159, 99 - vertical extent); the rows
    // written are the point's row and its mirror about row 99, the columns the point's and its mirror about column 159; the middle row is written
    // before the loop; the loop ends when a point equals the line's end; the halving truncates toward zero
    // DORMANT: the row test before the first write (a negative row with an end point below row 199) cannot hold: the row is the constant 99
    // DIVERGENCE: the original reads past the generator's points when the end is never reached; here the loop stops at the last point
    public int BuildIrisEdge(EdgeTable table)
    {
        var state = _state;
        var capacity = (ushort)(state.ExtentX << 3);
        short startX = (short)(0x9F - state.ExtentX);
        short startY = 0x63;
        short endX = 0x9F;
        short endY = (short)(0x63 - state.ExtentY);
        var points = _tracer.Trace(startX, startY, endX, endY, capacity);
        if (points is null)
        {
            return 0;
        }
        if (!(startY < 0 && endY > Screen320.LastRow))
        {
            short left = startX;
            short top = startY;
            short right = (short)(state.ExtentX + 0x9F);
            short bottom = 0x63;
            Clamp(ref left, Screen320.LastColumn);
            Clamp(ref top, Screen320.LastRow);
            Clamp(ref right, Screen320.LastColumn);
            Clamp(ref bottom, Screen320.LastRow);
            table.Set(top, left, right);
            table.Set(bottom, left, right);
        }
        for (var index = 0; index < points.Count; index++)
        {
            var (x, y) = points[index];
            short left = x;
            short top = y;
            short right = (short)(0x9F - x + 0x9F);
            short bottom = (short)(0x63 - y + 0x63);
            if (top >= 0 || bottom <= Screen320.Height)
            {
                Clamp(ref left, Screen320.LastColumn);
                Clamp(ref top, Screen320.LastRow);
                Clamp(ref right, Screen320.LastColumn);
                Clamp(ref bottom, Screen320.LastRow);
                table.Set(top, left, right);
                table.Set(bottom, left, right);
            }
            if (x == endX && y == endY)
            {
                break;
            }
        }
        var half = (short)(state.Size / 2);
        state.OctantX = half;
        state.OctantY = half;
        return 1;
    }
}
