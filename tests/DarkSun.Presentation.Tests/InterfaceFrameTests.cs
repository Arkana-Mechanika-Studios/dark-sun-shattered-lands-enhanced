using System.Buffers.Binary;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Tests;

/// <summary>The interface frame picture (sub_2956E exe 0x1E96E) and the input-mode colours (sub_29D26 exe 0x1F126), worked out by hand from the matched C; the original has no captured case for them.</summary>
public sealed class InterfaceFrameTests
{
    /// <summary>A 2 x 1 frame of the colours 4 and 5.</summary>
    private static byte[] Frame(byte left, byte right) => [2, 0, 1, 0, 0, 0x00, 0x80, 2, 3, 0x02, left, right, 0xFF];

    // a BMP chunk of two frames: the first of colours 4 5, the second of colours 6 7
    private static byte[] Bitmap2()
    {
        var first = Frame(4, 5);
        var second = Frame(6, 7);
        var bytes = new byte[10 + 4 + first.Length + second.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(6), 14);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(10), (uint)(14 + first.Length));
        first.CopyTo(bytes, 14);
        second.CopyTo(bytes, 14 + first.Length);
        return bytes;
    }

    private static (InterfaceFrame Frame, IndexedCanvas Page0, IndexedCanvas Page1) Rig(bool withBitmap = true)
    {
        var surfaces = new GraphicsSurfaces(0x100, 0x1000);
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
        var builder = new GffBuilder().Add(Font.FontType, Font.UiFontId, new byte[0x108]);
        if (withBitmap)
        {
            builder.Add(Bitmap.BitmapType, InterfaceFrame.BitmapId, Bitmap2());
        }
        return (new InterfaceFrame(canvases, GuiArt.Load(builder.Build(), new GffBuilder().Build())), page0, page1);
    }

    [Fact]
    public void AFrameIsDrawnAtTenTenOnTheSurfaceAndRemembered()
    {
        var (frame, page0, page1) = Rig();
        frame.Draw(1, 1, 0);
        Assert.Equal((6, 7), (page1.Pixels[10 * 320 + 10], page1.Pixels[10 * 320 + 11]));
        Assert.False(page0.Covered[10 * 320 + 10]);
        Assert.Equal((ushort)1, frame.Frame);
    }

    [Fact]
    public void ModeOneDrawsTheOtherScreenPageToo()
    {
        var (frame, page0, page1) = Rig();
        frame.Draw(0, 0, 1);
        Assert.Equal((4, 5), (page0.Pixels[10 * 320 + 10], page0.Pixels[10 * 320 + 11]));
        Assert.Equal((4, 5), (page1.Pixels[10 * 320 + 10], page1.Pixels[10 * 320 + 11]));
    }

    [Fact]
    public void AnyOtherModeOrASurfaceBeyondThePagesDrawsOnlyOnce()
    {
        var (frame, page0, page1) = Rig();
        frame.Draw(1, 0, 2);
        Assert.False(page0.Covered[10 * 320 + 10]);
        Assert.True(page1.Covered[10 * 320 + 10]);
    }

    [Fact]
    public void ANegativeFrameOrAMissingPictureDrawsNothingAndKeepsTheFrame()
    {
        var (frame, _, page1) = Rig();
        frame.Draw(1, 1, 0);
        frame.Draw(1, -1, 1);
        Assert.Equal((ushort)1, frame.Frame);
        var (missing, _, page1b) = Rig(withBitmap: false);
        missing.Draw(1, 0, 1);
        Assert.False(page1b.Covered[10 * 320 + 10]);
        Assert.Equal((ushort)0, missing.Frame);
        Assert.True(page1.Covered[10 * 320 + 10]);
    }

    [Fact]
    public void AFrameBeyondThePictureDrawsNothingAndKeepsTheFrame()
    {
        var (frame, _, page1) = Rig();
        frame.Draw(1, 5, 0);
        Assert.False(page1.Covered[10 * 320 + 10]);
        Assert.Equal((ushort)0, frame.Frame);
    }

    private static TextContext Context() => new() { Font = new Font(8, 0, 0, Enumerable.Range(0, 256).Select(i => (byte)i).ToArray(), []) };

    [Fact]
    public void ModeZeroSetsOnlySlotFiveAndLeavesTheFont()
    {
        var colours = new GuiColors();
        var text = Context();
        InterfaceModes.Apply(0, colours, text);
        Assert.Equal(Enumerable.Range(0, 10).Select(k => (short)(k == 5 ? 0xFE : 0)), Enumerable.Range(0, 10).Select(k => colours[k]));
        Assert.Equal(0, text.Font!.RemapCount);
    }

    [Theory]
    [InlineData(1, new short[] { 0x12, 0x14, 0x18, 0x1D, 0x4D, 0x2D, 0x16, 0, 0x34, 0x2F }, 0x11)]
    [InlineData(2, new short[] { 0x12, 0x14, 0x18, 0x1D, 0x4D, 0x13, 0x17, 0, 0x34, 0x10 }, 0x1A)]
    [InlineData(3, new short[] { 0x12, 0x14, 0x18, 0x1D, 0x11, 0xFE, 0x11, 0, 0x34, 0x11 }, 0x19)]
    [InlineData(4, new short[] { 0x12, 0x14, 0x18, 0x1D, 0x2F, 0x1B, 0x19, 0, 0x34, 0x4D }, 0x11)]
    [InlineData(5, new short[] { 0x12, 0x14, 0x18, 0x1D, 0x4D, 0x11, 0x16, 0, 0x34, 0x4D }, 0x1D)]
    [InlineData(6, new short[] { 0x12, 0x14, 0x18, 0x1D, 0x4D, 0x81, 0xBB, 0, 0x34, 0x2F }, 0x96)]
    public void EachModeSetsTheTenSlotsAndRemapsTheBodyColour(int mode, short[] slots, int bodyColour)
    {
        var colours = new GuiColors();
        var text = Context();
        InterfaceModes.Apply(mode, colours, text);
        Assert.Equal(slots, Enumerable.Range(0, 10).Select(k => colours[k]));
        Assert.Equal(bodyColour, text.Font!.ColorMap[0x14]);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(7)]
    [InlineData(300)]
    public void AModeOutsideZeroToSixChangesNothing(int mode)
    {
        var colours = new GuiColors();
        var text = Context();
        InterfaceModes.Apply(mode, colours, text);
        Assert.All(Enumerable.Range(0, 10), k => Assert.Equal(0, colours[k]));
        Assert.Equal(0, text.Font!.RemapCount);
    }
}
