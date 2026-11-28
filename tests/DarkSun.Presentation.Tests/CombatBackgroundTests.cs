namespace DarkSun.Presentation.Tests;

/// <summary>
/// The background the combat numbers and messages are drawn over (sub_8A037 exe 0x82597, sub_8A0AC exe 0x8260C, sub_8A106 exe 0x82666), worked out by hand from the matched C;
/// the original has no captured case for them.
/// </summary>
public sealed class CombatBackgroundTests
{
    private sealed class Rig
    {
        public GraphicsSurfaces Surfaces { get; } = new(0x100, 0x4000);
        public SurfaceCanvases Canvases { get; }
        public IndexedCanvas Page { get; } = new(320, 200);
        public CombatBackground Background { get; }

        public Rig()
        {
            foreach (ushort page in new ushort[] { 0, 1 })
            {
                Surfaces.SetLeft(page, 0);
                Surfaces.SetTop(page, 0);
                Surfaces.SetRight(page, 319);
                Surfaces.SetBottom(page, 199);
            }
            Canvases = new SurfaceCanvases(Surfaces);
            Canvases.Attach(1, Page);
            Canvases.Attach(0, new IndexedCanvas(320, 200));
            Background = new CombatBackground(Surfaces, Canvases);
            Paint(k => (byte)(1 + k % 251));
        }

        public void Paint(Func<int, byte> pixel)
        {
            for (var k = 0; k < Page.Pixels.Length; k++)
            {
                Page.Pixels[k] = pixel(k);
                Page.Covered[k] = true;
            }
        }

        public int Allocated => Enumerable.Range(0, GraphicsSurfaces.SlotCount).Count(k => Surfaces.IsAllocated((ushort)k));
    }

    [Fact]
    public void TheFirstSaveMakesAScratchSurfaceOf64By64AndKeepsItsAreaWithoutLeavingASubSurface()
    {
        var rig = new Rig();
        var before = rig.Allocated;
        Assert.Equal(-1, rig.Background.Scratch);
        var before2 = rig.Page.Pixels.ToArray();
        rig.Background.Save(1, 100, 50);
        Assert.NotEqual(-1, rig.Background.Scratch);
        var scratch = (ushort)rig.Background.Scratch;
        Assert.Equal((0, 0, 63, 63), (rig.Surfaces.Left(scratch), rig.Surfaces.Top(scratch), rig.Surfaces.Right(scratch), rig.Surfaces.Bottom(scratch)));
        Assert.Equal(before + 1, rig.Allocated);                       // the scratch surface; the area's sub-surface was released
        var kept = rig.Canvases.Canvas(scratch);
        Assert.Equal(rig.Page.Pixels[50 * 320 + 100], kept.Pixels[0]);
        Assert.Equal(rig.Page.Pixels[(50 + 63) * 320 + 100 + 63], kept.Pixels[63 * 64 + 63]);
        Assert.Equal(before2, rig.Page.Pixels);                         // the page is untouched
    }

    [Fact]
    public void RestorePutsTheSavedAreaBackWhereTheTextWasDrawn()
    {
        var rig = new Rig();
        rig.Background.Save(1, 100, 50);
        var saved = rig.Page.Pixels.ToArray();
        for (var y = 50; y < 114; y++)
        {
            for (var x = 100; x < 164; x++)
            {
                rig.Page.Pixels[y * 320 + x] = 0xEE;
            }
        }
        rig.Background.Restore(1, 100, 50);
        Assert.Equal(saved[50 * 320 + 100], rig.Page.Pixels[50 * 320 + 100]);
        Assert.Equal(saved[100 * 320 + 150], rig.Page.Pixels[100 * 320 + 150]);
        Assert.Equal(saved[113 * 320 + 163], rig.Page.Pixels[113 * 320 + 163]);
    }

    [Fact]
    public void AnAreaAtTheRightAndBottomEdgeIsClampedToTheScreen()
    {
        var rig = new Rig();
        rig.Background.Save(1, 300, 190);              // 300..319 by 190..199: 20 x 10
        var scratch = rig.Canvases.Canvas((ushort)rig.Background.Scratch);
        Assert.Equal(rig.Page.Pixels[190 * 320 + 300], scratch.Pixels[0]);
        Assert.Equal(rig.Page.Pixels[199 * 320 + 319], scratch.Pixels[9 * 64 + 19]);
        rig.Paint(_ => 0);
        rig.Background.Restore(1, 300, 190);
        Assert.NotEqual(0, rig.Page.Pixels[199 * 320 + 319]);
        Assert.Equal(0, rig.Page.Pixels[189 * 320 + 319]);
    }

    [Fact]
    public void RestoreWithoutAScratchSurfaceDoesNothing()
    {
        var rig = new Rig();
        var before = rig.Allocated;
        rig.Background.Restore(1, 10, 10);
        Assert.Equal(before, rig.Allocated);
        Assert.Equal(-1, rig.Background.Scratch);
    }

    [Fact]
    public void ASaveWhoseAreaCannotBeMadeLeavesTheScratchSurfaceAndNoSubSurface()
    {
        var rig = new Rig();
        var before = rig.Allocated;
        rig.Background.Save(1, -5, 50);                // the area's left is outside the page: the sub-surface is refused
        Assert.NotEqual(-1, rig.Background.Scratch);
        Assert.Equal(before + 1, rig.Allocated);
    }

    [Fact]
    public void TheScratchSurfaceIsMadeOnceAndReusedBySaves()
    {
        var rig = new Rig();
        rig.Background.Save(1, 10, 10);
        var scratch = rig.Background.Scratch;
        var allocated = rig.Allocated;
        rig.Background.Save(1, 20, 20);
        Assert.Equal(scratch, rig.Background.Scratch);
        Assert.Equal(allocated, rig.Allocated);
    }

    [Fact]
    public void ReleaseFreesTheScratchSurfaceAndDropsTheDigitsAndMayBeRepeated()
    {
        var rig = new Rig();
        var before = rig.Allocated;
        rig.Background.Save(1, 10, 10);
        rig.Background.Release();
        Assert.Equal(-1, rig.Background.Scratch);
        Assert.Equal(before, rig.Allocated);
        rig.Background.Release();
        Assert.Equal(before, rig.Allocated);
    }

    [Fact]
    public void ASaveThatCannotMakeTheScratchSurfaceEndsAtOnce()
    {
        var surfaces = new GraphicsSurfaces(0x100, 0x100);            // an arena with no room for 64 x 64
        surfaces.SetRight(1, 319);
        surfaces.SetBottom(1, 199);
        var background = new CombatBackground(surfaces, new SurfaceCanvases(surfaces));
        background.Save(1, 10, 10);
        Assert.Equal(-1, background.Scratch);
    }
}
