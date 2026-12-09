using System.Buffers.Binary;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;

namespace DarkSun.Content.Tests;

public sealed class BitmapTests
{
    /// <summary>A 4x2 frame: row 0 a literal run of 3 then a repeated run of 1; row 1 one span at column 2.</summary>
    private static readonly byte[] Frame =
    [
        4, 0, 2, 0,                      // width 4, height 2
        0,                               // row 0
        0x00, 0x00, 3, 4, 0x04, 1, 2, 3, // x 0, 3 pixels, 4 bytes: control 4 = 3 literals
        0x03, 0x80, 1, 2, 0x01, 9,       // x 3 (last span of the row), 1 pixel: control 1 = repeat 9 once
        1,                               // row 1
        0x02, 0x80, 2, 2, 0x03, 7,       // x 2 (last), 2 pixels: control 3 = repeat 7 twice
        0xFF,
    ];

    [Fact]
    public void FramesDecodeLiteralAndRepeatedRuns()
    {
        var frame = BitmapFrame.Read(Frame);
        Assert.Equal((4, 2), (frame.Width, frame.Height));
        Assert.Equal(3, frame.Spans.Count);
        var image = frame.ToImage();
        Assert.Equal([1, 2, 3, 9, 0, 0, 7, 7], image.Pixels);
        Assert.Equal([true, true, true, true, false, false, true, true], image.Covered);
    }

    [Fact]
    public void ResourcesListTheirFramesByOffset()
    {
        var resource = new byte[10 + Frame.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(resource.AsSpan(6), 10);
        Frame.CopyTo(resource, 10);

        var bitmap = Bitmap.Read(resource);

        Assert.Single(bitmap.Frames);
        Assert.NotNull(bitmap.Frame(0));
        Assert.Null(bitmap.Frame(1));
        Assert.Null(bitmap.Frame(-1));                  // compared unsigned, as the dimension readers do
    }

    [Fact]
    public void TheLeadingDwordIsTheOneAtOffsetZero()
    {
        var resource = new byte[10 + Frame.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(resource, 0xA1B2C3D4);
        BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(resource.AsSpan(6), 10);
        Frame.CopyTo(resource, 10);
        Assert.Equal(0xA1B2C3D4u, Bitmap.Read(resource).Leading);              // sub_1FF17 exe 0x15317
    }

    [Fact]
    public void InconsistentSpansAreRejected()
    {
        var bad = (byte[])Frame.Clone();
        bad[7] = 4;                                     // the first span declares 4 pixels but encodes 3
        Assert.Throws<InvalidDataException>(() => BitmapFrame.Read(bad));
        var wide = (byte[])Frame.Clone();
        wide[0] = 3;                                    // the row-0 spans reach column 4 of a 3-wide frame
        Assert.Throws<InvalidDataException>(() => BitmapFrame.Read(wide));
    }

    [Fact]
    public void AResourceWithAnUndecodableFrameKeepsItEmptyAndSaysSo()
    {
        var bad = (byte[])Frame.Clone();
        bad[7] = 4;                                     // the first span declares 4 pixels but encodes 3 (a wrongly packed sprite)
        var resource = new byte[10 + bad.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(resource.AsSpan(6), 10);
        bad.CopyTo(resource, 10);
        var told = new List<string>();
        var before = Bitmap.Damaged;
        Bitmap.Damaged = told.Add;
        try
        {
            var frame = Bitmap.Read(resource).Frames[0];
            Assert.Empty(frame.Spans);
            Assert.Equal((BitmapFrame.Read(Frame).Width, BitmapFrame.Read(Frame).Height), (frame.Width, frame.Height));
            Assert.Single(told);
        }
        finally
        {
            Bitmap.Damaged = before;
        }
    }

    /// <summary>
    /// Every image chunk of the player's installed archives (only read): every frame decodes and its spans fit the
    /// frame (some frames are empty: fully transparent), and region tiles are 16x16.
    /// </summary>
    [Fact]
    public void EveryInstalledImageDecodes()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var frames = 0;
        var covered = 0L;
        foreach (var path in Directory.EnumerateFiles(folder, "*.GFF"))
        {
            var archive = GffArchive.Parse(File.ReadAllBytes(path));
            foreach (var type in Bitmap.ImageTypes)
            {
                foreach (var chunk in archive.Chunks(type))
                {
                    var bitmap = Bitmap.Read(archive.Read(chunk));
                    foreach (var frame in bitmap.Frames)
                    {
                        covered += frame.ToImage().Covered.Count(c => c);
                        if (type == Bitmap.TileType)
                        {
                            Assert.Equal((16, 16), (frame.Width, frame.Height));
                        }
                        frames++;
                    }
                }
            }
        }
        Assert.True(frames > 0 && covered > 0, "no image found in the installed archives");
    }
}
