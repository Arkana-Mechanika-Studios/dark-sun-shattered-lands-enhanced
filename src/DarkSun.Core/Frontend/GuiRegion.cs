namespace DarkSun.Core.Frontend;

/// <summary>
/// A clip region: up to sixteen rectangles and the rectangle that bounds them, the 138-byte record the drawing context and the clip algebra pass
/// around (a count word, the bounds at +2, the rectangles from +0x0A, eight bytes each). The bounds are the business of the code that edits the
/// region (the original recomputes them in a separate pass after the edits), so <see cref="Add"/> leaves them alone.
/// </summary>
// orig: sub_3D9D1 exe 0x32DD1 matched (copy); sub_3DA01 exe 0x32E01 matched (append); the layout from sub_3D95E (the 0x8A-byte clear) and sub_3D982 (count 1, the first rectangle at +0x0A)
// UNCERTAIN: the word at +2 is called Bounds here (the pass sub_3F746 fills it after an edit); its role is read from its callers, not traced
public sealed partial class GuiRegion
{
    /// <summary>The number of rectangles the record holds.</summary>
    public const int Capacity = 16;

    private readonly GuiRectangle[] _rectangles = new GuiRectangle[Capacity];

    /// <summary>The count word at +0: the number of rectangles in use.</summary>
    public ushort Count { get; private set; }

    /// <summary>The rectangle at +2.</summary>
    public GuiRectangle Bounds { get; set; }

    /// <summary>Replaces the count and every slot, for a host that restores a region from a recorded state (the differential oracle's entry state).</summary>
    // orig: the count word at +0 and the sixteen rectangles from +0x0A, written directly
    internal void Restore(ushort count, ReadOnlySpan<GuiRectangle> slots)
    {
        Count = count;
        slots[..Capacity].CopyTo(_rectangles);
    }

    /// <summary>The rectangle in a slot. Slots at or above <see cref="Count"/> hold what an earlier edit left there, as in the record.</summary>
    public GuiRectangle this[int slot] => _rectangles[slot];

    /// <summary>Clears the whole 138-byte record: the count, the bounds and every slot, used or not, become zero.</summary>
    /// <returns>0 always</returns>
    // orig: sub_3D95E exe 0x32D5E matched; tests: GuiRegionClearTests
    // C: the original is _memset_0(region, 0, 0x8A) over the far pointer and answers 0; the callers that test for -1 (the region initialisers) never see it.
    public int Clear()
    {
        Count = 0;
        Bounds = default;
        Array.Clear(_rectangles);
        return 0;
    }

    /// <summary>
    /// Appends a rectangle: the slot at the count takes it and the count grows by one; a full region (sixteen) changes nothing.
    /// </summary>
    /// <returns>0, or -1 when the region already holds sixteen rectangles</returns>
    // orig: sub_3DA01 exe 0x32E01 matched; tests: GuiRegionTests
    // C: the count is compared as an unsigned word (a count of 0x8000 or more counts as full). The original copies the rectangle with gfx_copy_rect (8 bytes).
    public int Add(GuiRectangle rectangle)
    {
        if (Count >= Capacity)
        {
            return -1;
        }
        _rectangles[Count] = rectangle;
        Count++;
        return 0;
    }

    /// <summary>
    /// Copies a whole region (all 138 bytes: the count, the bounds and every slot, used or not) over another; nothing happens when either is missing.
    /// </summary>
    /// <returns>0 always</returns>
    // orig: sub_3D9D1 exe 0x32DD1 matched; tests: GuiRegionTests
    // C: the test is on the two far pointers being null; the original answers 0 in both cases.
    public static int Copy(GuiRegion? source, GuiRegion? destination)
    {
        if (source is not null && destination is not null)
        {
            destination.Count = source.Count;
            destination.Bounds = source.Bounds;
            Array.Copy(source._rectangles, destination._rectangles, Capacity);
        }
        return 0;
    }

    /// <summary>
    /// Copies a region through the thin wrapper the clip algebra calls (the same copy as <see cref="Copy"/>).
    /// </summary>
    // orig: sub_3E747 exe 0x33B47 matched; tests: GuiRegionQueryTests
    // C: the original is a void function whose body is the call to sub_3D9D1; it returns nothing.
    public static void CopyRegion(GuiRegion? source, GuiRegion? destination) => Copy(source, destination);

    /// <summary>Whether every rectangle of the region is the zero rectangle (a region with no rectangles is empty).</summary>
    /// <returns>true when the region has no rectangle or only zero rectangles</returns>
    // orig: sub_3E510 exe 0x33910 matched; tests: GuiRegionQueryTests
    // C: the rectangles are visited while the unsigned count is above the index and the first one that is not all zero ends the test with 0. The test is
    // gfx_rect_is_zero (sub_3BF29), so a rectangle is empty only when all four words are zero, not when it has no area.
    public bool IsEmpty()
    {
        for (var slot = 0; Count > slot; slot++)
        {
            if (!GuiRectangles.IsZero(_rectangles[slot]))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Whether a point lies inside any rectangle of the region, edges included.</summary>
    // orig: sub_3E553 exe 0x33953 matched; tests: GuiRegionQueryTests
    // C: the rectangles are visited while the unsigned count is above the index, each tested with gfx_rect_contains_point (sub_3BE19, signed 16-bit);
    // the first hit ends the test with 1.
    public bool Contains(int x, int y)
    {
        for (var slot = 0; Count > slot; slot++)
        {
            if (GuiRectangles.Contains(_rectangles[slot], x, y))
            {
                return true;
            }
        }
        return false;
    }
}
