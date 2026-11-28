namespace DarkSun.Core.Cinematics;

// The routines that choose which part of the screen a step of a wipe uncovers and copy it. The direction codes are the effect's: 0 and 1 the two
// directions of the row-by-row effects, 2 to 5 the four corner slides, 0x0A and 0x0B the two directions of the band effect.
public sealed partial class Transition
{
    /// <summary>
    /// Works out the part of the wipe rectangle a corner slide has just uncovered, copies it from the visible page to the hidden one and keeps the
    /// rectangle as the previous one.
    /// </summary>
    /// <param name="direction">the corner slide, 2 to 5 (other codes copy the whole rectangle)</param>
    // orig: sub_96B1F exe 0x8FC2F asm (checked against the disassembly); tests: TransitionTests
    // C: with an edge of the previous rectangle unset (-1) nothing is copied and the previous rectangle is kept; with only its bottom unset the whole
    // current rectangle is copied (a slide that has not started); a code outside 2 to 5 with a complete previous rectangle returns without copying
    public void UpdateWipeRectangle(byte direction)
    {
        var current = _state.Current;
        var previous = _state.Previous;
        var rect = current;
        if (previous.Left == ScreenRect.Unset || previous.Right == ScreenRect.Unset || previous.Top == ScreenRect.Unset)
        {
            return;
        }
        if (previous.Bottom != ScreenRect.Unset)
        {
            switch (direction)
            {
                case 4:
                    if (current.Left > 0)
                    {
                        rect = rect with { Left = previous.Left };
                    }
                    if (current.Bottom < Screen320.Height - 1)
                    {
                        rect = rect with { Bottom = previous.Bottom };
                    }
                    break;
                case 3:
                    if (current.Right < Screen320.Width - 1)
                    {
                        rect = rect with { Right = previous.Right };
                    }
                    if (current.Top > 0)
                    {
                        rect = rect with { Top = previous.Top };
                    }
                    break;
                case 2:
                    if (current.Left > 0)
                    {
                        rect = rect with { Left = previous.Left };
                    }
                    if (current.Bottom > 0)
                    {
                        rect = rect with { Bottom = previous.Bottom };
                    }
                    break;
                case 5:
                    if (current.Right < Screen320.Width - 1)
                    {
                        rect = rect with { Right = previous.Right };
                    }
                    if (current.Top < Screen320.Height - 1)
                    {
                        rect = rect with { Top = previous.Top };
                    }
                    break;
                default:
                    return;
            }
        }
        if (direction is 2 or 5)
        {
            rect = rect with { Top = rect.Bottom, Bottom = rect.Top };
        }
        CopyRectangle(VideoPages.Visible, VideoPages.Hidden, rect);
        _state.Previous = current;
    }

    /// <summary>
    /// Copies what a corner slide uncovered between two rectangles, as two rectangles: the part of the new rectangle outside the old one. With an
    /// edge of the old rectangle unset the whole new rectangle is copied.
    /// </summary>
    /// <param name="direction">the corner slide, 2 to 5</param>
    /// <param name="source">the surface copied from</param>
    /// <param name="destination">the surface copied to</param>
    /// <param name="area">the new rectangle</param>
    /// <param name="old">the old rectangle</param>
    /// <returns>1</returns>
    // orig: sub_971C1 exe 0x902D1 asm (checked against the disassembly); tests: TransitionTests
    // DIVERGENCE: a direction outside 2 to 5 (with a complete old rectangle) copies two rectangles of uninitialised stack in the original; here nothing
    public int CopyExposedCorner(byte direction, int source, int destination, ScreenRect area, ScreenRect old)
    {
        if (old.IsUnset)
        {
            CopyRectangle(source, destination, area);
            return 1;
        }
        ScreenRect first;
        ScreenRect second;
        switch (direction)
        {
            case 2:
                first = new ScreenRect(old.Right, old.Top, area.Right, old.Bottom);
                second = new ScreenRect(old.Left, old.Bottom, area.Right, area.Bottom);
                break;
            case 3:
                first = new ScreenRect(area.Left, area.Top, old.Left, old.Bottom);
                second = new ScreenRect(area.Left, old.Bottom, area.Right, area.Bottom);
                break;
            case 4:
                first = new ScreenRect(area.Left, area.Top, area.Right, old.Top);
                second = new ScreenRect(old.Right, old.Top, area.Right, area.Bottom);
                break;
            case 5:
                first = new ScreenRect(area.Left, area.Top, old.Right, old.Top);
                second = new ScreenRect(area.Left, old.Top, old.Left, area.Bottom);
                break;
            default:
                return 1;
        }
        CopyTwoRectangles(source, destination, first, second);
        return 1;
    }

