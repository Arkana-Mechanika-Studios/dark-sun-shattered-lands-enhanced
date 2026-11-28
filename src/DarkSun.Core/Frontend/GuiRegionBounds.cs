namespace DarkSun.Core.Frontend;

/// <summary>The pass that recomputes a clip region's bounding rectangle after the region was edited.</summary>
// orig: sub_3F746 exe 0x34B46 asm (checked against the disassembly, which also gives the near helper CS:0133 = sub_3F723, the rectangle setter); tests: GuiRegionBoundsTests,
// RegionBoundsReplayTests (2 original cases, the maintainers' notes (not published))
public static class GuiRegionBounds
{
    // the bounds start as an inverted rectangle so that the first rectangle replaces every edge: the minima at 0x7FFF, the maxima at 0x8001 (-32767)
    private const int MinimumStart = 0x7FFF;
    private const int MaximumStart = 0x8001;

    /// <summary>
    /// Sets the region's bounds to the smallest rectangle that holds every used rectangle (the minimum of the lefts and tops, the maximum of the rights and
    /// bottoms). A region with no rectangle is cleared instead (count, bounds and every slot become zero).
    /// </summary>
    /// <returns>1 when the bounds were computed; 0 (the answer of the clear) for an empty region</returns>
    // C: the edges are signed words and are compared as such; the original walks the slots from the last used one down to the first, which does not change a
    // minimum or a maximum. The bounds are first set to (0x7FFF, 0x7FFF, 0x8001, 0x8001) with sub_3F723 and only replaced when a rectangle goes beyond them,
    // so a rectangle whose right (or bottom) edge is -32768 leaves the bounds' edge at -32767.
    // C: the original reads the count as a word and decrements it; the region here never holds more than sixteen.
    public static int Recompute(GuiRegion region)
    {
        ArgumentNullException.ThrowIfNull(region);
        if (region.Count == 0)
        {
            return region.Clear();
        }
        var bounds = GuiRectangles.Set(MinimumStart, MinimumStart, MaximumStart, MaximumStart);
        var (left, top, right, bottom) = (bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
        for (var slot = region.Count - 1; slot >= 0; slot--)
        {
            var rectangle = region[slot];
            if ((short)rectangle.Right > right)
            {
                right = (short)rectangle.Right;
            }
            if ((short)rectangle.Left < left)
            {
                left = (short)rectangle.Left;
            }
            if ((short)rectangle.Bottom > bottom)
            {
                bottom = (short)rectangle.Bottom;
            }
            if ((short)rectangle.Top < top)
            {
                top = (short)rectangle.Top;
            }
        }
        region.Bounds = new GuiRectangle(left, top, right, bottom);
        return 1;
    }
}
