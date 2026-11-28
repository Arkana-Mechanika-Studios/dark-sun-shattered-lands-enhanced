namespace DarkSun.Core.Cinematics;

// The routines the circle, ellipse and push effects call at each step: the circle's edge table and the copies of what the shape uncovered.
public sealed partial class Transition
{
    /// <summary>
    /// Builds the edge table of the circle of the effect's current size around the screen's centre (159, 99): walks one octant by the midpoint
    /// rule and records, for every point, the eight symmetric points; then leaves the octant's end point in the effect's data.
    /// </summary>
    /// <param name="table">the table to fill</param>
    /// <returns>1</returns>
    // orig: sub_95E50 exe 0x8EF60 matched; tests: TransitionTests
    // C: 16-bit signed words throughout: the starting term is 5 - 2 * size and wraps; the loop ends when the row offset no longer exceeds the
    // column offset
    public int BuildCircleEdge(EdgeTable table)
    {
        var state = _state;
        short x = 0;
        short y = state.Size;
        short decision = (short)(1 - state.Size);
        short stepX = 3;
        short stepXY = (short)(state.Size * -2 + 5);
        while (true)
        {
            PlotCircleOctants(table, x, y);
            if (y <= x)
            {
                break;
            }
            if (decision < 0)
            {
                decision = (short)(decision + stepX);
                stepX += 2;
                stepXY += 2;
                x++;
            }
            else
            {
                decision = (short)(decision + stepXY);
                stepX += 2;
                stepXY += 4;
                x++;
                y--;
            }
        }
        state.OctantX = x;
        state.OctantY = y;
        return 1;
    }

    /// <summary>
    /// Records the eight symmetric points of one octant point of a circle around (159, 99): for each, the row's left or right edge, limited to the
    /// screen (columns 0 to 0x140, rows 0 to 0xC8).
    /// </summary>
    /// <param name="table">the edge table</param>
    /// <param name="x">the point's offset along the first axis</param>
    /// <param name="y">the point's offset along the second axis</param>
    /// <returns>1</returns>
    // orig: sub_95EF5 exe 0x8F005 matched (the clamp is sub_976D3, Clamp); tests: TransitionTests
    // C: the row is clamped to 200, one past the last row, as the original does, and the right edge is written before the left one for each pair
    public int PlotCircleOctants(EdgeTable table, short x, short y)
    {
        PlotPair(table, (short)(x + 0x9F), (short)(0x9F - x), (short)(0x63 - y));
        PlotPair(table, (short)(y + 0x9F), (short)(0x9F - y), (short)(0x63 - x));
        PlotPair(table, (short)(y + 0x9F), (short)(0x9F - y), (short)(x + 0x63));
        PlotPair(table, (short)(x + 0x9F), (short)(0x9F - x), (short)(y + 0x63));
        return 1;
    }

    // One row of PlotCircleOctants: the right edge, then the left edge, both limited to the screen, of the same limited row.
    private static void PlotPair(EdgeTable table, short right, short left, short row)
    {
        Clamp(ref right, Screen320.Width);
        Clamp(ref row, Screen320.Height);
        table.SetRight(row, right);
        Clamp(ref left, Screen320.Width);
        Clamp(ref row, Screen320.Height);
        table.SetLeft(row, left);
    }

    /// <summary>
    /// The opening circle's step: copies from the visible page to the hidden one what the circle of the current size uncovered beyond the last step.
    /// </summary>
    // orig: sub_9653B exe 0x8F64B matched; tests: TransitionTests
    // C: the box the step leaves for the next one is made from the octant words (the circle's inscribed square), not from the size; the first step,
    // or one with a smaller size than the last, copies the whole square of the size
    public void StepOpeningCircle()
    {
        var state = _state;
        var size = state.Size;
        if (size == 0)
        {
            return;
        }
        var square = new ScreenRect((short)(0x9F - size), (short)(0x63 - size), (short)(size + 0x9F), (short)(size + 0x63));
        if (state.OpeningCircleSize == 0 || size < state.OpeningCircleSize)
        {
            CopyRectangle(VideoPages.Visible, VideoPages.Hidden, square);
        }
        else
        {
            CopyBoxRing(square, state.OpeningCircleBox);
        }
        state.OpeningCircleBox = Inscribed();
        state.OpeningCircleSize = size;
    }

