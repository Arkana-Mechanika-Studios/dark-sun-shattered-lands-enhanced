namespace DarkSun.Presentation.Tests;

/// <summary>
/// The scroll of a surface (sub_1EBB4 exe 0x13FB4): the pixels move by the columns and rows, and the vacated blocks are filled or wrapped. Worked out by hand from the
/// symbolic assembly and its tails; the original has no captured case for it.
/// </summary>
public sealed class SurfaceScrollTests
{
    private const int Left = 12, Top = 20, Width = 41, Height = 23;

    private static (GraphicsSurfaces Surfaces, SurfaceCanvases Canvases, IndexedCanvas Page, ushort Area) Rig()
    {
        var surfaces = new GraphicsSurfaces(0x100, 0x4000);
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
                page1.Pixels[y * 320 + x] = (byte)(1 + (x * 7 + y * 13) % 200);
                page1.Covered[y * 320 + x] = true;
            }
        }
        var area = surfaces.CreateSub(1, Left, Top, Left + Width - 1, Top + Height - 1);
        return (surfaces, canvases, page1, area);
    }

    private static int Index(int x, int y) => y * 320 + x;

    private static int Allocated(GraphicsSurfaces surfaces) => Enumerable.Range(0, GraphicsSurfaces.SlotCount).Count(k => surfaces.IsAllocated((ushort)k));

    [Theory]
    [InlineData(0, -3, false)]
    [InlineData(0, 4, true)]
    [InlineData(5, 0, false)]
    [InlineData(-6, 0, true)]
    [InlineData(3, -2, false)]
    [InlineData(3, -2, true)]
    [InlineData(-5, 4, false)]
    [InlineData(-5, 4, true)]
    [InlineData(7, 5, false)]
    [InlineData(-7, -5, true)]
    public void TheContentsMoveByTheColumnsAndRowsAndTheVacatedPartIsFilledOrWrapped(int dx, int dy, bool wrap)
    {
        var (surfaces, canvases, page, area) = Rig();
        var before = (byte[])page.Pixels.Clone();
        var slots = Allocated(surfaces);
        var arena = surfaces.ArenaNext;

        new SurfaceScroll(surfaces, canvases).Scroll(area, (short)dx, (short)dy, wrap, 0xEE);

        for (var y = 0; y < 200; y++)
        {
            for (var x = 0; x < 320; x++)
            {
                var (rx, ry) = (x - Left, y - Top);
                byte expected;
                if (rx < 0 || ry < 0 || rx >= Width || ry >= Height)
                {
                    expected = before[Index(x, y)];                       // outside the surface nothing changes
                }
                else
                {
                    var (sx, sy) = (rx - dx, ry - dy);
                    if (sx >= 0 && sx < Width && sy >= 0 && sy < Height)
                    {
                        expected = before[Index(Left + sx, Top + sy)];     // moved
                    }
                    else if (wrap)
                    {
                        expected = before[Index(Left + (sx % Width + Width) % Width, Top + (sy % Height + Height) % Height)];
                    }
                    else
                    {
                        expected = 0xEE;
                    }
                }
                Assert.True(expected == page.Pixels[Index(x, y)], $"pixel ({x}, {y}) for ({dx}, {dy}) wrap {wrap}");
            }
        }
        // every temporary and sub-surface of the plan is released again
        Assert.Equal(slots, Allocated(surfaces));
        Assert.Equal(arena, surfaces.ArenaNext);
    }

    [Fact]
    public void NoMoveDoesNothingAndTakesNoSurface()
    {
        var (surfaces, canvases, page, area) = Rig();
        var before = (byte[])page.Pixels.Clone();
        var slots = Allocated(surfaces);
        new SurfaceScroll(surfaces, canvases).Scroll(area, 0, 0, true, 0xEE);
        Assert.Equal(before, page.Pixels);
        Assert.Equal(slots, Allocated(surfaces));
    }

    [Fact]
    public void TheSelectionIsLeftOnTheScrolledSurface()
    {
        var (surfaces, canvases, _, area) = Rig();
        new SurfaceScroll(surfaces, canvases).Scroll(area, 0, -2, false, 1);
        Assert.Equal((short)Left, surfaces.Active.Left);
        Assert.Equal((short)(Top + Height - 1), surfaces.Active.Bottom);
    }

    [Fact]
    public void ASurfaceTheTableCannotFindRoomForIsScrolledWithoutItsSavedBlocks()
    {
        // an arena with no room for the temporary surfaces: the creation answers 0xFFFF, the wrap's saved blocks are missing, and the copies and fills that name them do nothing
        var surfaces = new GraphicsSurfaces(0x100, 0x100);
        surfaces.SetRight(1, 319);
        surfaces.SetBottom(1, 199);
        var canvases = new SurfaceCanvases(surfaces);
        var page = new IndexedCanvas(320, 200);
        canvases.Attach(1, page);
        for (var k = 0; k < page.Pixels.Length; k++)
        {
            page.Pixels[k] = (byte)(k % 251);
        }
        var area = surfaces.CreateSub(1, 10, 10, 49, 29);
        var before = (byte[])page.Pixels.Clone();
        new SurfaceScroll(surfaces, canvases).Scroll(area, 0, -4, true, 7);
        // the moved block is still copied
        Assert.Equal(before[Index(20, 20)], page.Pixels[Index(20, 16)]);
        // the vacated rows keep their old pixels: the wrap had nothing saved to bring in
        Assert.Equal(before[Index(20, 28)], page.Pixels[Index(20, 28)]);
    }
}
