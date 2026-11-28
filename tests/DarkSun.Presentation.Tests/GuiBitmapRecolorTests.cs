using DarkSun.Content.Graphics;

namespace DarkSun.Presentation.Tests;

/// <summary>The recolour gate of the GUI bitmaps (src/DarkSun.Presentation/GuiBitmapRecolor.cs): sub_35C3F from its matched C.</summary>
public sealed class GuiBitmapRecolorTests
{
    // one frame of one row and one literal run of 2 pixels (values 1 and 2)
    private static byte[] Resource()
    {
        byte[] frame = [2, 0, 1, 0, 0, 0x00, 0x80, 2, 3, 0x02, 1, 2, 0xFF];
        var resource = new byte[10 + frame.Length];
        resource[4] = 1;
        resource[6] = 10;
        frame.CopyTo(resource, 10);
        return resource;
    }

    private static byte[] Inverse() => [.. Enumerable.Range(0, 256).Select(v => (byte)(255 - v))];

    [Fact]
    public void ANullBitmapIsRefusedWhateverTheFlags()
    {
        Assert.Equal(-1, GuiBitmapRecolor.Apply(null, GuiBitmapRecolor.RecolorFlag, Inverse()));
        Assert.Equal(-1, GuiBitmapRecolor.Apply(null, 0, Inverse()));
    }

    [Fact]
    public void WithTheFlagClearTheBitmapIsLeftAlone()
    {
        var resource = Resource();
        var before = (byte[])resource.Clone();
        Assert.Equal(0, GuiBitmapRecolor.Apply(resource, 0xFFF7, Inverse()));
        Assert.Equal(before, resource);
    }

    [Fact]
    public void WithTheFlagSetThePixelsGoThroughTheTable()
    {
        var resource = Resource();
        Assert.Equal(0, GuiBitmapRecolor.Apply(resource, 0x0018, Inverse()));          // other bits set too: the test is a mask
        Assert.Equal([254, 253], resource[20..22]);
    }
}
