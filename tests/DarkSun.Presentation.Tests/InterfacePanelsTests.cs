using DarkSun.Content.Graphics;

namespace DarkSun.Presentation.Tests;

/// <summary>
/// The saving and restoring of the view under the interface panels (sub_2994A exe 0x1ED4A, sub_299CD exe 0x1EDCD, sub_29BBA exe 0x1EFBA) and the text width
/// (sub_295F1 exe 0x1E9F1), worked out by hand from the matched C; the original has no captured case for them.
/// </summary>
public sealed class InterfacePanelsTests
{
    private sealed class Rig
    {
        public GraphicsSurfaces Surfaces { get; } = new(0x100, 0x2000);
        public SurfaceCanvases Canvases { get; }
        public IndexedCanvas Page0 { get; } = new(320, 200);
        public IndexedCanvas Page1 { get; } = new(320, 200);
        public InterfacePanels Panels { get; }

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
            Canvases.Attach(0, Page0);
            Canvases.Attach(1, Page1);
            Panels = new InterfacePanels(Surfaces, Canvases)
            {
                FrameBackground = (short)Surfaces.Create(0, 0, 28, 16),        // 29 x 17
                PlateBackground = (short)Surfaces.Create(0, 0, 100, 34),       // 101 x 35
            };
        }

        public int Allocated => Enumerable.Range(0, GraphicsSurfaces.SlotCount).Count(k => Surfaces.IsAllocated((ushort)k));

        public IndexedCanvas Frame => Canvases.Canvas((ushort)Panels.FrameBackground);

        public IndexedCanvas Plate => Canvases.Canvas((ushort)Panels.PlateBackground);