    /// <summary>
    /// Copies what a wipe uncovered between two rectangles, as up to four rectangles: the part of the new rectangle outside the old one, split along
    /// the old one's edges.
    /// </summary>
    /// <param name="direction">0 or 1 (other codes copy nothing)</param>
    /// <param name="source">the surface copied from</param>
    /// <param name="destination">the surface copied to</param>
    /// <param name="area">the new rectangle</param>
    /// <param name="old">the old rectangle (an unset edge: copy the whole new rectangle)</param>
    /// <returns>1</returns>
    // orig: sub_96E49 exe 0x8FF59 asm (checked against the disassembly); tests: TransitionTests
    // C: a new rectangle that reaches past both the top and the bottom of the screen is copied as the two side strips of the old one (first test for
    // direction 0, second for direction 1, which tests the unset old rectangle first); the rest is split into four bands, differently for the two
    // directions
    public int CopyExposedBands(byte direction, int source, int destination, ScreenRect area, ScreenRect old)
    {
        if (direction != 0 && direction != 1)
        {
            return 1;
        }
        if (direction == 1 && old.IsUnset)
        {
            CopyRectangle(source, destination, area);
            return 1;
        }
        if (area.Top < 0 && area.Bottom > Screen320.Height - 1)
        {
            CopyTwoRectangles(
                source,
                destination,
                new ScreenRect(old.Left, 0, area.Left, Screen320.Height - 1),
                new ScreenRect(area.Right, 0, old.Right, Screen320.Height - 1));
            return 1;
        }
        ScreenRect first;
        ScreenRect second;
        ScreenRect third;
        ScreenRect fourth;
        if (direction == 1)
        {
            first = new ScreenRect(area.Left, area.Top, area.Right, old.Top);
            second = new ScreenRect(area.Left, old.Bottom, area.Right, area.Bottom);
            third = new ScreenRect(area.Left, old.Top, old.Left, old.Bottom);
            fourth = new ScreenRect(old.Right, old.Top, area.Right, old.Bottom);
        }
        else if (old.IsUnset)
        {
            first = new ScreenRect(0, 0, Screen320.Width - 1, area.Top);
            second = new ScreenRect(0, area.Bottom, Screen320.Width - 1, Screen320.Height - 1);
            third = new ScreenRect(0, area.Top, area.Left, area.Bottom);
            fourth = new ScreenRect(area.Right, area.Top, Screen320.Width - 1, area.Bottom);
        }
        else
        {
            first = new ScreenRect(old.Left, old.Top, old.Right, area.Top);
            second = new ScreenRect(old.Left, area.Bottom, old.Right, old.Bottom);
            third = new ScreenRect(old.Left, area.Top, area.Left, area.Bottom);
            fourth = new ScreenRect(area.Right, area.Top, old.Right, area.Bottom);
        }
        CopyFourRectangles(source, destination, first, second, third, fourth);
        return 1;
    }

    /// <summary>
    /// Copies, row by row, the pixels a row effect uncovered between the new edge table and the old one, to the hidden page.
    /// </summary>
    /// <param name="surface">the surface the pixels come from</param>
    /// <param name="direction">1 (copy the area outside the edges) or 0 (copy the area between them); other codes copy nothing</param>
    /// <param name="edges">the new edges</param>
    /// <param name="old">the old edges</param>
    /// <returns>1</returns>
    // orig: sub_96C30 exe 0x8FD40 asm (checked against the disassembly); tests: TransitionTests
    public int CopyExposedRows(int surface, byte direction, EdgeTable edges, EdgeTable old)
    {
        if (direction == 1)
        {
            for (var y = 0; y < EdgeTable.Rows; y++)
            {
                if (edges.Left(y) == ScreenRect.Unset || edges.Right(y) == ScreenRect.Unset)
                {
                    continue;
                }
                if (old.Left(y) == ScreenRect.Unset || old.Right(y) == ScreenRect.Unset)
                {
                    CopyPixels(surface, edges.Left(y), y, edges.Right(y), y);
                }
                else if (old.Left(y) == edges.Left(y) && old.Right(y) == edges.Right(y))
                {
                    CopyPixels(surface, 0, y, old.Left(y), y);
                    CopyPixels(surface, old.Right(y), y, Screen320.Width - 1, y);
                }
                else
                {
                    CopyPixels(surface, edges.Left(y), y, old.Left(y), y);
                    CopyPixels(surface, old.Right(y), y, edges.Right(y), y);
                }
            }
        }
        else if (direction == 0)
        {
            for (var y = 0; y < EdgeTable.Rows; y++)
            {
                if (edges.Left(y) == 0 && edges.Right(y) == Screen320.Width - 1)
                {
                    continue;
                }
                if (old.Left(y) == ScreenRect.Unset || old.Right(y) == ScreenRect.Unset)
                {
                    CopyPixels(surface, 0, y, edges.Left(y), y);
                    CopyPixels(surface, edges.Right(y), y, Screen320.Width - 1, y);
                }
                else if (old.Left(y) == edges.Left(y) && old.Right(y) == edges.Right(y))
                {
                    CopyPixels(surface, old.Left(y), y, old.Right(y), y);
                }
                else
                {
                    CopyPixels(surface, old.Left(y), y, edges.Left(y), y);
                    CopyPixels(surface, edges.Right(y), y, old.Right(y), y);
                }
            }
        }
        return 1;
    }

