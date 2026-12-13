namespace DarkSun.Presentation.Tests;

/// <summary>The pixels behind surface handles: a sub-surface is a rectangle of its root's canvas, and a copy moves the rectangles (sub_2D163 exe 0x22563, replaced by the host's canvas copy).</summary>
public sealed class SurfaceCanvasesTests
{
    private static (GraphicsSurfaces Surfaces, SurfaceCanvases Canvases, IndexedCanvas Page) Rig()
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
        var page1 = new IndexedCanvas(320, 200);
        canvases.Attach(1, page1);
        canvases.Attach(0, new IndexedCanvas(320, 200));
        for (var y = 0; y < 200; y++)
        {
            for (var x = 0; x < 320; x++)
            {
                page1.Pixels[y * 320 + x] = (byte)(x + 3 * y);
                page1.Covered[y * 320 + x] = true;
            }
        }
        return (surfaces, canvases, page1);
    }

    [Fact]
    public void ACopyMovesTheSourceRectangleOntoTheDestinationRectangleAtTheirOwnOrigins()
    {
        var (surfaces, canvases, page) = Rig();
        var panel = surfaces.Create(0, 0, 28, 16);
        var area = surfaces.CreateSub(1, 10, 10, 38, 26);
        canvases.Copy((short)area, (short)panel);
        var saved = canvases.Canvas(panel);
        Assert.Equal((29, 17), (saved.Width, saved.Height));
        for (var y = 0; y < 17; y++)
        {
            for (var x = 0; x < 29; x++)
            {
                Assert.Equal(page.Pixels[(10 + y) * 320 + 10 + x], saved.Pixels[y * 29 + x]);
                Assert.True(saved.Covered[y * 29 + x]);
            }
        }
    }

    [Fact]
    public void TheCopyIsTheSmallerWidthAndTheSmallerHeightOfTheTwoRectangles()
    {
        var (surfaces, canvases, page) = Rig();
        var small = surfaces.Create(0, 0, 9, 4);                         // 10 x 5
        var area = surfaces.CreateSub(1, 20, 30, 59, 69);                 // 40 x 40
        canvases.Copy((short)area, (short)small);
        var saved = canvases.Canvas(small);
        Assert.Equal(page.Pixels[34 * 320 + 29], saved.Pixels[4 * 10 + 9]);
        // and the other way round onto a sub-surface of the page: only 10 x 5 pixels are written
        var before = (byte[])page.Pixels.Clone();
        var target = surfaces.CreateSub(1, 100, 100, 139, 139);
        canvases.Copy((short)small, (short)target);
        var changed = Enumerable.Range(0, before.Length).Count(k => before[k] != page.Pixels[k]);
        Assert.InRange(changed, 1, 50);
        Assert.Equal(saved.Pixels[4 * 10 + 9], page.Pixels[104 * 320 + 109]);
        Assert.Equal(before[105 * 320 + 100], page.Pixels[105 * 320 + 100]);
    }

    [Fact]
    public void ARectangleOfOneCanvasMovedOverItselfDoesNotSmear()
    {
        var (surfaces, canvases, page) = Rig();
        var original = (byte[])page.Pixels.Clone();
        var from = surfaces.CreateSub(1, 0, 0, 9, 9);
        var to = surfaces.CreateSub(1, 0, 1, 9, 10);                      // one row lower: the source lies above, so the last row goes first
        canvases.Copy((short)from, (short)to);
        for (var y = 1; y <= 10; y++)
        {
            for (var x = 0; x < 10; x++)
            {
                Assert.Equal(original[(y - 1) * 320 + x], page.Pixels[y * 320 + x]);
            }
        }
    }

    [Fact]
    public void ANegativeHandleOrASurfaceOutsideThePageCopiesNothing()
    {
        var (surfaces, canvases, page) = Rig();
        var before = (byte[])page.Pixels.Clone();
        var target = surfaces.CreateSub(1, 0, 0, 9, 9);
        var wide = surfaces.CreateSub(1, 5, 5, 400, 9);                   // refused by the sub-surface creation: right is outside the page
        Assert.Equal((ushort)0xFFFF, wide);
        canvases.Copy(-1, (short)target);
        canvases.Copy((short)target, -1);
        surfaces.SetRight(target, 320);                                   // now the page check refuses it
        canvases.Copy(1, (short)target);
        Assert.Equal(before, page.Pixels);
    }

    [Fact]
    public void APictureDrawnOnASubSurfaceIsClippedToTheSubSurfacesRectangle()
    {
        // the checked draw's blit (sub_1FF2A) clips rows and columns to the surface's own edges: a whole picture drawn at a window's corner stays in the window
        var (surfaces, canvases, page) = Rig();
        var before = (byte[])page.Pixels.Clone();
        var window = surfaces.CreateSub(1, 40, 30, 59, 39);
        var picture = new Content.Graphics.IndexedImage(40, 20);
        Array.Fill(picture.Pixels, (byte)0xC5);
        Array.Fill(picture.Covered, true);
        canvases.DrawChecked((short)window, 40, 30, picture);
        for (var y = 0; y < 200; y++)
        {
            for (var x = 0; x < 320; x++)
            {
                var inside = x is >= 40 and <= 59 && y is >= 30 and <= 39;
                Assert.Equal(inside ? (byte)0xC5 : before[y * 320 + x], page.Pixels[y * 320 + x]);
            }
        }
    }

    [Fact]
    public void AFillSetsTheWholeRectangleOfASubSurfaceAndNothingAround()
    {
        var (surfaces, canvases, page) = Rig();
        var before = (byte[])page.Pixels.Clone();
        var area = surfaces.CreateSub(1, 30, 40, 49, 44);
        canvases.Fill((short)area, 0xAB);
        for (var y = 0; y < 200; y++)
        {
            for (var x = 0; x < 320; x++)
            {
                var inside = x is >= 30 and <= 49 && y is >= 40 and <= 44;
                Assert.Equal(inside ? (byte)0xAB : before[y * 320 + x], page.Pixels[y * 320 + x]);
            }
        }
        canvases.Fill(-1, 0x11);                                                   // a negative handle does nothing
        Assert.Equal((byte)0xAB, page.Pixels[40 * 320 + 30]);
    }

    [Fact]
    public void AFillOfAnAllocatedSurfaceFillsItsOwnCanvas()
    {
        var (surfaces, canvases, _) = Rig();
        var panel = surfaces.Create(100, 50, 109, 53);
        canvases.Fill((short)panel, 7);
        Assert.All(canvases.Canvas(panel).Pixels, pixel => Assert.Equal((byte)7, pixel));
        Assert.Equal((10, 4), (canvases.Canvas(panel).Width, canvases.Canvas(panel).Height));
    }

    [Fact]
    public void TheRawCopyMovesRectanglesOutsideThePageWhereTheGuardedCopyRefuses()
    {
        var (surfaces, canvases, _) = Rig();
        var wide = surfaces.Create(300, 10, 339, 14);                              // reaches past the page: the guard of Copy refuses it
        var small = surfaces.Create(0, 0, 39, 4);
        canvases.Fill((short)wide, 9);
        canvases.Copy((short)wide, (short)small);
        Assert.All(canvases.Canvas(small).Pixels, pixel => Assert.Equal((byte)0, pixel));
        canvases.CopyPixels((short)wide, (short)small);
        Assert.All(canvases.Canvas(small).Pixels, pixel => Assert.Equal((byte)9, pixel));
        canvases.CopyPixels(-1, (short)small);                                     // a negative handle does nothing
    }
}
