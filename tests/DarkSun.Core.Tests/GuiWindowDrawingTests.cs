using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>Window-relative drawing (src/DarkSun.Core/Frontend/GuiWindowDrawing.cs): window_draw_bitmap and window_fill_rect from their C.</summary>
public sealed class GuiWindowDrawingTests
{
    private sealed class Recorder : IGuiBitmapPainter<string>, IGuiFillPainter
    {
        public List<string> Calls { get; } = [];

        public void DrawBitmap(int surface, int x, int y, int flags, string bitmap, uint frame) => Calls.Add($"bitmap {surface} {x} {y} {flags} {bitmap} {frame}");

        public void FillRect(int surface, int x1, int y1, int x2, int y2, int color) => Calls.Add($"fill {surface} {x1} {y1} {x2} {y2} {color}");
    }

    private static GuiOpenWindow At(int x, int y) => new(new GuiControls([])) { X = x, Y = y };

    [Fact]
    public void ABitmapIsDrawnAtTheWindowOrigin()
    {
        var recorder = new Recorder();
        Assert.Equal(0, GuiWindowDrawing.DrawBitmap(At(100, 40), 3, 5, 6, 1, "icon", 2u, recorder));
        Assert.Equal(["bitmap 3 105 46 1 icon 2"], recorder.Calls);
    }

    [Fact]
    public void WithoutAWindowNothingIsDrawn()
    {
        var recorder = new Recorder();
        Assert.Equal(-1, GuiWindowDrawing.DrawBitmap(null, 3, 5, 6, 1, "icon", 2u, recorder));
        Assert.Equal(-1, GuiWindowDrawing.FillRect(null, 3, 1, 2, 3, 4, 5, recorder));
        Assert.Empty(recorder.Calls);
    }

    [Fact]
    public void ARectangleIsFilledAtTheWindowOrigin()
    {
        var recorder = new Recorder();
        Assert.Equal(0, GuiWindowDrawing.FillRect(At(100, 40), 3, 1, 2, 11, 12, 7, recorder));
        Assert.Equal(["fill 3 101 42 111 52 7"], recorder.Calls);
    }

    [Fact]
    public void TheSumsAreSixteenBit()
    {
        var recorder = new Recorder();
        GuiWindowDrawing.FillRect(At(0x7FFF, -1), 0, 1, 1, 0, 0, 0, recorder);
        Assert.Equal(["fill 0 -32768 0 32767 -1 0"], recorder.Calls);
    }

    [Fact]
    public void ANegativeOriginMovesTheDrawingLeft()
    {
        var recorder = new Recorder();
        GuiWindowDrawing.DrawBitmap(At(-10, -20), 0, 15, 25, 0, "b", 0u, recorder);
        Assert.Equal(["bitmap 0 5 5 0 b 0"], recorder.Calls);
    }
}
