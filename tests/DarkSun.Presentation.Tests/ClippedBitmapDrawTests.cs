using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Tests;

/// <summary>
/// The clipped bitmap draw (sub_3ED8F, matched C read against the disassembly) and the clip pass it shares with the other clipped primitives. No original case
/// captured it; the expectations are worked out from the code.
/// </summary>
public sealed class ClippedBitmapDrawTests
{
    // a bitmap "flag" of 8 x 10 pixels per frame; the surfaces and the cursor handlers are logged
    private sealed class Rig : IGuiCursorSurfaces<string>, IGuiCursorHandlers
    {
        private short _next = 10;

        public List<string> Calls { get; } = [];

        public short CreateSubSurface(int parent, int left, int top, int right, int bottom)
        {
            Calls.Add($"sub {parent} {left},{top},{right},{bottom}");
            return _next++;
        }

        public short CreateSurface(int left, int top, int right, int bottom) => _next++;

        public void DeleteSurface(int handle) => Calls.Add($"delete {handle}");

        public void CopyPixels(int source, int destination) => Calls.Add($"copy {source}>{destination}");

        public void DrawBitmap(int surface, int x, int y, int flags, string bitmap, uint frame) => Calls.Add($"bitmap {surface} {x},{y} {flags} {bitmap}#{frame}");

        public int BitmapWidth(string bitmap, uint frame) => bitmap == "flag" ? 8 : -1;

        public int BitmapHeight(string bitmap, uint frame) => bitmap == "flag" ? 10 : -1;

        public void XorPixel(int surface, int x, int y, int value)
        {
        }

        public void XorLine(int surface, int x1, int y1, int x2, int y2, int value)
        {
        }

        public void Draw(GuiControlRecord? control, int page, int x, int y)
        {
        }

        public bool Erase(GuiControlRecord? control) => true;
    }

    private static (ClippedBitmapDraw<string> Draw, DrawContext Context, GraphicsSurfaces Surfaces, Rig Rig, GuiCursor<string> Cursor, DisplayDirtyRegion<string> Region) Create()
    {
        var surfaces = new GraphicsSurfaces(0x100, 0x400);
        surfaces.SetRight(0, 319);
        surfaces.SetBottom(0, 199);
        var context = new DrawContext(surfaces);
        context.Initialise(null);
        var rig = new Rig();
        var cursor = new GuiCursor<string>(rig, rig, new GuiPointerState(), new GuiColors()) { ShownPage = 0, WorkPage = 1 };
        var region = new DisplayDirtyRegion<string>(cursor, rig);
        return (new ClippedBitmapDraw<string>(context, surfaces, rig, region), context, surfaces, rig, cursor, region);
    }

    private static void Clip(DrawContext context, params GuiRectangle[] rectangles)
    {
        foreach (var rectangle in rectangles)
        {
            context.ClipRegion.Add(rectangle);
        }
        GuiRegionBounds.Recompute(context.ClipRegion);
    }

    [Fact]
    public void ANullBitmapIsRefusedWithMinusOneAndNothingIsDrawn()
    {
        var (draw, context, _, rig, cursor, _) = Create();
        Clip(context, new GuiRectangle(0, 0, 319, 199));

        Assert.Equal(-1, draw.Draw(10, 10, 0, null, 0));

        Assert.Empty(rig.Calls);
        Assert.Equal(0, cursor.RedrawPending);
    }

    [Fact]
    public void AFrameInsideTheClipRectangleIsDrawnOnTheDrawSurfaceAndTheAreaIsReported()
    {
        var (draw, context, surfaces, rig, cursor, _) = Create();
        Clip(context, new GuiRectangle(0, 0, 319, 199));

        Assert.Equal(0, draw.Draw(10, 20, 3, "flag", 2));

        // surface 2 is the draw surface; the corners it was clipped to are the rectangle's; the bracket is clear, so the report only asks for a redraw
        Assert.Equal(["bitmap 2 10,20 3 flag#2"], rig.Calls);
        Assert.Equal((0, 0, 319, 199), (surfaces.Left(2), surfaces.Top(2), surfaces.Right(2), surfaces.Bottom(2)));
        Assert.Equal(1, cursor.RedrawPending);
    }

