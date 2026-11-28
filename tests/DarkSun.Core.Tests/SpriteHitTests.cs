using System.Buffers.Binary;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The sprite pixel test sub_24936 exe 0x19D36 (147D:0166), worked out by hand from the original's code over a bitmap built with the
/// layout it reads: a frame count word at +4, a dword offset per frame from +6, each frame two size words and then rows (the row's y,
/// spans of start x with the last-span flag in the top bit, width, data length and data) up to a row of FF.
/// </summary>
public sealed class SpriteHitTests
{
    /// <summary>A bitmap of two frames: frame 0 has row 2 with a span from x 3 (width 4) and row 5 with two spans (x 0, width 1; x 10, width 2).</summary>
    internal static byte[] Bitmap()
    {
        var data = new byte[200];
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(6), 14);
        var at = 14 + 4;
        void Span(int start, bool last, int width, params byte[] pixels)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at), (ushort)(start | (last ? 0x8000 : 0)));
            data[at + 2] = (byte)width;
            data[at + 3] = (byte)pixels.Length;
            pixels.CopyTo(data, at + 4);
            at += 4 + pixels.Length;
        }
        data[at++] = 2;
        Span(3, true, 4, 1, 2, 3, 4);
        data[at++] = 5;
        Span(0, false, 1, 9);
        Span(10, true, 2, 7, 7);
        data[at++] = 0xFF;
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(10), (uint)at);
        at += 4;
        data[at++] = 0;
        Span(0, true, 0);
        data[at++] = 0xFF;
        return data;
    }

    [Theory]
    [InlineData(3, 2, true)]
    [InlineData(5, 2, true)]
    [InlineData(7, 2, true)]         // the span covers one pixel more than its width: 3 + 4
    [InlineData(8, 2, false)]
    [InlineData(2, 2, false)]        // the span starts after the point
    [InlineData(4, 3, false)]        // no row 3
    [InlineData(4, 1, false)]
    [InlineData(0, 5, true)]
    [InlineData(1, 5, true)]
    [InlineData(2, 5, false)]        // between the spans: the next one starts after the point
    [InlineData(10, 5, true)]
    [InlineData(12, 5, true)]
    [InlineData(13, 5, false)]
    public void ARowAndAColumnAreOnASpanOrNot(int x, int y, bool expected) =>
        Assert.Equal(expected, SpriteHit.Test(Bitmap(), 0, 0, 0, x, y));

    [Fact]
    public void TheOriginMovesTheFrame()
    {
        Assert.True(SpriteHit.Test(Bitmap(), 0, 100, 50, 105, 52));
        Assert.False(SpriteHit.Test(Bitmap(), 0, 100, 50, 105, 53));
        Assert.True(SpriteHit.Test(Bitmap(), 0, -4, -2, -1, 0));
    }

    [Fact]
    public void RowsAreMatchedOnTheLowByteOfY() => Assert.True(SpriteHit.Test(Bitmap(), 0, 0, 0, 3, 2 + 256));

    [Fact]
    public void AnotherFrameHasItsOwnRows()
    {
        Assert.True(SpriteHit.Test(Bitmap(), 1, 0, 0, 0, 0));
        Assert.False(SpriteHit.Test(Bitmap(), 1, 0, 0, 3, 2));
    }

    [Fact]
    public void AFrameThatDoesNotExistIsNeverHit()
    {
        Assert.False(SpriteHit.Test(Bitmap(), 2, 0, 0, 3, 2));
        Assert.False(SpriteHit.Test(Bitmap(), -1, 0, 0, 3, 2));
    }

    [Fact]
    public void ARowRunningPastTheEndOfTheResourceEndsTheSearch() =>
        Assert.False(SpriteHit.Test(Bitmap().AsSpan(0, 22), 0, 0, 0, 40, 9));
}
