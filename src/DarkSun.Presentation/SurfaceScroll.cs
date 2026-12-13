namespace DarkSun.Presentation;

/// <summary>
/// The scroll of a surface's pixels: the contents move by a number of columns and rows, and what leaves one edge either comes back in at the other (wrap) or is
/// lost, the strip it vacated being filled with one colour.
/// </summary>
/// <remarks>
/// The original cannot copy a rectangle over an overlapping one in one pass, so it cuts the border of the surface into eight blocks, saves the blocks that
/// would fall off into temporary surfaces, copies the interior across, and fills (or refills) the blocks that were vacated. This keeps that plan with the surface
/// table, the sub-surfaces and the temporary surfaces it uses, so a failed allocation, and the handles the plan takes, behave as they do there.
/// </remarks>
/// <param name="surfaces">the surface table</param>
/// <param name="canvases">the pixels behind the surfaces</param>
// orig: gfx_scroll_surface sub_1EBB4 exe 0x13FB4 asm (the tails at exe 0x142D4, 0x143B3 and 0x1440F belong to it); tests: SurfaceScrollTests
public sealed class SurfaceScroll(GraphicsSurfaces surfaces, SurfaceCanvases canvases)
{
    // The border blocks, numbered from the top-left corner clockwise (1 corner, 2 top, 3 corner, 4 right, 5 corner, 6 bottom, 7 corner, 8 left); a plan is a list of
    // (first block, last block) pairs, each pair a rectangle from the first block's top-left corner to the last block's bottom-right one.
    // orig: the eight 24-byte records at CS:52F4 (exe 0x13EF4), indexed by the direction class (columns 1 or 2, plus 3 for rows 1 or 2, less 1); the original stores the
    // blocks as byte offsets into four corner tables, here they are the block numbers
    // The pairs are: the lost block (saved first), the vacated block it wraps into; for a move on both axes the lost corner, the vacated corner, then the second
    // lost strip and the second vacated strip
    private static readonly (int First, int Last)[][] Plans =
    [
        [(3, 5), (1, 7)],
        [(1, 7), (3, 5)],
        [(7, 5), (1, 3)],
        [(7, 6), (2, 3), (5, 5), (1, 1), (3, 4), (8, 7)],
        [(1, 8), (4, 5), (7, 7), (3, 3), (6, 5), (1, 2)],
        [(1, 3), (7, 5)],
        [(4, 5), (1, 8), (3, 3), (7, 7), (1, 2), (6, 5)],
        [(2, 3), (7, 6), (1, 1), (5, 5), (8, 7), (3, 4)],
    ];

    private const ushort None = 0xFFFF;

