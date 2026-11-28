using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Tests;

/// <summary>
/// The clipped shape primitives of the drawing context (sub_3E9B4 line, sub_3EAFD fill, sub_3EC46 outline, sub_3F28C pixel; matched C). No original case captured
/// them; the expectations are worked out from the code.
/// </summary>
public sealed class ClippedShapeDrawTests
{
    private static (ClippedShapeDraw<string> Draw, DrawContext Context, IndexedCanvas Page, CursorRig Rig, GuiCursor<string> Cursor, DisplayDirtyRegion<string> Region) Create()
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
        var context = new DrawContext(surfaces);
        context.Initialise(null);
        var rig = new CursorRig();
        var cursor = new GuiCursor<string>(rig, rig, new GuiPointerState(), new GuiColors()) { ShownPage = 0, WorkPage = 1 };
        var region = new DisplayDirtyRegion<string>(cursor, rig);
        return (new ClippedShapeDraw<string>(context, surfaces, new SurfacePainter(surfaces, canvases), region), context, page0, rig, cursor, region);
    }

    private static void Clip(DrawContext context, params GuiRectangle[] rectangles)
    {
        foreach (var rectangle in rectangles)
        {
            context.ClipRegion.Add(rectangle);
        }
        GuiRegionBounds.Recompute(context.ClipRegion);
    }

    private static List<(int X, int Y)> Drawn(IndexedCanvas canvas) =>
        Enumerable.Range(0, canvas.Covered.Length).Where(k => canvas.Covered[k]).Select(k => (k % canvas.Width, k / canvas.Width)).OrderBy(p => p.Item2).ThenBy(p => p.Item1).ToList();

    [Fact]
    public void AFilledRectangleInsideTheClipRectangleIsDrawnAndReported()
    {
        var (draw, context, page, _, cursor, _) = Create();
        Clip(context, new GuiRectangle(0, 0, 319, 199));

        Assert.Equal(0, draw.FillRect(10, 20, 12, 21, 7));

        Assert.Equal([(10, 20), (11, 20), (12, 20), (10, 21), (11, 21), (12, 21)], Drawn(page));
        Assert.Equal(7, page.Pixels[20 * 320 + 11]);
        Assert.Equal(1, cursor.RedrawPending);
    }

    [Fact]
    public void ThePrimitivesDrawOnTheSurfaceClippedToTheRectangleAndShiftedByTheOrigin()
    {
        var (draw, context, page, rig, _, region) = Create();
        Clip(context, new GuiRectangle(100, 50, 200, 100));
        context.SetOrigin(100, 50);
        region.Bracket = 1;

        draw.FillRect(0, 0, 1, 1, 9);

        Assert.Equal([(100, 50), (101, 50), (100, 51), (101, 51)], Drawn(page));
        // the area reported is the shifted corners, as the original reports it
        Assert.Equal(["sub 0 100,50,101,51", "sub 1 100,50,101,51", "copy 11>10", "delete 10", "delete 11"], rig.Calls);
    }

    [Fact]
    public void ARectangleIsCutToEachClipRectangleItTouches()
    {
        var (draw, context, page, _, _, _) = Create();
        Clip(context, new GuiRectangle(0, 0, 11, 199), new GuiRectangle(14, 0, 319, 199));

        draw.FillRect(10, 20, 15, 20, 5);

        Assert.Equal([(10, 20), (11, 20), (14, 20), (15, 20)], Drawn(page));
    }

    [Fact]
    public void ABackwardsRectangleSelectsTheClipRectanglesByItsOrderedBoxButFillsNothing()
    {
        var (draw, context, page, _, cursor, _) = Create();
        Clip(context, new GuiRectangle(0, 0, 319, 199));

        draw.FillRect(12, 21, 10, 20, 5);

        // the box is put in order for the test, the fill is given the corners as they came; the area is still reported
        Assert.Empty(Drawn(page));
        Assert.Equal(1, cursor.RedrawPending);
    }

    [Fact]
    public void NothingHappensWhenTheShapeMissesTheClipList()
    {
        var (draw, context, page, rig, cursor, _) = Create();
        Clip(context, new GuiRectangle(0, 0, 50, 50));

        draw.FillRect(100, 100, 120, 120, 5);
        draw.Line(100, 100, 120, 120, 5);
        draw.Outline(100, 100, 120, 120, 5);
        draw.Plot(100, 100, 5);

        Assert.Empty(Drawn(page));
        Assert.Empty(rig.Calls);
        Assert.Equal(0, cursor.RedrawPending);
    }

    [Fact]
    public void NothingHappensWithAnEmptyClipList()
    {
        var (draw, _, page, _, _, _) = Create();

        draw.FillRect(0, 0, 10, 10, 5);

        Assert.Empty(Drawn(page));
    }

    [Fact]
    public void ALineIsDrawnBetweenItsPointsInTheOrderGiven()
    {
        var (draw, context, page, _, _, _) = Create();
        Clip(context, new GuiRectangle(0, 0, 319, 199));

        draw.Line(5, 3, 0, 3, 4);

        Assert.Equal([(0, 3), (1, 3), (2, 3), (3, 3), (4, 3), (5, 3)], Drawn(page));
        Assert.All(Drawn(page), p => Assert.Equal(4, page.Pixels[p.Y * 320 + p.X]));
    }

    [Fact]
    public void AnOutlineDrawsTheFourEdges()
    {
        var (draw, context, page, _, _, _) = Create();
        Clip(context, new GuiRectangle(0, 0, 319, 199));

        draw.Outline(10, 10, 13, 12, 6);

        var expected = new List<(int, int)>();
        for (var x = 10; x <= 13; x++)
        {
            expected.Add((x, 10));
            expected.Add((x, 12));
        }
        expected.Add((10, 11));
        expected.Add((13, 11));
        Assert.Equal(expected.OrderBy(p => p.Item2).ThenBy(p => p.Item1), Drawn(page));
    }

    [Fact]
    public void APixelIsPlottedOncePerClipRectangleThatHoldsItAndReportedAsOnePixel()
    {
        var (draw, context, page, rig, _, region) = Create();
        Clip(context, new GuiRectangle(0, 0, 100, 100), new GuiRectangle(5, 5, 50, 50), new GuiRectangle(60, 60, 70, 70));
        context.SetOrigin(1, 2);
        region.Bracket = 1;

        Assert.Equal(0, draw.Plot(9, 8, 3));

        Assert.Equal([(10, 10)], Drawn(page));
        Assert.Equal(3, page.Pixels[10 * 320 + 10]);
        // two rectangles hold the point: two reports of the one-pixel rectangle
        Assert.Equal(2, rig.Calls.Count(c => c == "sub 0 10,10,10,10"));
    }

    [Fact]
    public void APixelOutsideEveryClipRectangleOfTheListIsNotPlotted()
    {
        var (draw, context, page, _, _, _) = Create();
        Clip(context, new GuiRectangle(0, 0, 20, 20), new GuiRectangle(40, 40, 60, 60));

        draw.Plot(30, 30, 3);
        draw.Plot(-1, 5, 3);

        Assert.Empty(Drawn(page));
    }
}
