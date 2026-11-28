namespace DarkSun.Core.World;

/// <summary>
/// Where a new item rests: the position is searched in the visible list (sorted by y, then x); while another object stands exactly there, the
/// position slides by cumulative steps of 4 and is searched again.
/// </summary>
// orig: sub_7CAAB exe 0x740FB (overlay 177, far 4281:005C; mechanical asm): the bisection over DS:6690 (count DS:1F72, 8-byte records, x at +0 and y at +2)
// C: the slide keeps two accumulators; each round lowers x's first (when equal) or y's, then adds BOTH accumulators to the position
// DIVERGENCE: an empty visible list leaves the position unchanged (the original bisects from index 0xFFFF)
public static class ItemRestPosition
{
    private const int Step = 4;

    /// <summary>The position an item created at (x, y) takes.</summary>
    public static (int X, int Y) Find(VisibleObjects visible, int x, int y)
    {
        var px = (ushort)x;
        var py = (ushort)y;
        short accX = 0, accY = 0;
        ushort X(int i) => visible.Get(i).X;
        ushort Y(int i) => visible.Get(i).Y;
        while (visible.Count > 0)
        {
            ushort lo = 0;
            var hi = (ushort)(visible.Count - 1);
            var mid = (ushort)(hi >> 1);
            while (true)
            {
                var (ry, rx) = (Y(mid), X(mid));
                if (ry == py && rx == px || lo >= hi)
                {
                    break;
                }
                if (ry < py || ry == py && rx < px)
                {
                    if (lo == mid)
                    {
                        mid = hi;
                        continue;
                    }
                    lo = mid;
                }
                else if (ry > py || ry == py && rx > px)
                {
                    if (hi == mid)
                    {
                        lo = hi;
                        continue;
                    }
                    hi = mid;
                }
                else
                {
                    break;
                }
                mid = (ushort)((hi + lo) >> 1);
            }
            if (Y(mid) != py || X(mid) != px)
            {
                break;
            }
            if (accX == accY)
            {
                accX -= Step;
            }
            else
            {
                accY -= Step;
            }
            px = (ushort)(px + accX);
            py = (ushort)(py + accY);
        }
        return (px, py);
    }
}
