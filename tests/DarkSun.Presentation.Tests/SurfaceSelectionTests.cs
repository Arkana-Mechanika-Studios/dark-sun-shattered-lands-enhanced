namespace DarkSun.Presentation.Tests;

/// <summary>Selecting a surface as the drawing target (sub_1DAFB exe 0x12EFB), worked out by hand from the symbolic assembly; the original has no captured case for it.</summary>
public sealed class SurfaceSelectionTests
{
    private static GraphicsSurfaces Table()
    {
        var surfaces = new GraphicsSurfaces(0x100, 0x2000);
        foreach (ushort page in new ushort[] { 0, 1 })
        {
            surfaces.SetLeft(page, 0);
            surfaces.SetTop(page, 0);
            surfaces.SetRight(page, 319);
            surfaces.SetBottom(page, 199);
        }
        return surfaces;
    }

    [Fact]
    public void ARootSurfaceIsItsOwnBackingSurfaceAndTheAnswerIsItsBase()
    {
        var surfaces = Table();
        var panel = surfaces.Create(6, 10, 19, 17);                      // from the group of x = 4 to the group of x = 16: 4 groups
        var answer = surfaces.Select(panel);
        Assert.Equal(surfaces.Base(panel), answer);
        var active = surfaces.Active;
        Assert.Equal((short)6, active.Left);
        Assert.Equal((short)19, active.Right);
        Assert.Equal(((ushort)4, (ushort)8), (active.Pitch, active.Height));      // (19 >> 2) - (6 >> 2) + 1 and 17 - 10 + 1
        Assert.Equal(active, surfaces.Backing);
    }

    [Fact]
    public void ASubSurfaceIsTheActiveSurfaceAndItsRootTheBackingOne()
    {
        var surfaces = Table();
        var area = surfaces.Create(0, 0, 99, 49);
        var outer = surfaces.CreateSub(area, 20, 10, 80, 40);
        var inner = surfaces.CreateSub(outer, 24, 12, 43, 20);
        var answer = surfaces.Select(inner);
        Assert.Equal(surfaces.Base(area), answer);                        // the chain of links ends in the allocated surface, whose base is the answer
        var (active, backing) = (surfaces.Active, surfaces.Backing);
        Assert.Equal(((short)24, (short)12, (short)43, (short)20), (active.Left, active.Top, active.Right, active.Bottom));
        Assert.Equal(((ushort)5, (ushort)9), (active.Pitch, active.Height));      // (43 >> 2) - (24 >> 2) + 1 = 10 - 6 + 1 and 20 - 12 + 1
        Assert.Equal((surfaces.Base(inner), surfaces.Paragraphs(inner)), (active.Base, active.Aux));
        Assert.Equal(((short)0, (short)0, (short)99, (short)49), (backing.Left, backing.Top, backing.Right, backing.Bottom));
        Assert.Equal(((ushort)25, (ushort)50), (backing.Pitch, backing.Height));
    }

    [Fact]
    public void ANegativeCornerCountsAsALargeUnsignedOneInThePitch()
    {
        var surfaces = Table();
        surfaces.SetLeft(1, -4);
        surfaces.Select(1);
        Assert.Equal(unchecked((ushort)((319 >> 2) - (0xFFFC >> 2) + 1)), surfaces.Active.Pitch);      // a 16-bit difference that wraps
    }

    [Fact]
    public void AHandlePastTheTableThrows()
    {
        Assert.Throws<IndexOutOfRangeException>(() => Table().Select(256));
    }
}
