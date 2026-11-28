namespace DarkSun.Presentation.Tests;

/// <summary>
/// The two palette fades of the screen pages (sub_1E7EB and sub_1E409): which colours they touch, in which order, in how many passes and where the colours end.
/// The expected values are worked out from the original's code; the original has no captured case for these routines.
/// </summary>
public sealed class ScreenFadesTests
{
    private sealed class Palette : IFadePalette
    {
        public (byte Red, byte Green, byte Blue)[] Colours { get; } = new (byte, byte, byte)[256];

        public List<string> Log { get; } = [];

        public int Waits { get; private set; }

        public (byte Red, byte Green, byte Blue) Read(int index) => Colours[index & 0xFF];

        public void Write(int index, byte red, byte green, byte blue)
        {
            Colours[index] = (red, green, blue);
            Log.Add($"{index}:{red},{green},{blue}");
        }

        public void WaitRetrace() => Waits++;
    }

    private static (ScreenFades Fades, GraphicsSurfaces Surfaces, SurfacePainter Painter, Palette Palette, IndexedCanvas Page0) Rig()
    {
        var surfaces = new GraphicsSurfaces(0x100, 0x2000);
        foreach (ushort page in new ushort[] { 0, 1 })
        {
            surfaces.SetLeft(page, 0);
            surfaces.SetTop(page, 0);
            surfaces.SetRight(page, 319);
            surfaces.SetBottom(page, 199);
        }
        var canvases = new SurfaceCanvases(surfaces);
        var page0 = new IndexedCanvas(320, 200);
        canvases.Attach(0, page0);
        canvases.Attach(1, new IndexedCanvas(320, 200));
        var painter = new SurfacePainter(surfaces, canvases);
        var palette = new Palette();
        return (new ScreenFades(surfaces, canvases, painter, palette), surfaces, painter, palette, page0);
    }

    [Fact]
    public void OnlyTheColoursTheRectangleUsesAreFaded()
    {
        var (fades, surfaces, painter, palette, _) = Rig();
        var window = (short)surfaces.CreateSub(1, 8, 4, 11, 5);
        palette.Colours[5] = (40, 20, 0);
        palette.Colours[9] = (10, 30, 63);
        palette.Colours[7] = (63, 63, 63);                              // used on the page, outside the window
        painter.FillRect(1, 8, 4, 11, 5, 5);
        painter.PutPixel(1, 11, 5, 9);
        painter.PutPixel(1, 100, 100, 7);
        fades.FadeToColour(window, 0);
        Assert.Equal((0, 0, 0), palette.Colours[5]);
        Assert.Equal((0, 0, 0), palette.Colours[9]);
        Assert.Equal((63, 63, 63), palette.Colours[7]);
        Assert.All(palette.Log, entry => Assert.True(entry.StartsWith("5:") || entry.StartsWith("9:"), entry));
    }

    [Fact]
    public void ThePassCountIsTheLargestDistanceAndEachPassWritesEveryUsedColourAscending()
    {
        var (fades, surfaces, painter, palette, _) = Rig();
        var window = (short)surfaces.CreateSub(1, 0, 0, 1, 0);
        palette.Colours[5] = (4, 2, 0);
        palette.Colours[9] = (0, 0, 1);
        painter.PutPixel(1, 0, 0, 5);
        painter.PutPixel(1, 1, 0, 9);
        fades.FadeToColour(window, 0);
        // distances 4, 2, 0 and 0, 0, 1: four passes; the counters start at 2 and a component moves when its counter passes 4
        Assert.Equal(["5:3,2,0", "9:0,0,1", "5:2,1,0", "9:0,0,1", "5:1,1,0", "9:0,0,0", "5:0,0,0", "9:0,0,0"], palette.Log);
        Assert.Equal(1 + 2 + 4, palette.Waits);                         // before the reads, one for each of the two colours (bit 4 of the position clear), one a pass
    }

    [Fact]
    public void ColoursAlreadyAtTheTargetWriteNothing()
    {
        var (fades, surfaces, painter, palette, _) = Rig();
        var window = (short)surfaces.CreateSub(1, 0, 0, 0, 0);
        painter.PutPixel(1, 0, 0, 5);
        fades.FadeToColour(window, 0);
        Assert.Empty(palette.Log);
        Assert.Equal(2, palette.Waits);
    }

    [Fact]
    public void ARectangleWithNoRowsDoesNotWaitWriteOrCopy()
    {
        var (fades, surfaces, painter, palette, page0) = Rig();
        var empty = (short)surfaces.CreateSub(1, 0, 5, 3, 4);           // the bottom row lies above the top one
        painter.PutPixel(1, 1, 1, 6);
        palette.Colours[6] = (20, 40, 60);
        fades.FadeToColour(empty, 0);
        fades.FadeIn(empty, 0);
        Assert.Empty(palette.Log);
        Assert.Equal(0, palette.Waits);
        Assert.Equal(0, page0.Pixels[320 + 1]);
    }

    [Fact]
    public void AFadeInClearsTheColoursCopiesThePictureAndRampsBack()
    {
        var (fades, _, painter, palette, page0) = Rig();
        palette.Colours[6] = (20, 40, 60);
        painter.FillRect(1, 10, 10, 19, 19, 6);
        fades.FadeIn(1, 0);
        // the used colours of page 1 are 0 and 6; the top-left pixel of page 0 is colour 0, whose (0, 0, 0) is the colour faded from
        Assert.Equal(6, page0.Pixels[12 * 320 + 12]);
        Assert.Equal(["0:0,0,0", "6:0,0,0"], palette.Log.Take(2));
        // 60 passes (the largest distance); the counters start at 30: red (20) does not pass 60 on the first pass, green (40) and blue (60) do
        Assert.Equal(["0:0,0,0", "6:0,1,1"], palette.Log.Skip(2).Take(2));
        Assert.Equal(2 + 2 * 60, palette.Log.Count);
        Assert.Equal((20, 40, 60), palette.Colours[6]);
        Assert.Equal((0, 0, 0), palette.Colours[0]);
        Assert.Equal(1 + 2 + 60, palette.Waits);
    }
}
