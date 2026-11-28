namespace DarkSun.Core.Frontend;

public sealed partial class GuiRegion
{
    /// <summary>Whether any rectangle of the region overlaps a rectangle, edges touching included.</summary>
    /// <param name="rectangle">the rectangle tested against each of the region's rectangles</param>
    /// <returns>true at the first rectangle that overlaps it</returns>
    // orig: sub_3E59D exe 0x3399D matched; tests: GuiRegionTouchesTests
    // C: the rectangles are visited while the unsigned count is above the index, each tested with the rectangle test sub_3F669 (GuiRectangles.Overlap, signed 16-bit
    // compares); the first hit ends the test with 1. A region with no rectangles overlaps nothing. This is not the range rule of GuiRectangles.Overlaps (sub_39411).
    public bool Touches(GuiRectangle rectangle)
    {
        for (var slot = 0; Count > slot; slot++)
        {
            if (GuiRectangles.Overlap(_rectangles[slot], rectangle))
            {
                return true;
            }
        }
        return false;
    }
}