        public static void Fill(IndexedCanvas canvas, Func<int, int, byte> pixel)
        {
            for (var y = 0; y < canvas.Height; y++)
            {
                for (var x = 0; x < canvas.Width; x++)
                {
                    canvas.Pixels[y * canvas.Width + x] = pixel(x, y);
                    canvas.Covered[y * canvas.Width + x] = true;
                }
            }
        }
    }

    [Fact]
    public void SavingCopiesTheViewUnderTheFramePanelAndWithAPlateTheViewUnderThePlate()
    {
        var rig = new Rig();
        Rig.Fill(rig.Page1, (x, y) => (byte)(x + 3 * y));
        var allocated = rig.Allocated;

        rig.Panels.SaveBackground(1);

        Assert.Equal(rig.Page1.Pixels[10 * 320 + 10], rig.Frame.Pixels[0]);
        Assert.Equal(rig.Page1.Pixels[26 * 320 + 38], rig.Frame.Pixels[16 * 29 + 28]);
        Assert.Equal(0, rig.Plate.Pixels.Max());                      // no plate with the party mode 0
        Assert.Equal(allocated, rig.Allocated);                       // the page sub-surface was released

        rig.Panels.PartyMode = 2;
        rig.Panels.SaveBackground(1);
        Assert.Equal(rig.Page1.Pixels[4 * 320 + 215], rig.Plate.Pixels[0]);
        Assert.Equal(rig.Page1.Pixels[38 * 320 + 315], rig.Plate.Pixels[34 * 101 + 100]);
        Assert.Equal(allocated, rig.Allocated);
    }

    [Fact]
    public void ThePartyModesZeroAndOneHaveNoPlate()
    {
        foreach (short mode in new short[] { 0, 1 })
        {
            var rig = new Rig();
            Rig.Fill(rig.Page1, (_, _) => 9);
            rig.Panels.PartyMode = mode;
            rig.Panels.SaveBackground(1);
            Assert.Equal(0, rig.Plate.Pixels.Max());
        }
    }

    [Fact]
    public void SavingStopsWhenASubSurfaceCannotBeMade()
    {
        var rig = new Rig();
        Rig.Fill(rig.Page1, (_, _) => 9);
        rig.Panels.PartyMode = 2;
        rig.Surfaces.SetRight(1, 100);                                // the frame panel's rectangle (right 38) still fits the page, the plate's (right 315) does not
        rig.Panels.SaveBackground(1);
        Assert.Equal(9, rig.Frame.Pixels[0]);
        Assert.Equal(0, rig.Plate.Pixels.Max());
    }

    [Fact]
    public void RestoringPutsTheSavedViewBackAndTheSavedSurfaceIsOneColumnAndOneRowSmaller()
    {
        var rig = new Rig();
        Rig.Fill(rig.Frame, (_, _) => 200);
        var allocated = rig.Allocated;

        rig.Panels.RestoreBackground(1, 0, 0);

        // the page's sub-surface is (10,10)-(38,26), 29 x 17; the saved one (0,0)-(27,15), 28 x 16: the smaller sizes are copied
        Assert.Equal(200, rig.Page1.Pixels[10 * 320 + 10]);
        Assert.Equal(200, rig.Page1.Pixels[25 * 320 + 37]);
        Assert.Equal(0, rig.Page1.Pixels[25 * 320 + 38]);
        Assert.Equal(0, rig.Page1.Pixels[26 * 320 + 37]);
        Assert.Equal(0, rig.Page1.Pixels[10 * 320 + 9]);
        Assert.Equal(allocated, rig.Allocated);
    }

    [Fact]
    public void RestoringWithAViewOffsetMovesThePanelAndSkipsWhatLiesLeftOfThePage()
    {
        var rig = new Rig();
        Rig.Fill(rig.Frame, (x, y) => (byte)(x + 2 * y + 1));

        rig.Panels.RestoreBackground(1, 15, 3);

        // left = 10 - 15 < 0: the page starts at column 0 and the saved copy at its column 5; top = 7
        Assert.Equal(rig.Frame.Pixels[0 * 29 + 5], rig.Page1.Pixels[7 * 320 + 0]);
        Assert.Equal(rig.Frame.Pixels[3 * 29 + 9], rig.Page1.Pixels[10 * 320 + 4]);
        // the saved sub-surface is columns 5..27, 23 wide: page columns 0..22
        Assert.NotEqual(0, rig.Page1.Pixels[7 * 320 + 22]);
        Assert.Equal(0, rig.Page1.Pixels[7 * 320 + 23]);
        Assert.Equal(0, rig.Page1.Pixels[6 * 320 + 0]);
    }

    [Fact]
    public void RestoringWithAPlateAlsoRestoresThePlate()
    {
        var rig = new Rig();
        rig.Panels.PartyMode = 5;
        Rig.Fill(rig.Frame, (_, _) => 11);
        Rig.Fill(rig.Plate, (x, y) => (byte)(x + y + 1));
        var allocated = rig.Allocated;

        rig.Panels.RestoreBackground(0, 0, 0);

        Assert.Equal(11, rig.Page0.Pixels[10 * 320 + 10]);
        Assert.Equal(rig.Plate.Pixels[0], rig.Page0.Pixels[4 * 320 + 215]);
        // the plate's saved sub-surface is (0,0)-(99,33): 100 x 34 of the 101 x 35
        Assert.Equal(rig.Plate.Pixels[33 * 101 + 99], rig.Page0.Pixels[37 * 320 + 314]);
        Assert.Equal(0, rig.Page0.Pixels[37 * 320 + 315]);
        Assert.Equal(0, rig.Page0.Pixels[38 * 320 + 314]);
        Assert.Equal(allocated, rig.Allocated);
    }

    [Fact]
    public void AViewOffsetFarOutsideTheScreenMakesTheFrameRectangleDegenerateAndCopiesNothing()
    {
        var rig = new Rig();
        Rig.Fill(rig.Frame, (_, _) => 77);
        var allocated = rig.Allocated;

        // right = 38 + 300 > 319: the original sets it to 0, so the page's rectangle runs from column 310 back to 0, which the copy's check refuses
        rig.Panels.RestoreBackground(1, -300, 0);

        Assert.Equal(0, rig.Page1.Pixels.Max());
        Assert.Equal(allocated, rig.Allocated);
    }

    [Fact]
    public void ThePlateRestoreRunsOnceAfterThePlateWasDrawnAndCoversBothPages()
    {
        var rig = new Rig();
        Rig.Fill(rig.Plate, (x, y) => (byte)(x + y + 1));
        var allocated = rig.Allocated;

        rig.Panels.RestorePlate();
        Assert.Equal(0, rig.Page0.Pixels.Max());                      // the plate was not drawn: nothing to restore

        rig.Panels.PlateDrawn = 1;
        rig.Panels.RestorePlate();

        Assert.Equal((short)0, rig.Panels.PlateDrawn);
        foreach (var page in new[] { rig.Page0, rig.Page1 })
        {
            Assert.Equal(1, page.Pixels[4 * 320 + 215]);
            Assert.Equal(5, page.Pixels[4 * 320 + 219]);
            Assert.Equal(0, page.Pixels[3 * 320 + 215]);
        }
        Assert.Equal(allocated, rig.Allocated);

        Rig.Fill(rig.Page0, (_, _) => 0);
        rig.Panels.RestorePlate();                                    // the flag is clear again
        Assert.Equal(0, rig.Page0.Pixels.Max());
    }

    [Fact]
    public void ThePlateRestoreStopsWhenASubSurfaceCannotBeMadeButStillClearsTheFlag()
    {
        var rig = new Rig();
        Rig.Fill(rig.Plate, (_, _) => 5);
        rig.Panels.PlateDrawn = 1;
        while (rig.Allocated < GraphicsSurfaces.SlotCount)
        {
            Assert.NotEqual((ushort)0xFFFF, rig.Surfaces.CreateSub(1, 0, 0, 1, 1));
        }
        rig.Panels.RestorePlate();
        Assert.Equal((short)0, rig.Panels.PlateDrawn);
        Assert.Equal(0, rig.Page0.Pixels.Max());
    }

    [Fact]
    public void TextWidthSumsTheGlyphWidthsUpToTheZero()
    {
        var glyphs = Enumerable.Range(0, 128).Select(c => new Glyph(c == 65 ? 7 : 5, [])).ToArray();
        var font = new Font(8, 0, 0, new byte[256], glyphs);
        Assert.Equal(12, InterfacePanels.TextWidth(font, "AB\0C"u8));
        Assert.Equal(0, InterfacePanels.TextWidth(font, ReadOnlySpan<byte>.Empty));
        Assert.Equal(0, InterfacePanels.TextWidth(font, "\0A"u8));
    }
}
