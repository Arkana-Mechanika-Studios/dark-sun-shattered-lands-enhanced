namespace DarkSun.Core.Frontend;

/// <summary>
/// The rectangle helpers every draw and window routine shares. A rectangle is four signed 16-bit words (left, top, right, bottom; words 0, 2, 4, 6 of the
/// record) with inclusive right and bottom, as <see cref="GuiRectangle"/> holds them; every result is narrowed to 16 bits the way the original's word stores
/// narrow it, and no test normalises a reversed rectangle.
/// </summary>
// orig: sub_3F723 exe 0x34B23 asm; sub_3F64C exe 0x34A4C asm; sub_3F669 exe 0x34A69 asm; sub_3F6A4 exe 0x34AA4 asm; tests: GuiRectanglesTests,
// LegacyGeometryReplayTests (the maintainers' notes (not published): 16 original cases)
public static partial class GuiRectangles
{
    /// <summary>A rectangle from four words, narrowed to 16 bits each. Nothing is sorted, validated or clamped.</summary>
    // orig: sub_3F723 exe 0x34B23 asm (argument order left, top, right, bottom into words 0, 1, 2, 3)
    public static GuiRectangle Set(int left, int top, int right, int bottom) => new((short)left, (short)top, (short)right, (short)bottom);

    /// <summary>Moves a rectangle by (dx, dy): dx is added to the left and the right, dy to the top and the bottom.</summary>
    // orig: sub_3F64C exe 0x34A4C asm
    // C: each sum is a 16-bit word add, so the signed overflow wraps (32767 + 1 is -32768).
    public static GuiRectangle Offset(in GuiRectangle rectangle, int dx, int dy) =>
        new((short)(rectangle.Left + dx), (short)(rectangle.Top + dy), (short)(rectangle.Right + dx), (short)(rectangle.Bottom + dy));

    /// <summary>
    /// Whether two rectangles share at least one point on both axes: the signed intervals overlap, touching edges and a single common point included.
    /// Neither rectangle changes.
    /// </summary>
    // orig: sub_3F669 exe 0x34A69 asm (a.right < b.left, a.left > b.right, a.bottom < b.top, a.top > b.bottom each answer 0; the tests are signed word compares)
    public static bool Overlap(in GuiRectangle a, in GuiRectangle b) =>
        !(a.Right < b.Left || a.Left > b.Right || a.Bottom < b.Top || a.Top > b.Bottom);

    /// <summary>
    /// The overlap of two rectangles written into <paramref name="output"/>. The horizontal axis is decided first: when it fails nothing is written. When it
    /// succeeds, left and right are written before the vertical axis is tested, so a vertical failure leaves them in the output (and top and bottom as they were).
    /// </summary>
    /// <returns>true when the rectangles overlap and the whole output is the intersection</returns>
    // orig: sub_3F6A4 exe 0x34AA4 asm
    // C: the output is a reference because a failed call has already stored its left and right; a copy-and-return would lose that.
    // C: the failure tests are the ones the branches make (the lesser-left rectangle's right edge against the other's left edge), not "max left > min right";
    // for well-formed rectangles they agree.
    public static bool Intersect(in GuiRectangle a, in GuiRectangle b, ref GuiRectangle output)
    {
        int left, right;
        if (a.Left >= b.Left)
        {
            if (b.Right < a.Left)
            {
                return false;
            }
            left = a.Left;
            right = b.Right < a.Right ? b.Right : a.Right;
        }
        else
        {
            if (a.Right < b.Left)
            {
                return false;
            }
            left = b.Left;
            right = a.Right < b.Right ? a.Right : b.Right;
        }
        output = output with { Left = left, Right = right };
        int top, bottom;
        if (a.Top >= b.Top)
        {
            if (b.Bottom < a.Top)
            {
                return false;
            }
            top = a.Top;
            bottom = b.Bottom < a.Bottom ? b.Bottom : a.Bottom;
        }
        else
        {
            if (a.Bottom < b.Top)
            {
                return false;
            }
            top = b.Top;
            bottom = a.Bottom < b.Bottom ? a.Bottom : b.Bottom;
        }
        output = output with { Top = top, Bottom = bottom };
        return true;
    }

    /// <summary>Whether all four words are zero.</summary>
    // orig: gfx_rect_is_zero sub_3BF29 exe 0x31329 matched; tests: GuiGeometryTests
    // C: the words are 16-bit, so a value is compared as its low 16 bits.
    public static bool IsZero(GuiRectangle rectangle) =>
        (short)rectangle.Left == 0 && (short)rectangle.Top == 0 && (short)rectangle.Right == 0 && (short)rectangle.Bottom == 0;

    /// <summary>Copies a rectangle: the destination gets the source's four words.</summary>
    // orig: gfx_copy_rect sub_3BD83 exe 0x31183 matched; tests: GuiGeometryTests
    // DIVERGENCE: the original assigns through a far destination pointer; a rectangle here is a value, so the copy is returned through an out parameter.
    public static void Copy(GuiRectangle source, out GuiRectangle destination) => destination = source;

    /// <summary>Whether two rectangles hold the same four words.</summary>
    // orig: sub_3BDA3 exe 0x311A3 matched; tests: GuiGeometryTests
    // C: the original compares left, right, top, bottom in that order; the order has no effect on the answer. The words are compared as 16-bit values.
    public static bool AreEqual(GuiRectangle first, GuiRectangle second) =>
        (short)first.Left == (short)second.Left && (short)first.Right == (short)second.Right
        && (short)first.Top == (short)second.Top && (short)first.Bottom == (short)second.Bottom;

    /// <summary>Whether a point lies inside a rectangle, all four edges included.</summary>
    // orig: gfx_rect_contains_point sub_3BE19 exe 0x31219 matched; tests: GuiGeometryTests
    // C: signed 16-bit comparisons. GuiControlRecord.Contains is a different rule (a width and height record, the right and bottom edges excluded).
    public static bool Contains(GuiRectangle rectangle, int x, int y) =>
        !((short)rectangle.Left > (short)x || (short)rectangle.Right < (short)x || (short)rectangle.Top > (short)y || (short)rectangle.Bottom < (short)y);

    /// <summary>
    /// Whether two rectangles overlap: the x ranges intersect and the y ranges intersect, where a range intersects another when one of its ends lies
    /// inside the other or it lies wholly outside both ends of the other. The ranges are taken as given: a reversed range (left above right) is not swapped.
    /// </summary>
    /// <returns>true when both axes intersect</returns>
    // orig: sub_39411 exe 0x2E811 asm; tests: GuiGeometryTests
    // C: signed 16-bit comparisons, the first rectangle's range being the one the second is tested against: (second.low inside first) or (second.high inside
    // first) or (second.low at or below first.low and second.high at or above first.high). The x axis is decided before the y axis; neither has a side effect.
    public static bool Overlaps(GuiRectangle first, GuiRectangle second) =>
        RangeIntersects((short)first.Left, (short)first.Right, (short)second.Left, (short)second.Right)
        && RangeIntersects((short)first.Top, (short)first.Bottom, (short)second.Top, (short)second.Bottom);

    private static bool RangeIntersects(short low, short high, short otherLow, short otherHigh) =>
        (otherLow >= low && otherLow <= high) || (otherHigh >= low && otherHigh <= high) || (otherLow <= low && otherHigh >= high);
}
