using System.Buffers.Binary;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;

namespace DarkSun.Presentation.Tests;

/// <summary>Drawing a BMP resource centred on a point (sub_70E80 exe 0x67890), worked out by hand from the symbolic assembly; the original has no captured case for it.</summary>
public sealed class CentredBitmapTests
{
    private const int Picture = 5000;

    /// <summary>A 4 x 2 frame: row 0 is 1 2 3 9, row 1 is two uncovered pixels then 7 7.</summary>
    private static readonly byte[] Frame =
    [
        4, 0, 2, 0,
        0,
        0x00, 0x00, 3, 4, 0x04, 1, 2, 3,
        0x03, 0x80, 1, 2, 0x01, 9,
        1,
        0x02, 0x80, 2, 2, 0x03, 7,
        0xFF,
    ];

    private static GuiArt Art()
    {
        var resource = new byte[10 + Frame.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(resource.AsSpan(6), 10);
        Frame.CopyTo(resource, 10);
        var archive = new GffBuilder().Add(Font.FontType, Font.UiFontId, new byte[0x108]).Add(Bitmap.BitmapType, Picture, resource).Build();
        return GuiArt.Load(archive, new GffBuilder().Build());
    }

    /// <summary>The left, top, right and bottom of the covered pixels of the canvas, or null for an empty one.</summary>
    private static (int Left, int Top, int Right, int Bottom)? Bounds(IndexedCanvas canvas)
    {
        var covered = Enumerable.Range(0, canvas.Covered.Length).Where(k => canvas.Covered[k]).ToList();
        return covered.Count == 0 ? null : (covered.Min(k => k % canvas.Width), covered.Min(k => k / canvas.Width),
            covered.Max(k => k % canvas.Width), covered.Max(k => k / canvas.Width));
    }

    [Fact]
    public void ModeZeroDrawsAtThePoint()
    {
        var canvas = new IndexedCanvas(320, 200);
        CentredBitmap.Draw(canvas, Art(), Picture, CentredBitmap.AtPoint, 10, 20);
        Assert.Equal((10, 20, 13, 21), Bounds(canvas));
        Assert.Equal(1, canvas.Pixels[20 * 320 + 10]);
        Assert.Equal(9, canvas.Pixels[20 * 320 + 13]);
        Assert.False(canvas.Covered[21 * 320 + 10]);
        Assert.Equal(7, canvas.Pixels[21 * 320 + 12]);
    }

    [Theory]
    [InlineData(CentredBitmap.CentreX, 49, 50)]            // ((100 - 4) >> 1) + 1 = 49 across, the row as given
    [InlineData(CentredBitmap.CentreY, 100, 25)]           // ((50 - 2) >> 1) + 1 = 25 down, the column as given
    [InlineData(CentredBitmap.CentreBoth, 49, 25)]
    [InlineData(7, 100, 50)]                               // an unknown mode draws at the point
    public void TheCentringModesPlaceTheLeftAndTheTop(int mode, int left, int top)
    {
        var canvas = new IndexedCanvas(320, 200);
        CentredBitmap.Draw(canvas, Art(), Picture, mode, 100, 50);
        Assert.Equal((left, top, left + 3, top + 1), Bounds(canvas));
    }

    [Fact]
    public void APictureWiderThanThePointIsPushedOffThePageByTheUnsignedShift()
    {
        var canvas = new IndexedCanvas(320, 200);
        CentredBitmap.Draw(canvas, Art(), Picture, CentredBitmap.CentreX, 1, 5);     // (1 - 4) = 0xFFFD, >> 1 = 0x7FFE, + 1 = 0x7FFF
        Assert.Null(Bounds(canvas));
    }

    [Fact]
    public void AMissingResourceDrawsNothing()
    {
        var canvas = new IndexedCanvas(320, 200);
        CentredBitmap.Draw(canvas, Art(), Picture + 1, CentredBitmap.CentreBoth, 100, 50);
        Assert.Null(Bounds(canvas));
    }
}
