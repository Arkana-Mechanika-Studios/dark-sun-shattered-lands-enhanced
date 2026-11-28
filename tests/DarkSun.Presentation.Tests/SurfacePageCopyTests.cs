namespace DarkSun.Presentation.Tests;

/// <summary>The whole-page copy (sub_24A90 and sub_3F5F8): 0x3E80 bytes of one root's storage onto another's.</summary>
public sealed class SurfacePageCopyTests
{
    private static (GraphicsSurfaces Surfaces, SurfaceCanvases Canvases, SurfacePageCopy Copy, IndexedCanvas Page0, IndexedCanvas Page1) Rig()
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
        var (page0, page1) = (new IndexedCanvas(320, 200), new IndexedCanvas(320, 200));
        canvases.Attach(0, page0);
        canvases.Attach(1, page1);
        return (surfaces, canvases, new SurfacePageCopy(surfaces, canvases), page0, page1);
    }

    [Fact]
    public void CopyingOneScreenPageOntoAnotherMovesEveryPixelAndItsCoverage()
    {
        var (_, _, copy, page0, page1) = Rig();
        for (var k = 0; k < page1.Pixels.Length; k++)
        {
            page1.Pixels[k] = (byte)(k * 7 + k / 320);
            page1.Covered[k] = k % 3 != 0;
            page0.Pixels[k] = 0xEE;
            page0.Covered[k] = true;
        }
        copy.Copy(1, 0);
        Assert.Equal(page1.Pixels, page0.Pixels);
        Assert.Equal(page1.Covered, page0.Covered);
    }

    [Fact]
    public void TheCopyGoesFromTheFirstArgumentToTheSecond()
    {
        var (_, _, copy, page0, page1) = Rig();
        page0.Pixels[1000] = 5;
        page0.Covered[1000] = true;
        copy.Copy(0, 1);
        Assert.Equal(5, page1.Pixels[1000]);
        Assert.False(page0.Covered[999]);
    }

    [Fact]
    public void AWindowOfAPageCopiesThePagesStorageNotTheWindow()
    {
        // a sub-surface selects its root: the copy is of the root's first 0x3E80 bytes whatever rectangle the handle names
        var (surfaces, _, copy, page0, page1) = Rig();
        var window = surfaces.CreateSub(1, 10, 10, 20, 20);
        page1.Pixels[5] = 9;
        page1.Covered[5] = true;
        copy.Copy((short)window, 0);
        Assert.Equal(9, page0.Pixels[5]);
    }

    [Fact]
    public void ARootOfAnotherWidthReceivesTheBytesInTheOrderOfItsOwnRows()
    {
        // a root 40 pixels wide has 10 bytes a row: the page's first row of 80 bytes fills its first 8 rows
        var (surfaces, canvases, copy, _, page1) = Rig();
        var narrow = surfaces.Create(0, 0, 39, 399);
        page1.Pixels[79 * 4 + 2] = 3;   // the page's byte 79 (the last of row 0), plane 2
        page1.Covered[79 * 4 + 2] = true;
        copy.Copy(1, (short)narrow);
        var canvas = canvases.Canvas(narrow);
        Assert.Equal(3, canvas.Pixels[7 * 40 + 9 * 4 + 2]);   // byte 79 = row 7, column 9 of the narrow root
    }

    [Fact]
    public void TheCopyLeavesTheSourcesSelectionAsTheLastOne()
    {
        var (surfaces, _, copy, _, _) = Rig();
        var window = surfaces.CreateSub(1, 10, 10, 20, 20);
        copy.Copy((short)window, 0);
        Assert.Equal((10, 10, 20, 20), (surfaces.Active.Left, surfaces.Active.Top, surfaces.Active.Right, surfaces.Active.Bottom));
    }
}