    /// <summary>
    /// The closing circle's step: copies from the visible page to the hidden one what lies between the last step's box and the inscribed square of
    /// the current circle.
    /// </summary>
    // orig: sub_966AD exe 0x8F7BD matched; tests: TransitionTests
    // C: nothing happens for a size above 0xBD or not above 0; the first step, or one with a larger size than the last, starts from the whole screen
    public void StepClosingCircle()
    {
        var state = _state;
        var size = state.Size;
        if (size > IrisRadius || size <= 0)
        {
            return;
        }
        var inner = Inscribed();
        if (state.ClosingCircleSize == 0 || size > state.ClosingCircleSize)
        {
            state.ClosingCircleBox = new ScreenRect(0, 0, Screen320.LastColumn, Screen320.LastRow);
        }
        CopyBoxFrame(inner, state.ClosingCircleBox);
        state.ClosingCircleBox = new ScreenRect((short)(0x9F - size), (short)(0x63 - size), (short)(size + 0x9F), (short)(size + 0x63));
        state.ClosingCircleSize = size;
    }

    /// <summary>
    /// The opening ellipse's step: as the opening circle's, with the ellipse's horizontal and vertical extent in place of the size.
    /// </summary>
    // orig: sub_96827 exe 0x8F937 matched; tests: TransitionTests
    public void StepOpeningEllipse()
    {
        var state = _state;
        var extentX = state.ExtentX;
        if (extentX == 0)
        {
            return;
        }
        var bounds = new ScreenRect((short)(0x9F - extentX), (short)(0x63 - state.ExtentY), (short)(extentX + 0x9F), (short)(state.ExtentY + 0x63));
        if (state.OpeningEllipseExtent == 0 || extentX < state.OpeningEllipseExtent)
        {
            CopyRectangle(VideoPages.Visible, VideoPages.Hidden, bounds);
        }
        else
        {
            CopyBoxRing(bounds, state.OpeningEllipseBox);
        }
        state.OpeningEllipseBox = Inscribed();
        state.OpeningEllipseExtent = extentX;
    }

    /// <summary>
    /// The closing ellipse's step: as the closing circle's, with the ellipse's extents; nothing happens for a horizontal extent above 0x104 or not
    /// above 0.
    /// </summary>
    // orig: sub_9699F exe 0x8FAAF matched; tests: TransitionTests
    public void StepClosingEllipse()
    {
        var state = _state;
        var extentX = state.ExtentX;
        if (extentX > 0x104 || extentX <= 0)
        {
            return;
        }
        var inner = Inscribed();
        if (state.ClosingEllipseExtent == 0 || extentX > state.ClosingEllipseExtent)
        {
            state.ClosingEllipseBox = new ScreenRect(0, 0, Screen320.LastColumn, Screen320.LastRow);
        }
        CopyBoxFrame(inner, state.ClosingEllipseBox);
        state.ClosingEllipseBox = new ScreenRect(
            (short)(0x9F - extentX), (short)(0x63 - state.ExtentY), (short)(extentX + 0x9F), (short)(state.ExtentY + 0x63));
        state.ClosingEllipseExtent = extentX;
    }

    // The square the octant words describe: the box around (159, 99) the shape's builder left for the steppers.
    private ScreenRect Inscribed()
    {
        var y = _state.OctantY;
        var x = _state.OctantX;
        return new ScreenRect((short)(0x9F - y), (short)(0x63 - x), (short)(y + 0x9F), (short)(x + 0x63));
    }

