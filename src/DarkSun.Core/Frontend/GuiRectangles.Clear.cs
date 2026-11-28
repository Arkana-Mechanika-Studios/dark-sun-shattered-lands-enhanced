namespace DarkSun.Core.Frontend;

public static partial class GuiRectangles
{
    /// <summary>Empties a rectangle: all four words become zero.</summary>
    // orig: sub_3BD14 exe 0x31114 matched (the rectangle setter sub_3F723 called with 0, 0, 0 for the corners); tests: GuiRectanglesClearTests
    // DIVERGENCE: the original stores through a far pointer and returns nothing; a rectangle here is a value, so the empty one is returned through an out parameter,
    // as <see cref="Copy"/> does.
    public static void Clear(out GuiRectangle rectangle) => rectangle = Set(0, 0, 0, 0);
}
