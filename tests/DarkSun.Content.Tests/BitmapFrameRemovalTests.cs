using System.Buffers.Binary;
using DarkSun.Content.Graphics;

namespace DarkSun.Content.Tests;

/// <summary>
/// Taking a frame out of an image resource (sub_5E2AD, exe 0x5379D), worked out by hand from the original's code: the data after the frame
/// moves down, the size, the count and every offset are corrected, the table loses its slot, and the size's last step has the original's
/// borrow slip.
/// </summary>
public sealed class BitmapFrameRemovalTests
{
    /// <summary>A resource: the size dword, the count word, one offset per frame and the frames' data.</summary>
    private static byte[] Resource(params byte[][] frames)
    {
        var header = 6 + 4 * frames.Length;
        var bytes = new byte[header + frames.Sum(f => f.Length)];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)bytes.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), (ushort)frames.Length);
        var at = header;
        for (var i = 0; i < frames.Length; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(6 + 4 * i), (uint)at);
            frames[i].CopyTo(bytes, at);
            at += frames[i].Length;
        }
        return bytes;
    }

    private static (uint Size, int Count, uint[] Offsets) Header(byte[] resource) =>
        (BinaryPrimitives.ReadUInt32LittleEndian(resource), BinaryPrimitives.ReadUInt16LittleEndian(resource.AsSpan(4)),
            [.. Enumerable.Range(0, BinaryPrimitives.ReadUInt16LittleEndian(resource.AsSpan(4)))
                .Select(i => BinaryPrimitives.ReadUInt32LittleEndian(resource.AsSpan(6 + 4 * i)))]);

    private static readonly byte[] A = [1, 1, 1, 1, 1];
    private static readonly byte[] B = [2, 2, 2, 2, 2, 2, 2];
    private static readonly byte[] C = [3, 3, 3];

    private static void AssertHeader(byte[] resource, uint size, uint[] offsets)
    {
        var header = Header(resource);
        Assert.Equal(size, header.Size);
        Assert.Equal(offsets.Length, header.Count);
        Assert.Equal(offsets, header.Offsets);
    }

    private static byte[] Frame(byte[] resource, int index)
    {
        var (size, _, offsets) = Header(resource);
        var end = index + 1 < offsets.Length ? offsets[index + 1] : size;
        return resource[(int)offsets[index]..(int)end];
    }

    [Fact]
    public void ASingleByteMoveIsSkippedLikeTheOriginalsMemmove()
    {
        // an empty last frame with one byte of frame data before it: the table shift moves size - 14 = 1 byte, which the original's
        // memmove skips (a content-v1-3 trial case), so the new last slot keeps its corrected offset
        var resource = Resource([0xA8], []);
        BitmapFrameRemoval.Remove(resource, 1);
        Assert.Equal<byte>([11, 0, 0, 0, 1, 0, 10, 0, 0, 0, 11, 0, 0, 0, 0xA8], resource);
    }

    [Fact]
    public void AMiddleFrameIsTakenOutAndTheOthersMoveDown()
    {
        var resource = Resource(A, B, C);
        BitmapFrameRemoval.Remove(resource, 1);
        // the table is 6 + 8 bytes now, the frames A (5) and C (3) follow it
        AssertHeader(resource, 22, [14, 19]);
        Assert.Equal(A, Frame(resource, 0));
        Assert.Equal(C, Frame(resource, 1));
    }

    [Fact]
    public void TheLastFrameIsCutOffTheEnd()
    {
        var resource = Resource(A, B, C);
        BitmapFrameRemoval.Remove(resource, 2);
        AssertHeader(resource, 26, [14, 19]);
        Assert.Equal(A, Frame(resource, 0));
        Assert.Equal(B, Frame(resource, 1));
    }

    [Fact]
    public void TheFirstFrameIsTakenOut()
    {
        var resource = Resource(A, B, C);
        BitmapFrameRemoval.Remove(resource, 0);
        AssertHeader(resource, 24, [14, 21]);
        Assert.Equal(B, Frame(resource, 0));
        Assert.Equal(C, Frame(resource, 1));
    }

    [Fact]
    public void TheOnlyFrameLeavesAnEmptyTable()
    {
        var resource = Resource(A);
        BitmapFrameRemoval.Remove(resource, 0);
        AssertHeader(resource, 6, []);
    }

    [Fact]
    public void FramesAreTakenOutOneByOneFromTheEnd()
    {
        var resource = Resource(A, B, C);
        BitmapFrameRemoval.Remove(resource, 2);
        BitmapFrameRemoval.Remove(resource, 1);
        AssertHeader(resource, 15, [10]);
        Assert.Equal(A, Frame(resource, 0));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(40)]
    [InlineData(0xFFFF)]
    public void AFramePastTheLastLeavesTheResourceAlone(int frame)
    {
        var resource = Resource(A, B, C);
        var before = (byte[])resource.Clone();
        BitmapFrameRemoval.Remove(resource, frame);
        Assert.Equal(before, resource);
    }

    [Fact]
    public void AResourceWithNoFramesIsLeftAlone()
    {
        var resource = Resource();
        var before = (byte[])resource.Clone();
        BitmapFrameRemoval.Remove(resource, 0);
        Assert.Equal(before, resource);
    }

    [Fact]
    public void ACountAboveHalfTheWordCountsAsNegativeAndEndsTheCall()
    {
        var resource = Resource(A, B);
        BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(4), 0x8001);
        var before = (byte[])resource.Clone();
        BitmapFrameRemoval.Remove(resource, 0);
        Assert.Equal(before, resource);
    }

    [Fact]
    public void ASizeWhoseLowWordIsBelowFourLosesOneMoreAndKeepsItsHighWord()
    {
        // a first frame of 0xFFF4 bytes and a last of 3 behind a 14-byte table: the last one goes, the size is 0x10002 (the low word 2), and the
        // slot goes last: 2 - 4 borrows, and the original takes the borrow off the same low word, not the high one, so 0xFFFD with the high word 1
        var resource = Resource(new byte[0xFFF4], C);
        BitmapFrameRemoval.Remove(resource, 1);
        Assert.Equal(0x1FFFDu, BinaryPrimitives.ReadUInt32LittleEndian(resource));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(resource.AsSpan(4)));
        Assert.Equal(10u, BinaryPrimitives.ReadUInt32LittleEndian(resource.AsSpan(6)));
    }

    [Fact]
    public void ATableWhoseOffsetsLieOutsideTheBytesIsAFatalError()
    {
        var resource = Resource(A, B, C);
        BinaryPrimitives.WriteUInt32LittleEndian(resource.AsSpan(6 + 4 * 2), 0x7FFFFFFF);
        Assert.Throws<InvalidDataException>(() => BitmapFrameRemoval.Remove(resource, 1));
    }
}
