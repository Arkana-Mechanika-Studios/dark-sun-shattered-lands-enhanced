using DarkSun.Content.Graphics;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;

namespace DarkSun.Host.Tests;

/// <summary>The conversion of a screen page and the VGA palette to the window's pixels, headless.</summary>
public sealed class SdlScreenTests
{
    [Fact]
    public void TheDacExpandsSixBitsToEightAsTheCapturesDo()
    {
        var dac = new VgaDac();
        dac.Write(1, 63, 0, 32);
        var table = new uint[Palette.Colors];

        SdlScreen.ConvertPalette(dac.Colors, table);

        Assert.Equal(0xFF000000u, table[0]);
        Assert.Equal(0xFFFF0082u, table[1]);                 // 63 -> 255, 32 -> 130
    }

    [Fact]
    public void TheDacKeepsSixBitsOnly()
    {
        var dac = new VgaDac();
        dac.Write(2, 0x7F, 0x40, 1);

        Assert.Equal(((byte)0x3F, (byte)0, (byte)1), dac.Read(2));
    }

    [Fact]
    public void APageIsShownThroughThePaletteIgnoringTheCoverageMask()
    {
        var dac = new VgaDac();
        dac.Write(5, 0, 63, 0);
        var page = new IndexedCanvas(320, 200);
        page.Pixels[0] = 5;
        page.Pixels[320 * 200 - 1] = 5;
        var table = new uint[Palette.Colors];
        var argb = new uint[320 * 200];

        SdlScreen.ConvertPalette(dac.Colors, table);
        SdlScreen.ConvertPage(page, table, argb);

        Assert.Equal(0xFF00FF00u, argb[0]);
        Assert.Equal(0xFF000000u, argb[1]);
        Assert.Equal(0xFF00FF00u, argb[^1]);
    }

    [Fact]
    public void APageOfAnotherSizeIsRefused() =>
        Assert.Throws<ArgumentException>(() => SdlScreen.ConvertPage(new IndexedCanvas(640, 400), new uint[256], new uint[640 * 400]));

    [Fact]
    public void WritingARangeSetsTheColoursAndChangesTheVersion()
    {
        var dac = new VgaDac();
        var before = dac.Version;

        dac.WriteRange([1, 2, 3, 4, 5, 6], 10, 2);

        Assert.Equal(((byte)4, (byte)5, (byte)6), dac.Read(11));
        Assert.NotEqual(before, dac.Version);
    }
}
