namespace DarkSun.Core.Frontend;

// The clip algebra: the operations that build a new region from regions and rectangles. Every one works in a scratch region of its own and copies it over the
// output at the end, so an output that is also an input (the callers pass the same region twice) gives the same result, and a failure (-1: more than sixteen
// rectangles) leaves the output as it was.
public sealed partial class GuiRegion
{
    /// <summary>Makes the region hold one rectangle: it is cleared, its count is 1, the rectangle is in slot 0 and the bounds are recomputed.</summary>
    /// <param name="rectangle">the rectangle (copied)</param>
    /// <returns>what the bounds pass answers, which is 1 (the region is not empty)</returns>
    // orig: sub_3D982 exe 0x32D82 matched; tests: GuiRegionAlgebraTests
    // C: the source has no return statement after the bounds pass, so the answer is whatever that call left in AX: GuiRegionBounds.Recompute's 1. The test for -1 after the
    // clear can not happen (the clear answers 0). The slot is written through gfx_copy_rect, after the count.
    public int SetToRectangle(GuiRectangle rectangle)
    {
        if (Clear() == -1)
        {
            return -1;
        }
        Count = 1;
        _rectangles[0] = rectangle;
        return GuiRegionBounds.Recompute(this);
    }

    /// <summary>The overlap of two regions: every rectangle of the first against every rectangle of the second.</summary>
    /// <param name="first">the first region</param>
    /// <param name="second">the second region</param>
    /// <param name="output">receives the overlaps, in the order first-major; it may be one of the inputs</param>
    /// <returns>0, or -1 when the overlaps need more than sixteen rectangles (the output is then unchanged)</returns>
    // orig: sub_3E5E5 exe 0x339E5 matched; tests: GuiRegionAlgebraTests
    // C: the counts are unsigned words read at each step; a pair that does not overlap adds nothing; the scratch region is cleared first (that clear answers 0, so its -1 test
    // is dormant); the bounds are recomputed before the copy.
    public static int Intersect(GuiRegion first, GuiRegion second, GuiRegion output)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        ArgumentNullException.ThrowIfNull(output);
        var scratch = new GuiRegion();
        var overlap = default(GuiRectangle);
        for (var i = 0; first.Count > i; i++)
        {
            for (var j = 0; second.Count > j; j++)
            {
                if (GuiRectangles.Intersect(first._rectangles[i], second._rectangles[j], ref overlap) && scratch.Add(overlap) == -1)
                {
                    return -1;
                }
            }
        }
        return Finish(scratch, output);
    }

    /// <summary>The overlap of every rectangle of a region with one rectangle; the rectangles that do not overlap it are dropped.</summary>
    /// <param name="region">the region</param>
    /// <param name="rectangle">the rectangle</param>
    /// <param name="output">receives the overlaps; it may be the input region</param>
    /// <returns>0 always</returns>
    // orig: sub_3DA48 exe 0x32E48 matched; tests: GuiRegionAlgebraTests
    // C: the answer of the append is not tested: the overlaps of a region of at most sixteen rectangles never fill the scratch region past sixteen, so it is always accepted.
    public static int IntersectRectangle(GuiRegion region, GuiRectangle rectangle, GuiRegion output)
    {
        ArgumentNullException.ThrowIfNull(region);
        ArgumentNullException.ThrowIfNull(output);
        var scratch = new GuiRegion();
        var overlap = default(GuiRectangle);
        for (var slot = 0; region.Count > slot; slot++)
        {
            if (GuiRectangles.Intersect(region._rectangles[slot], rectangle, ref overlap))
            {
                scratch.Add(overlap);
            }
        }
        Finish(scratch, output);
        return 0;
    }

    /// <summary>A copy of a region with every rectangle moved by (dx, dy).</summary>
    /// <param name="region">the region</param>
    /// <param name="dx">added to the left and right edges (a word)</param>
    /// <param name="dy">added to the top and bottom edges (a word)</param>
    /// <param name="output">receives the moved region; it may be the input region</param>
    /// <returns>0 always</returns>
    // orig: sub_3E766 exe 0x33B66 matched; tests: GuiRegionAlgebraTests
    // C: only the rectangles in use are moved (the count is read as an unsigned word); the sums wrap at 16 bits (GuiRectangles.Offset); the scratch region is a copy of the input, so
    // the unused slots come along unchanged; the bounds are recomputed before the copy.
    public static int Translate(GuiRegion region, int dx, int dy, GuiRegion output)
    {
        ArgumentNullException.ThrowIfNull(region);
        ArgumentNullException.ThrowIfNull(output);
        var scratch = new GuiRegion();
        Copy(region, scratch);
        for (var slot = 0; slot < scratch.Count; slot++)
        {
            scratch._rectangles[slot] = GuiRectangles.Offset(scratch._rectangles[slot], dx, dy);
        }
        Finish(scratch, output);
        return 0;
    }

    /// <summary>
    /// A region with a rectangle cut out: every rectangle of the region that the cut touches is replaced by the pieces of it that remain (up to four: the strips above,
    /// left of, right of and below the cut), the others are kept whole.
    /// </summary>
    /// <param name="region">the region</param>
    /// <param name="rectangle">the rectangle to cut out; an all-zero rectangle cuts nothing</param>
    /// <param name="output">receives the rest; it may be the input region</param>
    /// <returns>0, or -1 when the pieces need more than sixteen rectangles (the output is then unchanged)</returns>
    // orig: sub_3DADB exe 0x32EDB matched; tests: GuiRegionAlgebraTests
    // C: a rectangle that does not overlap the cut is kept as it is; one the cut covers entirely (the overlap equals it) disappears. Otherwise the original tests which edges
    // the overlap shares with the rectangle, in this order (a rectangle edge is the same word as the overlap's): left and top; right and top; right and bottom; left and bottom; top;
    // right; bottom; left; none. Each case emits its strips in a fixed order, and every strip is appended with the capacity test, so a full scratch region ends the routine with -1.
    // The strips are the rectangle's own words and the overlap's words plus or minus 1, all stored as 16-bit words (GuiRectangles.Set). The test for -1 after the clear is dormant.
    public static int SubtractRectangle(GuiRegion region, GuiRectangle rectangle, GuiRegion output)
    {
        ArgumentNullException.ThrowIfNull(region);
        ArgumentNullException.ThrowIfNull(output);
        if (GuiRectangles.IsZero(rectangle))
        {
            Copy(region, output);
            return 0;
        }
        var scratch = new GuiRegion();
        var cut = default(GuiRectangle);
        for (var slot = 0; region.Count > slot; slot++)
        {
            var whole = region._rectangles[slot];
            if (!GuiRectangles.Intersect(whole, rectangle, ref cut))
            {
                if (scratch.Add(whole) == -1)
                {
                    return -1;
                }
                continue;
            }
            if (GuiRectangles.AreEqual(whole, cut))
            {
                continue;
            }
            foreach (var piece in Remainder(whole, cut))
            {
                if (scratch.Add(piece) == -1)
                {
                    return -1;
                }
            }
        }
        return Finish(scratch, output);
    }

    /// <summary>A region with another region cut out: the rectangles of the second are cut out of the first one after the other.</summary>
    /// <param name="region">the region to cut</param>
    /// <param name="cut">the region to cut out; when it is empty the first is copied</param>
    /// <param name="output">receives the rest; it may be either input</param>
    /// <returns>0, or -1 when a cut needed more than sixteen rectangles (the output is then unchanged)</returns>
    // orig: sub_3E69A exe 0x33A9A matched; tests: GuiRegionAlgebraTests
    // C: the emptiness test is sub_3E510 (all four words zero, not "no area"); the rectangles of the second region are visited while the unsigned count is above the index; each cut
    // is SubtractRectangle with the scratch region as input and output; the bounds are recomputed after the last cut and the region is copied onto itself through the wrapper
    // sub_3E747 (a no-op) before the copy out.
    public static int SubtractRegion(GuiRegion region, GuiRegion cut, GuiRegion output)
    {
        ArgumentNullException.ThrowIfNull(region);
        ArgumentNullException.ThrowIfNull(cut);
        ArgumentNullException.ThrowIfNull(output);
        if (cut.IsEmpty())
        {
            Copy(region, output);
            return 0;
        }
        var scratch = new GuiRegion();
        Copy(region, scratch);
        for (var slot = 0; cut.Count > slot; slot++)
        {
            if (SubtractRectangle(scratch, cut._rectangles[slot], scratch) == -1)
            {
                return -1;
            }
        }
        GuiRegionBounds.Recompute(scratch);
        CopyRegion(scratch, scratch);
        Copy(scratch, output);
        return 0;
    }

    /// <summary>A region with a rectangle added: the rectangle is cut out of the region first (so no rectangle overlaps it), then appended whole.</summary>
    /// <param name="region">the region</param>
    /// <param name="rectangle">the rectangle to add; an all-zero rectangle adds nothing</param>
    /// <param name="output">receives the union; it may be the input region</param>
    /// <returns>0, or -1 when the cut or the append needed more than sixteen rectangles (the output is then unchanged)</returns>
    // orig: sub_3E7D7 exe 0x33BD7 matched; tests: GuiRegionAlgebraTests
    // C: the cut is SubtractRectangle on the scratch copy (in place); the append is Add; the bounds are recomputed before the copy out.
    public static int UnionRectangle(GuiRegion region, GuiRectangle rectangle, GuiRegion output)
    {
        ArgumentNullException.ThrowIfNull(region);
        ArgumentNullException.ThrowIfNull(output);
        if (GuiRectangles.IsZero(rectangle))
        {
            Copy(region, output);
            return 0;
        }
        var scratch = new GuiRegion();
        Copy(region, scratch);
        if (SubtractRectangle(scratch, rectangle, scratch) == -1 || scratch.Add(rectangle) == -1)
        {
            return -1;
        }
        return Finish(scratch, output);
    }

    // the tail every operation shares: the bounds of the scratch region, then its copy over the output
    private static int Finish(GuiRegion scratch, GuiRegion output)
    {
        GuiRegionBounds.Recompute(scratch);
        Copy(scratch, output);
        return 0;
    }

    // the pieces of a rectangle that a cut which overlaps it (and is not the whole of it) leaves, in the order the original appends them
    private static IEnumerable<GuiRectangle> Remainder(GuiRectangle whole, GuiRectangle cut)
    {
        // the rectangle and the overlap are words; the edges beyond the cut are the cut's words plus or minus one
        var (l, t, r, b) = (ToWord(whole.Left), ToWord(whole.Top), ToWord(whole.Right), ToWord(whole.Bottom));
        var (cl, ct, cr, cb) = (ToWord(cut.Left), ToWord(cut.Top), ToWord(cut.Right), ToWord(cut.Bottom));
        var shareLeft = l == cl;
        var shareTop = t == ct;
        var shareRight = r == cr;
        var shareBottom = b == cb;
        GuiRectangle Rect(int left, int top, int right, int bottom) => GuiRectangles.Set(left, top, right, bottom);
        GuiRectangle Below() => Rect(l, cb + 1, r, b);
        GuiRectangle Above() => Rect(l, t, r, ct - 1);
        if (shareLeft && shareTop)
        {
            if (shareRight)
            {
                return [Below()];
            }
            if (shareBottom)
            {
                return [Rect(cr + 1, t, r, b)];
            }
            return [Rect(cr + 1, ct, r, cb), Below()];
        }
        if (shareRight && shareTop)
        {
            if (shareBottom)
            {
                return [Rect(l, t, cl - 1, b)];
            }
            return [Rect(l, t, cl - 1, cb), Below()];
        }
        if (shareRight && shareBottom)
        {
            if (shareLeft)
            {
                return [Above()];
            }
            return [Above(), Rect(l, ct, cl - 1, cb)];
        }
        if (shareLeft && shareBottom)
        {
            return [Above(), Rect(cr + 1, ct, r, b)];
        }
        if (shareTop)
        {
            if (shareBottom)
            {
                return [Rect(l, t, cl - 1, b), Rect(cr + 1, t, r, b)];
            }
            return [Rect(l, ct, cl - 1, cb), Rect(cr + 1, ct, r, cb), Below()];
        }
        if (shareRight)
        {
            if (shareLeft)
            {
                return [Above(), Below()];
            }
            return [Above(), Rect(l, ct, cl - 1, cb), Below()];
        }
        if (shareBottom)
        {
            return [Above(), Rect(l, ct, cl - 1, cb), Rect(cr + 1, ct, r, b)];
        }
        if (shareLeft)
        {
            return [Above(), Rect(cr + 1, ct, r, cb), Below()];
        }
        return [Above(), Rect(l, ct, cl - 1, cb), Rect(cr + 1, ct, r, cb), Below()];
    }

    private static int ToWord(int value) => (short)value;
}