    /// <summary>
    /// Copies, row by row, the pixels a slide uncovered, to the hidden page: for the vertical slides (2 and 4) the span between the old left edge and
    /// the new one, for the horizontal slides (3 and 5) the span between the new left edge and the old one.
    /// </summary>
    /// <param name="surface">the surface the pixels come from</param>
    /// <param name="direction">the slide, 2 to 5 (other codes copy nothing)</param>
    /// <param name="edges">the new left edges (the right word is read by the vertical slides)</param>
    /// <param name="old">the old left edges</param>
    /// <returns>1</returns>
    // orig: sub_970CB exe 0x901DB asm (checked against the disassembly); tests: TransitionTests
    // C: a row whose old edge is unset is copied only when the new edge is set and (for 2 and 4) the new right word is not 0, or (for 3 and 5) the new
    // left edge is not 0; a row with an old edge is copied from the old edge to the new one even when the new one is unset (an empty span)
    public int CopyExposedSpans(int surface, byte direction, EdgeTable edges, EdgeTable old)
    {
        if (direction is 2 or 4)
        {
            for (var y = 0; y < EdgeTable.Rows; y++)
            {
                if (old.Left(y) == ScreenRect.Unset)
                {
                    if (edges.Right(y) == 0 || edges.Left(y) == ScreenRect.Unset)
                    {
                        continue;
                    }
                    CopyPixels(surface, 0, y, edges.Left(y), y);
                }
                else
                {
                    CopyPixels(surface, old.Left(y), y, edges.Left(y), y);
                }
            }
        }
        else if (direction is 3 or 5)
        {
            for (var y = 0; y < EdgeTable.Rows; y++)
            {
                if (old.Left(y) == ScreenRect.Unset)
                {
                    if (edges.Left(y) == 0 || edges.Left(y) == ScreenRect.Unset)
                    {
                        continue;
                    }
                    CopyPixels(surface, edges.Left(y), y, Screen320.Width - 1, y);
                }
                else
                {
                    if (edges.Left(y) == ScreenRect.Unset)
                    {
                        continue;
                    }
                    CopyPixels(surface, edges.Left(y), y, old.Left(y), y);
                }
            }
        }
        return 1;
    }

    /// <summary>
    /// Copies the bands an iris-style effect uncovered between the new edge table and the old one, from a surface to another, as full-width
    /// horizontal bands (direction 0x0B) or full-height vertical bands (0x0A).
    /// </summary>
    /// <param name="direction">0x0A or 0x0B (other codes copy nothing)</param>
    /// <param name="source">the surface copied from</param>
    /// <param name="destination">the surface copied to</param>
    /// <param name="edges">the new edges</param>
    /// <param name="old">the old edges</param>
    /// <param name="count">the index of the last row of the edge tables to use</param>
    // orig: sub_973D5 exe 0x904E5 asm (checked against the disassembly); tests: TransitionTests
    // C: the rows are walked while the index is below count + 1 compared unsigned (a count of 0xFFFF walks none) and then, when no row had an unset old
    // edge, the first band is the one between the old and the new right words of row 0 and the last band is the one between the new and the old left
    // words of row count
    public void CopyBands(byte direction, int source, int destination, EdgeTable edges, EdgeTable old, ushort count)
    {
        if (direction != 0x0A && direction != 0x0B)
        {
            return;
        }
        var horizontal = direction == 0x0B;
        var any = false;
        for (var row = 0; (ushort)(count + 1) > row; row++)
        {
            if (old.Left(row) == ScreenRect.Unset || old.Right(row) == ScreenRect.Unset)
            {
                CopyBand(horizontal, source, destination, edges.Left(row), edges.Right(row));
                any = true;
            }
        }
        if (any)
        {
            return;
        }
        CopyBand(horizontal, source, destination, old.Right(0), edges.Right(0));
        for (var row = 1; row < count; row++)
        {
            CopyBand(horizontal, source, destination, edges.Left(row), old.Left(row));
            CopyBand(horizontal, source, destination, old.Right(row), edges.Right(row));
        }
        CopyBand(horizontal, source, destination, edges.Left(count), old.Left(count));
    }

    // One band of CopyBands: the whole width between two rows, or the whole height between two columns.
    private void CopyBand(bool horizontal, int source, int destination, short from, short to)
    {
        CopyRectangle(
            source,
            destination,
            horizontal ? new ScreenRect(0, from, Screen320.Width - 1, to) : new ScreenRect(from, 0, to, Screen320.Height - 1));
    }
}