    /// <summary>
    /// Scrolls the whole rectangle of a surface by <paramref name="dx"/> columns and <paramref name="dy"/> rows (positive moves the contents right and down).
    /// </summary>
    /// <param name="surface">the surface handle</param>
    /// <param name="dx">the columns to move, signed (only the size and the sign are used)</param>
    /// <param name="dy">the rows to move, signed</param>
    /// <param name="wrap">whether what leaves one edge comes back at the opposite one; otherwise the vacated blocks are filled with <paramref name="colour"/></param>
    /// <param name="colour">the fill colour (its low byte)</param>
    // orig: gfx_scroll_surface sub_1EBB4 exe 0x13FB4 asm (surface, dx, dy, wrap flag, colour); the callers are the text line feed and nothing else
    // C: the corner arithmetic is 16-bit; the absolute value of -32768 stays -32768, as xor / sub of the sign leaves it
    // differential present-v1-1: the moves of at most half the surface that change the rows
    // DIVERGENCE: a temporary or sub-surface the table refuses (0xFFFF) is carried on as the original does, the copies and fills then doing nothing; the deletes skip it,
    // where the original deletes whatever slot the handle 0xFFFF points at. The copy is the host's (SurfaceCanvases.CopyPixels), which moves exactly the rectangle's pixels.
    // A move along the rows alone (dy 0) copies the interior onto a rectangle overlapping it in the same rows: the original's latch copy then garbles columns at its
    // right end when the corners are not four-pixel aligned (differential present-v1-1); here every pixel moves. The game only scrolls rows (the line feed).
    public void Scroll(ushort surface, short dx, short dy, bool wrap, ushort colour)
    {
        surfaces.Select(surface);
        var view = surfaces.Active;
        var (columns, rows) = (Abs(dx), Abs(dy));
        if ((columns | rows) == 0)
        {
            return;
        }
        var (left, top, right, bottom) = (view.Left, view.Top, view.Right, view.Bottom);
        // the four tables of block corners, indexed by block number 1..8
        short[] x0 = [0, left, (short)(left + columns), (short)(right - columns + 1), (short)(right - columns + 1), (short)(right - columns + 1), (short)(left + columns), left, left];
        short[] y0 = [0, top, top, top, (short)(top + rows), (short)(bottom - rows + 1), (short)(bottom - rows + 1), (short)(bottom - rows + 1), (short)(top + rows)];
        short[] x1 = [0, (short)(left + columns - 1), (short)(right - columns), right, right, right, (short)(right - columns), (short)(left + columns - 1), (short)(left + columns - 1)];
        short[] y1 = [0, (short)(top + rows - 1), (short)(top + rows - 1), (short)(top + rows - 1), (short)(bottom - rows), bottom, bottom, bottom, (short)(bottom - rows)];

        // the direction class: 0 no move, 1 towards the high end of the axis, 2 towards the low end; the source and destination edges of the moving area follow
        var (columnClass, sourceLeft, destinationLeft) = Axis(dx, left);
        var (rowClass, sourceTop, destinationTop) = Axis(dy, top);
        var source = surfaces.CreateSub(surface, sourceLeft, sourceTop, right, bottom);
        var destination = surfaces.CreateSub(surface, destinationLeft, destinationTop, right, bottom);
        var plan = Plans[columnClass + 3 * rowClass - 1];

        // the first pair is saved into a temporary surface (and read from a sub-surface of the original), the second is the vacated block
        ushort savedA = Temporary(plan[0], x0, y0, x1, y1), lostA = Sub(surface, plan[0], x0, y0, x1, y1);
        ushort vacatedA = Sub(surface, plan[1], x0, y0, x1, y1);
        ushort savedB = None, lostB = None, vacatedB = None, savedC = None, lostC = None, vacatedC = None;
        var twoAxes = plan.Length > 2;
        if (twoAxes)
        {
            savedB = Temporary(plan[2], x0, y0, x1, y1);
            lostB = Sub(surface, plan[2], x0, y0, x1, y1);
            vacatedB = Sub(surface, plan[3], x0, y0, x1, y1);
            savedC = Temporary(plan[4], x0, y0, x1, y1);
            lostC = Sub(surface, plan[4], x0, y0, x1, y1);
            vacatedC = Sub(surface, plan[5], x0, y0, x1, y1);
        }

        if (wrap)
        {
            if (twoAxes)
            {
                canvases.CopyPixels((short)lostC, (short)savedC);
                canvases.CopyPixels((short)lostB, (short)savedB);
            }
            canvases.CopyPixels((short)lostA, (short)savedA);
        }
        canvases.CopyPixels((short)source, (short)destination);
        if (twoAxes)
        {
            Refill(wrap, savedC, vacatedC, colour);
            Release(vacatedC, lostC, savedC);
            Refill(wrap, savedB, vacatedB, colour);
            Release(vacatedB, lostB, savedB);
        }
        Refill(wrap, savedA, vacatedA, colour);
        Release(vacatedA, lostA, savedA, destination, source);
    }

    // C: the signed word -> its absolute value by xor / sub of the sign
    private static short Abs(short value) => (short)((value ^ (value >> 15)) - (value >> 15));

    // the direction class of an axis and the edges of the moving area: for a move towards the high end the content at the low edge goes to the low edge plus the move,
    // for a move towards the low end the content at the low edge plus the size goes to the low edge
    private static (int Class, short Source, short Destination) Axis(short move, short low)
    {
        if (move == 0)
        {
            return (0, low, low);
        }
        return move >= 0 ? (1, low, (short)(low + move)) : (2, (short)(low - move), low);
    }

    private ushort Temporary((int First, int Last) pair, short[] x0, short[] y0, short[] x1, short[] y1) =>
        surfaces.Create(x0[pair.First], y0[pair.First], x1[pair.Last], y1[pair.Last]);

    private ushort Sub(ushort surface, (int First, int Last) pair, short[] x0, short[] y0, short[] x1, short[] y1) =>
        surfaces.CreateSub(surface, x0[pair.First], y0[pair.First], x1[pair.Last], y1[pair.Last]);

    // the vacated block gets what fell off the opposite edge, or the fill colour
    private void Refill(bool wrap, ushort saved, ushort vacated, ushort colour)
    {
        if (wrap)
        {
            canvases.CopyPixels((short)saved, (short)vacated);
        }
        else
        {
            canvases.Fill((short)vacated, (byte)colour);
        }
    }

    private void Release(params ushort[] handles)
    {
        foreach (var handle in handles)
        {
            if (handle != None)
            {
                surfaces.Delete(handle);
            }
        }
    }
}
