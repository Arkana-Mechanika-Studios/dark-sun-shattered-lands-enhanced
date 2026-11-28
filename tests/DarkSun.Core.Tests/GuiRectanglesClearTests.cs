using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The rectangle clear (src/DarkSun.Core/Frontend/GuiRectangles.Clear.cs): sub_3BD14 from its matched C.</summary>
public sealed class GuiRectanglesClearTests
{
    [Fact]
    public void ClearMakesAllFourWordsZero()
    {
        GuiRectangles.Clear(out var rectangle);
        Assert.Equal(new GuiRectangle(0, 0, 0, 0), rectangle);
        Assert.True(GuiRectangles.IsZero(rectangle));
    }
}