    // The four strips of the new box outside the last one, copied from the visible page to the hidden one: above, below, left and right of the last.
    private void CopyBoxRing(ScreenRect outer, ScreenRect last)
    {
        CopyFourRectangles(
            VideoPages.Visible,
            VideoPages.Hidden,
            new ScreenRect(outer.Left, outer.Top, outer.Right, last.Top),
            new ScreenRect(outer.Left, last.Bottom, outer.Right, outer.Bottom),
            new ScreenRect(outer.Left, last.Top, last.Left, last.Bottom),
            new ScreenRect(last.Right, last.Top, outer.Right, last.Bottom));
    }

    // The four strips between the last box and the new, smaller one: above, below, left and right of the new one.
    private void CopyBoxFrame(ScreenRect inner, ScreenRect last)
    {
        CopyFourRectangles(
            VideoPages.Visible,
            VideoPages.Hidden,
            new ScreenRect(last.Left, last.Top, last.Right, inner.Top),
            new ScreenRect(last.Left, inner.Bottom, last.Right, last.Bottom),
            new ScreenRect(last.Left, inner.Top, inner.Left, inner.Bottom),
            new ScreenRect(inner.Right, inner.Top, last.Right, inner.Bottom));
    }

    /// <summary>
    /// Copies what a vertical-band push uncovered: the band of columns between the last position and the new one (or from the screen's edge to the
    /// new one when there is no last position), as a rectangle over the whole height.
    /// </summary>
    /// <param name="direction">8 (from the left edge) or 9 (from the right edge)</param>
    /// <param name="source">the surface copied from</param>
    /// <param name="destination">the surface copied to</param>
    /// <param name="position">the new column</param>
    /// <param name="last">the last column, or -1 for none</param>
    /// <returns>1</returns>
    // orig: sub_972D8 exe 0x903E8 matched; tests: TransitionTests
    // DIVERGENCE: a direction other than 8 and 9 copies a rectangle of uninitialised stack in the original; here nothing
    public int CopyColumnBand(byte direction, int source, int destination, short position, short last)
    {
        ScreenRect area;
        if (last == -1)
        {
            if (direction == 8)
            {
                area = new ScreenRect(0, 0, position, Screen320.LastRow);
            }
            else if (direction == 9)
            {
                area = new ScreenRect(position, 0, Screen320.LastColumn, Screen320.LastRow);
            }
            else
            {
                return 1;
            }
        }
        else if (direction == 8)
        {
            area = new ScreenRect(last, 0, position, Screen320.LastRow);
        }
        else if (direction == 9)
        {
            area = new ScreenRect(position, 0, last, Screen320.LastRow);
        }
        else
        {
            return 1;
        }
        CopyRectangle(source, destination, area);
        return 1;
    }

    /// <summary>
    /// Copies what a horizontal-band push uncovered: the band of rows between the last position and the new one (or from the screen's edge to the
    /// new one when there is no last position), as a rectangle over the whole width.
    /// </summary>
    /// <param name="direction">6 (from the top edge) or 7 (from the bottom edge)</param>
    /// <param name="source">the surface copied from</param>
    /// <param name="destination">the surface copied to</param>
    /// <param name="position">the new row</param>
    /// <param name="last">the last row, or -1 for none</param>
    /// <returns>1</returns>
    // orig: sub_9734F exe 0x9045F matched; tests: TransitionTests
    // DIVERGENCE: a direction other than 6 and 7 copies a rectangle of uninitialised stack in the original; here nothing
    public int CopyRowBand(byte direction, int source, int destination, short position, short last)
    {
        ScreenRect area;
        if (last == -1)
        {
            if (direction == 6)
            {
                area = new ScreenRect(0, 0, Screen320.LastColumn, position);
            }
            else if (direction == 7)
            {
                area = new ScreenRect(0, position, Screen320.LastColumn, Screen320.LastRow);
            }
            else
            {
                return 1;
            }
        }
        else if (direction == 6)
        {
            area = new ScreenRect(0, last, Screen320.LastColumn, position);
        }
        else if (direction == 7)
        {
            area = new ScreenRect(0, position, Screen320.LastColumn, last);
        }
        else
        {
            return 1;
        }
        CopyRectangle(source, destination, area);
        return 1;
    }
}
