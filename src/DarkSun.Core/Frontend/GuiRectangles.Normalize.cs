namespace DarkSun.Core.Frontend;

public static partial class GuiRectangles
{
    /// <summary>
    /// Puts a rectangle's corners in order: the left and right columns swapped when the right one is below the left one, the top and bottom rows swapped when the top
    /// one is below the bottom one.
    /// </summary>
    /// <param name="rectangle">the rectangle, replaced by its ordered form</param>
    /// <returns>1 when either pair was swapped, else 0</returns>
    // orig: gfx_normalize_rect sub_3BD36 exe 0x31136 matched (matching/graphics/normalize_rect.c); tests: GuiRectanglesNormalizeTests
    // C: the compares are signed word compares; the two tests are independent, so a rectangle backwards both ways is swapped twice and answers 1 once
    // DIVERGENCE: the original edits the four words through a far pointer; a rectangle here is a value, so it is replaced through the reference
    public static int Normalize(ref GuiRectangle rectangle)
    {
        var changed = 0;
        var (left, top, right, bottom) = rectangle;
        if ((short)right < (short)left)
        {
            (left, right) = (right, left);
            changed = 1;
        }
        if ((short)top > (short)bottom)
        {
            (top, bottom) = (bottom, top);
            changed = 1;
        }
        rectangle = new GuiRectangle(left, top, right, bottom);
        return changed;
    }
}
