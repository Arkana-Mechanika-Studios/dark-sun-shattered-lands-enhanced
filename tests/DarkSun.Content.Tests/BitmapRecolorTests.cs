using System.Buffers.Binary;
using DarkSun.Content.Graphics;

namespace DarkSun.Content.Tests;

/// <summary>The in-place recolouring of image resources (sub_20FA4 exe 0x163A4), worked out by hand from the symbolic assembly; the original has no captured case for it.</summary>
public sealed class BitmapRecolorTests
{
    /// <summary>The 4x2 frame of BitmapTests: row 0 a literal run of 3 then a repeated run of 1; row 1 one repeated run of 2.</summary>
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

    private static byte[] Inverse()
    {
        var table = new byte[BitmapRecolor.TableSize];
        for (var v = 0; v < table.Length; v++)
        {
            table[v] = (byte)(255 - v);
        }
        return table;
    }

    /// <summary>A resource of the given frames laid out one after the other; the frame table lists the given offsets (by default the real ones).</summary>
    private static byte[] Resource(int frames, int[]? offsets = null)
    {
        var first = 6 + 4 * frames;
        var resource = new byte[first + frames * Frame.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(resource, 0xAABBCCDD);
        BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(4), (ushort)frames);
        for (var f = 0; f < frames; f++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(resource.AsSpan(6 + 4 * f), (uint)(offsets?[f] ?? first + f * Frame.Length));
            Frame.CopyTo(resource, first + f * Frame.Length);
        }
        return resource;
    }

    [Fact]
    public void OnlyThePixelBytesGoThroughTheTable()
    {
        var resource = Resource(1);
        var expected = (byte[])resource.Clone();
        // the pixel bytes of Frame: 1 2 3 (literals), 9 and 7 (repeated); the controls, counts, columns and rows stay
        foreach (var at in new[] { 10 + 10, 10 + 11, 10 + 12, 10 + 18, 10 + 25 })
        {
            expected[at] = (byte)(255 - expected[at]);
        }

        BitmapRecolor.Apply(resource, Inverse());

        Assert.Equal(expected, resource);
        var image = Bitmap.Read(resource).Frame(0)!.ToImage();
        Assert.Equal([254, 253, 252, 246, 0, 0, 248, 248], image.Pixels);
    }

    [Fact]
    public void ARepeatRunTranslatesItsOneByteAndALiteralRunEveryByte()
    {
        // a frame of one row: a literal run of 2 (control 2), then a repeated run of 100 (control 199)
        byte[] frame = [200, 0, 1, 0, 0, 0x00, 0x80, 102, 5, 0x02, 10, 20, 0xC7, 30, 0xFF];
        var resource = new byte[10 + frame.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(resource.AsSpan(6), 10);
        frame.CopyTo(resource, 10);
        var table = Inverse();

        BitmapRecolor.Apply(resource, table);

        Assert.Equal(new byte[] { 0x02, 245, 235, 0xC7, 225 }, resource[19..24]);
    }

    [Fact]
    public void LaterFramesAreTakenToFollowTheFirstWhateverTheFrameTableSays()
    {
        // the second table entry points back at the first frame; the walk ignores it and goes on from the end of the first
        var resource = Resource(2, [14, 14]);
        var plain = Resource(2);

        BitmapRecolor.Apply(resource, Inverse());
        BitmapRecolor.Apply(plain, Inverse());

        Assert.Equal(plain[14..], resource[14..]);
        Assert.Equal(254, resource[14 + 10]);                               // translated once
        Assert.Equal(254, resource[14 + Frame.Length + 10]);                // the second frame too
    }

    [Fact]
    public void NoFramesLeaveTheResourceAlone()
    {
        var resource = Resource(1);
        BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(4), 0);
        var before = (byte[])resource.Clone();
        BitmapRecolor.Apply(resource, Inverse());
        Assert.Equal(before, resource);
    }

    [Fact]
    public void ATruncatedStreamOrAShortTableIsRefused()
    {
        var resource = Resource(1);
        Assert.Throws<InvalidDataException>(() => BitmapRecolor.Apply(resource.AsSpan(0, resource.Length - 3), Inverse()));
        Assert.Throws<ArgumentException>(() => BitmapRecolor.Apply(resource, new byte[255]));
        Assert.Throws<InvalidDataException>(() => BitmapRecolor.Apply(new byte[5], Inverse()));
    }
}
