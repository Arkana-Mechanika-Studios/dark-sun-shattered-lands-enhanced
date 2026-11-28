using DarkSun.Core.World;

namespace DarkSun.Presentation.Tests;

/// <summary>The debug overlay of the region's cell grid (sub_24716): two boxes on every cell whose flag 40 is set.</summary>
public sealed class RegionFlagOverlayTests
{
    private static (RegionFlagOverlay Overlay, IndexedCanvas Page) Rig()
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
        return (new RegionFlagOverlay(new SurfacePainter(surfaces, canvases)), page0);
    }

    private static RegionGrid Grid(params (int X, int Y, byte Flags)[] cells)
    {
        var bytes = new byte[RegionGrid.Cells];
        foreach (var (x, y, flags) in cells)
        {
            bytes[y * RegionGrid.Width + x] = flags;
        }
        return new RegionGrid(bytes);
    }

    private static int Pixel(IndexedCanvas page, int x, int y) => page.Covered[y * 320 + x] ? page.Pixels[y * 320 + x] : -1;

    [Fact]
    public void ABlockedCellGetsAnOuterBoxOfItsSixteenPixelsAndAnInnerBoxOneInside()
    {
        var (overlay, page) = Rig();
        overlay.Draw(Grid((3, 2, RegionGrid.Flag40)), 0, 0);
        Assert.Equal(0xFE, Pixel(page, 48, 32));    // the outer box corners (cell 3, 2 spans 48..64 and 32..48)
        Assert.Equal(0xFE, Pixel(page, 64, 48));
        Assert.Equal(0xFE, Pixel(page, 56, 32));
        Assert.Equal(0x34, Pixel(page, 49, 33));    // the inner box when flag 20 is clear
        Assert.Equal(0x34, Pixel(page, 63, 47));
        Assert.Equal(-1, Pixel(page, 56, 40));      // nothing inside the inner box
        Assert.Equal(-1, Pixel(page, 47, 32));
    }

    [Fact]
    public void AFlag20CellHasTheOtherInnerColour()
    {
        var (overlay, page) = Rig();
        overlay.Draw(Grid((3, 2, RegionGrid.Flag40 | RegionGrid.Flag20)), 0, 0);
        Assert.Equal(0x20, Pixel(page, 49, 33));
        Assert.Equal(0xFE, Pixel(page, 48, 32));
    }

    [Fact]
    public void ACellWithFlag40ClearGetsNothingEvenWithFlag20Set()
    {
        var (overlay, page) = Rig();
        overlay.Draw(Grid((3, 2, RegionGrid.Flag20), (4, 2, 0)), 0, 0);
        Assert.DoesNotContain(true, page.Covered);
    }

    [Fact]
    public void TheWindowStartsAtTheOriginDividedBySixteenAndTheBoxesAreShiftedByTheRemainder()
    {
        var (overlay, page) = Rig();
        overlay.Draw(Grid((3, 2, RegionGrid.Flag40)), 40, 20);   // the first cell is (2, 1); cell (3, 2) is at 48 - 40 and 32 - 20
        Assert.Equal(0xFE, Pixel(page, 8, 12));
        Assert.Equal(0xFE, Pixel(page, 24, 28));
    }

    [Fact]
    public void ACellOutsideTheWindowOrTheGridIsNotDrawnOrIsBlocked()
    {
        var (overlay, page) = Rig();
        overlay.Draw(Grid((40, 2, RegionGrid.Flag40)), 0, 0);    // cell 40 is beyond the 21 columns
        Assert.DoesNotContain(true, page.Covered);
        // a window over the region's top left corner with a negative origin tests cells outside the region as blocked
        var (outside, edge) = Rig();
        outside.Draw(Grid(), -16, -16);
        Assert.Equal(0xFE, Pixel(edge, 0, 0));                  // cell (-1, -1) is outside the grid
        Assert.Equal(-1, Pixel(edge, 24, 24));                  // cell (0, 0) is inside and clear
    }

    [Fact]
    public void WithoutAGridEveryCellOfTheWindowIsBlocked()
    {
        var (overlay, page) = Rig();
        overlay.Draw(null, 0, 0);
        Assert.Equal(0xFE, Pixel(page, 0, 0));
        Assert.Equal(0x34, Pixel(page, 1, 1));      // the inner box of cell (0, 0); flag 20 reads clear without a grid
        Assert.Equal(0x34, Pixel(page, 15, 5));
        Assert.Equal(0xFE, Pixel(page, 16, 5));     // the shared edge belongs to the outer boxes, drawn after the inner box of the cell before
        Assert.Equal(-1, Pixel(page, 8, 8));
    }
}
