namespace DarkSun.Presentation.Tests;

/// <summary>The surface table's allocation limits and deletion; the original has cases only for the (4,6,19,17) rectangle.</summary>
public sealed class SurfaceTests
{
    [Fact]
    public void AllocationSizeIsPlanarBytesRoundedUpToParagraphs()
    {
        var surfaces = new GraphicsSurfaces(0x100, 0x400);
        var handle = surfaces.Create(4, 6, 19, 17);
        Assert.Equal((ushort)2, handle);
        // ((19 >> 2) - (4 >> 2) + 1) * (17 - 6 + 1) = 4 * 12 = 48 bytes = 3 paragraphs
        Assert.Equal((ushort)3, surfaces.Paragraphs(handle));
        Assert.Equal((ushort)0x100, surfaces.Base(handle));
        Assert.Equal((ushort)0x103, surfaces.ArenaNext);
    }

    [Fact]
    public void ASizeAboveTheLimitOrAFullArenaIsRefusedWithoutChangingAnything()
    {
        var surfaces = new GraphicsSurfaces(0x100, 0x110);
        Assert.Equal((ushort)0xFFFF, surfaces.Create(0, 0, 319, 200));    // 80 * 201 = 16080 > 0x3E80
        Assert.Equal((ushort)0xFFFF, surfaces.Create(0, 0, 63, 31));      // 16 * 32 = 512 bytes = 32 paragraphs: past the limit
        Assert.Equal((ushort)0x100, surfaces.ArenaNext);
        Assert.False(surfaces.IsAllocated(2));
        Assert.Equal((ushort)2, surfaces.Create(0, 0, 63, 3));            // 16 * 4 = 64 bytes = 4 paragraphs fits
    }

    [Fact]
    public void ReleaseKeepsTheScreenPagesAndDeletesTheRest()
    {
        var surfaces = new GraphicsSurfaces(0x100, 0x400);
        var handle = surfaces.Create(0, 0, 3, 15);
        Assert.Equal(1, surfaces.Release(1));
        Assert.Equal(-5, surfaces.Release(-5));                           // a negative handle is answered as given
        Assert.Equal(-1, surfaces.Release((short)handle));
        Assert.False(surfaces.IsAllocated(handle));
        Assert.Equal((ushort)0x100, surfaces.ArenaNext);
    }

    [Fact]
    public void DeletingASurfaceSlidesTheLaterOnesDown()
    {
        var moves = new List<(ushort From, ushort To, ushort Size)>();
        var surfaces = new GraphicsSurfaces(0x100, 0x400, (from, to, size) => moves.Add((from, to, size)));
        var a = surfaces.Create(0, 0, 3, 15);    // 16 bytes = 1 paragraph at 0x100
        var b = surfaces.Create(0, 0, 7, 15);    // 32 bytes = 2 paragraphs at 0x101
        var c = surfaces.Create(0, 0, 3, 31);    // 32 bytes = 2 paragraphs at 0x103
        Assert.Equal(-1, surfaces.Release((short)a));
        Assert.Equal([((ushort)0x101, (ushort)0x100, (ushort)2), ((ushort)0x103, (ushort)0x102, (ushort)2)], moves);
        Assert.Equal((ushort)0x100, surfaces.Base(b));
        Assert.Equal((ushort)0x102, surfaces.Base(c));
        Assert.Equal((ushort)0x104, surfaces.ArenaNext);
    }
}
