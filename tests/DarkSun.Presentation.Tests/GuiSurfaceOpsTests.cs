using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Tests;

/// <summary>
/// The surface operations of the software cursor over the real surface table and canvases (src/DarkSun.Presentation/GuiSurfaceOps.cs), and the cursor of
/// src/DarkSun.Core/Frontend/GuiCursor.cs drawn and erased on a canvas.
/// </summary>
public sealed class GuiSurfaceOpsTests
{
    private sealed class Host(GuiSurfaceOps ops, SurfaceCanvases canvases) : IGuiCursorSurfaces<IndexedImage>, IGuiCursorHandlers
    {
        public short CreateSubSurface(int parent, int left, int top, int right, int bottom) => ops.CreateSubSurface(parent, left, top, right, bottom);

        public short CreateSurface(int left, int top, int right, int bottom) => ops.CreateSurface(left, top, right, bottom);

        public void DeleteSurface(int handle) => ops.DeleteSurface(handle);

        public void CopyPixels(int source, int destination) => ops.CopyPixels(source, destination);

        public void DrawBitmap(int surface, int x, int y, int flags, IndexedImage bitmap, uint frame) => canvases.DrawChecked((short)surface, x, y, bitmap);

        public int BitmapWidth(IndexedImage bitmap, uint frame) => frame == 0 ? bitmap.Width : -1;

        public int BitmapHeight(IndexedImage bitmap, uint frame) => frame == 0 ? bitmap.Height : -1;

        public void XorPixel(int surface, int x, int y, int value) => throw new NotSupportedException();

        public void XorLine(int surface, int x1, int y1, int x2, int y2, int value) => throw new NotSupportedException();

        public void Draw(GuiControlRecord? control, int page, int x, int y) => throw new NotSupportedException();

        public bool Erase(GuiControlRecord? control) => throw new NotSupportedException();
    }

    private static (GraphicsSurfaces Surfaces, SurfaceCanvases Canvases, IndexedCanvas Page, GuiSurfaceOps Ops) Rig()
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
        for (var i = 0; i < page1.Pixels.Length; i++)
        {
            page1.Pixels[i] = (byte)(i % 251);
            page1.Covered[i] = true;
        }
        return (surfaces, canvases, page1, new GuiSurfaceOps(surfaces, canvases));
    }

    [Fact]
    public void TheOperationsAreTheTableAndCanvasOnes()
    {
        var (surfaces, canvases, page, ops) = Rig();
        var sub = ops.CreateSubSurface(1, 10, 10, 14, 12);
        var own = ops.CreateSurface(0, 0, 4, 2);
        Assert.Equal((2, 3), ((int)sub, (int)own));
        Assert.Equal((short)10, surfaces.Left(2));

        ops.CopyPixels(sub, own);

        var saved = canvases.Canvas(3);
        for (var y = 0; y < 3; y++)
        {
            for (var x = 0; x < 5; x++)
            {
                Assert.Equal(page.Pixels[(10 + y) * 320 + 10 + x], saved.Pixels[y * 5 + x]);
            }
        }
        ops.DeleteSurface(sub);
        ops.DeleteSurface(own);
        Assert.False(surfaces.IsAllocated(3));
    }

    [Fact]
    public void AFailedSurfaceIsMinusOne()
    {
        var (_, _, _, ops) = Rig();
        Assert.Equal(-1, ops.CreateSubSurface(1, -5, 0, 10, 10));         // left of the parent's corner
        Assert.Equal(-1, ops.CreateSurface(0, 0, 4000, 4000));            // too big
    }

    [Fact]
    public void TheCursorBitmapIsDrawnOverTheScreenAndTheScreenComesBackOnErase()
    {
        var (_, canvases, page, ops) = Rig();
        var host = new Host(ops, canvases);
        var colors = new GuiColors();
        var cursor = new GuiCursor<IndexedImage>(host, host, new GuiPointerState(), colors) { Page = 1, X = 10, Y = 20 };
        var image = new IndexedImage(4, 3);
        Array.Fill(image.Pixels, (byte)255);
        Array.Fill(image.Covered, true);
        cursor.Bitmap = image;
        var before = (byte[])page.Pixels.Clone();

        cursor.Draw();

        for (var y = 0; y < 3; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                Assert.Equal(255, page.Pixels[(20 + y) * 320 + 10 + x]);
            }
        }
        Assert.NotEqual(before, page.Pixels);

        cursor.Erase();

        Assert.Equal(before, page.Pixels);
    }
}
