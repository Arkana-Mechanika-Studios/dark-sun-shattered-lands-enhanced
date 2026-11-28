namespace DarkSun.Presentation.Tests;

/// <summary>
/// The surface primitives (a pixel, a filled rectangle, a line and a rectangle outline: sub_1C2F4, sub_1CC8C, sub_1C544 and sub_1CB7C) on the two screen pages and
/// on windows of them. The expected pixels are worked out from the original's code; the original has no captured case for these routines.
/// </summary>
public sealed class SurfacePainterTests
{
    private static (GraphicsSurfaces Surfaces, SurfaceCanvases Canvases, SurfacePainter Painter, IndexedCanvas Page) Rig()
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
        return (surfaces, canvases, new SurfacePainter(surfaces, canvases), page0);
    }

    private static HashSet<(int X, int Y)> Drawn(IndexedCanvas canvas)
    {
        var drawn = new HashSet<(int, int)>();
        for (var k = 0; k < canvas.Covered.Length; k++)
        {
            if (canvas.Covered[k])
            {
                drawn.Add((k % canvas.Width, k / canvas.Width));
            }
        }
        return drawn;
    }

    private static HashSet<(int X, int Y)> LinePixels(short x1, short y1, short x2, short y2)
    {
        var (_, _, painter, page) = Rig();
        painter.Line(0, x1, y1, x2, y2, 9);
        return Drawn(page);
    }

    [Fact]
    public void APixelIsSetInsideTheSurfaceAndIgnoredOutsideIt()
    {
        var (surfaces, _, painter, page) = Rig();
        var window = surfaces.CreateSub(0, 100, 50, 119, 69);
        painter.PutPixel((short)window, 100, 50, 0x1234);
        painter.PutPixel((short)window, 119, 69, 5);
        painter.PutPixel((short)window, 99, 60, 6);
        painter.PutPixel((short)window, 120, 60, 6);
        painter.PutPixel((short)window, 110, 49, 6);
        painter.PutPixel((short)window, 110, 70, 6);
        Assert.Equal([(100, 50), (119, 69)], Drawn(page).OrderBy(p => p.X));
        Assert.Equal(0x34, page.Pixels[50 * 320 + 100]);   // the low byte of the word
        Assert.Equal(5, page.Pixels[69 * 320 + 119]);
    }

    [Fact]
    public void ARootSurfaceWritesAtItsOwnOrigin()
    {
        var (surfaces, canvases, painter, _) = Rig();
        var root = surfaces.Create(40, 30, 79, 59);
        painter.PutPixel((short)root, 45, 35, 3);
        var canvas = canvases.Canvas(root);
        Assert.Equal([(5, 5)], Drawn(canvas));
        Assert.Equal(3, canvas.Pixels[5 * canvas.Width + 5]);
    }

    [Fact]
    public void AFilledRectangleCoversItsInclusiveCornersAndNothingElse()
    {
        var (_, _, painter, page) = Rig();
        painter.FillRect(0, 10, 20, 14, 22, 0x1FF);
        var drawn = Drawn(page);
        Assert.Equal(15, drawn.Count);
        Assert.All(drawn, p => Assert.InRange(p.X, 10, 14));
        Assert.All(drawn, p => Assert.InRange(p.Y, 20, 22));
        Assert.Equal(0xFF, page.Pixels[22 * 320 + 14]);
    }

    [Fact]
    public void AFilledRectangleIsClippedToTheSurfacesOwnWindow()
    {
        var (surfaces, _, painter, page) = Rig();
        var window = surfaces.CreateSub(0, 100, 50, 119, 69);
        painter.FillRect((short)window, 90, 40, 105, 55, 7);
        var drawn = Drawn(page);
        Assert.Equal(6 * 6, drawn.Count);                   // columns 100..105, rows 50..55
        Assert.Contains((100, 50), drawn);
        Assert.Contains((105, 55), drawn);
        painter.FillRect((short)window, 110, 60, 400, 400, 8);
        Assert.Equal(6 * 6 + 10 * 10, Drawn(page).Count);   // columns 110..119, rows 60..69
    }

    [Fact]
    public void AFilledRectangleWhollyOutsideOrBackwardsDrawsNothing()
    {
        var (surfaces, _, painter, page) = Rig();
        var window = surfaces.CreateSub(0, 100, 50, 119, 69);
        painter.FillRect((short)window, 0, 0, 99, 200, 1);       // right corner left of the window
        painter.FillRect((short)window, 120, 0, 300, 200, 1);    // left corner right of it
        painter.FillRect((short)window, 100, 0, 119, 49, 1);     // above it
        painter.FillRect((short)window, 100, 70, 119, 100, 1);   // below it
        painter.FillRect((short)window, 110, 55, 105, 60, 1);    // the right corner left of the left one
        painter.FillRect((short)window, 105, 60, 110, 55, 1);    // the bottom row above the top one
        Assert.Empty(Drawn(page));
    }

    [Fact]
    public void ALevelAndAPlumbLineAreRunsOfPixelsWhateverTheDirection()
    {
        Assert.Equal([(5, 9), (6, 9), (7, 9), (8, 9)], LinePixels(8, 9, 5, 9).OrderBy(p => p.X));
        Assert.Equal(LinePixels(8, 9, 5, 9), LinePixels(5, 9, 8, 9));
        Assert.Equal([(4, 2), (4, 3), (4, 4)], LinePixels(4, 4, 4, 2).OrderBy(p => p.Y));
        Assert.Equal([(4, 5)], LinePixels(4, 5, 4, 5));
    }

    [Fact]
    public void AShallowLineStepsAlongColumnsWithTheErrorStartingAtHalfTheColumns()
    {
        // 4 columns, 2 rows: the error starts at 2, gains 2 a column, and the row steps when it reaches 4
        Assert.Equal([(0, 0), (1, 1), (2, 1), (3, 2), (4, 2)], LinePixels(0, 0, 4, 2).OrderBy(p => p.X));
    }

    [Fact]
    public void ASteepLineStepsAlongRowsWithTheErrorStartingAtHalfTheRows()
    {
        Assert.Equal([(0, 0), (1, 1), (1, 2), (2, 3), (2, 4)], LinePixels(0, 0, 2, 4).OrderBy(p => p.Y));
        // running right to left: the same shape mirrored
        Assert.Equal([(2, 0), (1, 1), (1, 2), (0, 3), (0, 4)], LinePixels(2, 0, 0, 4).OrderBy(p => p.Y));
    }

    [Fact]
    public void ADiagonalLineIsOnePixelPerColumnAndRow()
    {
        Assert.Equal([(3, 3), (4, 4), (5, 5), (6, 6)], LinePixels(3, 3, 6, 6).OrderBy(p => p.X));
        Assert.Equal([(6, 3), (5, 4), (4, 5), (3, 6)], LinePixels(6, 3, 3, 6).OrderBy(p => p.Y));
    }

    [Fact]
    public void ALineAndItsReverseAreTheSamePixelsAndTheLongerAxisGivesTheCount()
    {
        var random = new Random(11);
        for (var n = 0; n < 300; n++)
        {
            short x1 = (short)random.Next(0, 320), y1 = (short)random.Next(0, 200), x2 = (short)random.Next(0, 320), y2 = (short)random.Next(0, 200);
            var line = LinePixels(x1, y1, x2, y2);
            Assert.Equal(line, LinePixels(x2, y2, x1, y1));
            Assert.Equal(Math.Max(Math.Abs(x2 - x1), Math.Abs(y2 - y1)) + 1, line.Count);
            Assert.Contains((x1, y1), line);
            Assert.Contains((x2, y2), line);
        }
    }

    [Fact]
    public void ALineClippedToAWindowIsTheLinesPixelsInsideIt()
    {
        // the original clips a line by recomputing its start and its error; the result is the unclipped line's pixels inside the window
        var (surfaces, _, painter, page) = Rig();
        var window = surfaces.CreateSub(0, 100, 60, 219, 139);
        var random = new Random(7);
        for (var n = 0; n < 3000; n++)
        {
            short x1 = (short)random.Next(-150, 470), y1 = (short)random.Next(-150, 350), x2 = (short)random.Next(-150, 470), y2 = (short)random.Next(-150, 350);
            if (n % 7 == 0)
            {
                x2 = (short)(x1 + random.Next(-3, 4));
            }
            if (n % 11 == 0)
            {
                y2 = (short)(y1 + random.Next(-3, 4));
            }
            Array.Clear(page.Covered);
            painter.Line(0, x1, y1, x2, y2, 7);
            var whole = Drawn(page);
            Array.Clear(page.Covered);
            painter.Line((short)window, x1, y1, x2, y2, 7);
            var expected = whole.Where(p => p.X is >= 100 and <= 219 && p.Y is >= 60 and <= 139).ToHashSet();
            Assert.True(expected.SetEquals(Drawn(page)), $"line ({x1},{y1})-({x2},{y2})");
        }
    }

    [Fact]
    public void ALineEntirelyOutsideTheSurfaceDrawsNothing()
    {
        var (surfaces, _, painter, page) = Rig();
        var window = surfaces.CreateSub(0, 100, 60, 219, 139);
        painter.Line((short)window, 0, 0, 90, 200, 1);      // wholly left of the window
        painter.Line((short)window, 230, 0, 300, 199, 1);   // wholly right of it
        painter.Line((short)window, 0, 10, 300, 50, 1);     // wholly above it
        painter.Line((short)window, 0, 150, 300, 190, 1);   // wholly below it
        Assert.Empty(Drawn(page));
    }

    [Fact]
    public void AnOutlineIsTheFourEdgesOfTheRectangle()
    {
        var (_, _, painter, page) = Rig();
        painter.Outline(0, 10, 20, 14, 23, 0xFE);
        var expected = new HashSet<(int, int)>();
        for (var x = 10; x <= 14; x++)
        {
            expected.Add((x, 20));
            expected.Add((x, 23));
        }
        for (var y = 20; y <= 23; y++)
        {
            expected.Add((10, y));
            expected.Add((14, y));
        }
        Assert.True(expected.SetEquals(Drawn(page)));
        Assert.Equal(0xFE, page.Pixels[21 * 320 + 14]);
    }

    [Fact]
    public void ADrawingPrimitiveLeavesTheSurfaceItDrewOnAsTheActiveSelection()
    {
        var (surfaces, _, painter, _) = Rig();
        var window = surfaces.CreateSub(0, 100, 60, 219, 139);
        painter.PutPixel((short)window, 150, 100, 1);
        Assert.Equal((100, 60, 219, 139), (surfaces.Active.Left, surfaces.Active.Top, surfaces.Active.Right, surfaces.Active.Bottom));
        Assert.Equal((0, 0, 319, 199), (surfaces.Backing.Left, surfaces.Backing.Top, surfaces.Backing.Right, surfaces.Backing.Bottom));
    }

    [Fact]
    public void APixelIsReadBackAndAPointOutsideTheSurfaceReadsAllOnes()
    {
        var (surfaces, _, painter, _) = Rig();
        var window = surfaces.CreateSub(0, 100, 50, 119, 69);
        painter.PutPixel((short)window, 100, 50, 0x1234);
        painter.PutPixel(0, 5, 6, 7);
        Assert.Equal(0x34, painter.GetPixel((short)window, 100, 50));
        Assert.Equal(0, painter.GetPixel((short)window, 101, 50));        // a pixel never drawn
        Assert.Equal(7, painter.GetPixel(0, 5, 6));
        Assert.Equal(0xFFFF, painter.GetPixel((short)window, 99, 60));    // sub_1C418: AX stays 0xFFFF outside the four corners
        Assert.Equal(0xFFFF, painter.GetPixel((short)window, 120, 60));
        Assert.Equal(0xFFFF, painter.GetPixel((short)window, 110, 49));
        Assert.Equal(0xFFFF, painter.GetPixel((short)window, 110, 70));
        Assert.Equal(0xFFFF, painter.GetPixel(0, 320, 0));
    }

    [Fact]
    public void ExclusiveOrringAPixelTwiceRestoresItAndOutsideIsIgnored()
    {
        var (surfaces, _, painter, page) = Rig();
        var window = surfaces.CreateSub(0, 100, 50, 119, 69);
        painter.PutPixel((short)window, 104, 55, 0x0F);
        painter.XorPixel((short)window, 104, 55, 0x1234);                 // the low byte of the word
        Assert.Equal(0x0F ^ 0x34, page.Pixels[55 * 320 + 104]);
        painter.XorPixel((short)window, 104, 55, 0x34);
        Assert.Equal(0x0F, page.Pixels[55 * 320 + 104]);
        painter.XorPixel((short)window, 99, 55, 0xFF);
        painter.XorPixel((short)window, 104, 70, 0xFF);
        Assert.Equal([(104, 55)], Drawn(page));
    }
}