    [Fact]
    public void ThePointIsShiftedByTheOrigin()
    {
        var (draw, context, _, rig, _, _) = Create();
        Clip(context, new GuiRectangle(0, 0, 319, 199));
        context.SetOrigin(100, 50);

        draw.Draw(10, 20, 0, "flag", 0);

        Assert.Equal(["bitmap 2 110,70 0 flag#0"], rig.Calls);
    }

    [Fact]
    public void TheAreaReportedIsTheShiftedPointToThePointPlusTheFramesSize()
    {
        var (draw, context, _, rig, cursor, region) = Create();
        Clip(context, new GuiRectangle(0, 0, 319, 199));
        context.SetOrigin(100, 50);
        region.Bracket = 1;

        draw.Draw(10, 20, 0, "flag", 0);

        // the dirty rectangle is (110, 70) to (110 + 8, 70 + 10): one beyond the frame's last pixel, as the original reports it
        Assert.Equal(["bitmap 2 110,70 0 flag#0", "sub 0 110,70,118,80", "sub 1 110,70,118,80", "copy 11>10", "delete 10", "delete 11"], rig.Calls);
        Assert.Equal(0, cursor.RedrawPending);
    }

    [Fact]
    public void AFrameTouchingTwoClipRectanglesIsDrawnOncePerRectangleWithTheSurfaceClippedToEach()
    {
        var (draw, context, surfaces, rig, _, _) = Create();
        Clip(context, new GuiRectangle(0, 0, 14, 199), new GuiRectangle(15, 0, 319, 99), new GuiRectangle(0, 150, 319, 199));

        // the third rectangle does not touch the frame (10, 20) to (18, 30)
        draw.Draw(10, 20, 0, "flag", 0);

        Assert.Equal(["bitmap 2 10,20 0 flag#0", "bitmap 2 10,20 0 flag#0"], rig.Calls);
        Assert.Equal((15, 0, 319, 99), (surfaces.Left(2), surfaces.Top(2), surfaces.Right(2), surfaces.Bottom(2)));     // the last rectangle hit stays
    }

    [Fact]
    public void NothingIsDrawnWhenTheFrameMissesTheBoundsOrEveryRectangle()
    {
        var (draw, context, _, rig, cursor, _) = Create();
        Clip(context, new GuiRectangle(100, 100, 200, 200));

        draw.Draw(10, 20, 0, "flag", 0);                      // misses the bounds
        Assert.Empty(rig.Calls);
        Assert.Equal(0, cursor.RedrawPending);

        context.ClipRegion.Add(new GuiRectangle(0, 0, 5, 5)); // the bounds are not recomputed by an append: they still cover (100, 100) to (200, 200)
        draw.Draw(150, 150, 0, "flag", 0);                    // inside the bounds, but inside the first rectangle only
        Assert.Single(rig.Calls);
    }

    [Fact]
    public void ARectangleOnlyTouchingTheFrameAtAnEdgeCounts()
    {
        var (draw, context, _, rig, _, _) = Create();
        Clip(context, new GuiRectangle(18, 30, 100, 100));    // the frame's rectangle is (10, 20) to (18, 30): they share the corner point

        draw.Draw(10, 20, 0, "flag", 0);

        Assert.Single(rig.Calls);
    }

    [Fact]
    public void AFrameTheBitmapDoesNotHaveIsStillDrawnWithTheMeasuresAsGiven()
    {
        var (draw, context, _, rig, _, _) = Create();
        Clip(context, new GuiRectangle(0, 0, 319, 199));

        // the unknown bitmap measures -1 x -1: the rectangle is (10, 20) to (9, 19), reversed, and the bounds and the clip rectangle still touch it
        Assert.Equal(0, draw.Draw(10, 20, 0, "unknown", 0));

        Assert.Equal(["bitmap 2 10,20 0 unknown#0"], rig.Calls);
    }

    [Fact]
    public void TheCoordinatesAndTheFrameAreWords()
    {
        var (draw, context, _, rig, _, _) = Create();
        Clip(context, new GuiRectangle(0, 0, 319, 199));

        draw.Draw(0x10000 + 10, 0x20000 + 20, 0, "flag", 0x10000 + 3);

        Assert.Equal(["bitmap 2 10,20 0 flag#3"], rig.Calls);
    }
}
