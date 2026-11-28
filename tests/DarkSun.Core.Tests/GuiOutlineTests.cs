using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The rubber-band frame (src/DarkSun.Core/Frontend/GuiOutline.cs): the draw calls sub_394E4 makes, from its assembly.</summary>
public sealed class GuiOutlineTests
{
    private sealed class Recorder : IGuiXorSurface
    {
        public List<string> Calls { get; } = [];

        public void XorPixel(int surface, int x, int y, int value) => Calls.Add($"p {surface} {x},{y} {value}");

        public void XorLine(int surface, int x1, int y1, int x2, int y2, int value) => Calls.Add($"l {surface} {x1},{y1}-{x2},{y2} {value}");
    }

    private static GuiColors Colors()
    {
        var colors = new GuiColors();
        colors.Set(1, 0x0F0F);
        colors.Set(8, 0x00FF);
        return colors;
    }

    [Fact]
    public void ADegenerateRectangleIsOnePixel()
    {
        var recorder = new Recorder();
        GuiOutline.Draw(recorder, 5, Colors(), 7, 9, 7, 9);
        Assert.Equal(["p 5 7,9 4080"], recorder.Calls);    // 0x0F0F xor 0x00FF = 0x0FF0
    }

    [Fact]
    public void AFlatRectangleIsOneLineBetweenTheCorners()
    {
        var horizontal = new Recorder();
        GuiOutline.Draw(horizontal, 1, Colors(), 3, 4, 20, 4);
        Assert.Equal(["l 1 3,4-20,4 4080"], horizontal.Calls);
        var vertical = new Recorder();
        GuiOutline.Draw(vertical, 1, Colors(), 3, 4, 3, 30);
        Assert.Equal(["l 1 3,4-3,30 4080"], vertical.Calls);
    }

    [Fact]
    public void ARectangleIsFourLinesThatShareNoCorner()
    {
        var recorder = new Recorder();
        GuiOutline.Draw(recorder, 2, Colors(), 10, 20, 50, 60);
        Assert.Equal(
            [
                "l 2 10,20-50,20 4080",      // top, left to right
                "l 2 50,21-50,60 4080",      // right edge below the top corner
                "l 2 49,60-10,60 4080",      // bottom, right to left, short of the right corner
                "l 2 10,59-10,21 4080",      // left edge between the corners
            ],
            recorder.Calls);
    }

    [Fact]
    public void TheValueIsTheSixteenBitXorOfSlotsOneAndEight()
    {
        var colors = new GuiColors();
        colors.Set(1, -1);
        colors.Set(8, 0x0001);
        var recorder = new Recorder();
        GuiOutline.Draw(recorder, 0, colors, 1, 1, 1, 1);
        Assert.Equal(["p 0 1,1 65534"], recorder.Calls);
    }
}
