namespace DarkSun.Presentation.Tests;

/// <summary>Sub-surface creation (sub_1C02D exe 0x1142D), worked out by hand from the symbolic assembly; the original has no captured case for it.</summary>
public sealed class SubSurfaceTests
{
    /// <summary>A table whose slot 1 is the 320 x 200 page and slot 2 a 64 x 32 surface at (100, 50).</summary>
    private static (GraphicsSurfaces Surfaces, ushort Page, ushort Panel) Table()
    {
        var surfaces = new GraphicsSurfaces(0x100, 0x1000);
        surfaces.SetLeft(1, 0);
        surfaces.SetTop(1, 0);
        surfaces.SetRight(1, 319);
        surfaces.SetBottom(1, 199);
        var panel = surfaces.Create(100, 50, 163, 81);
        return (surfaces, 1, panel);
    }

    [Fact]
    public void ASubSurfaceTakesTheFirstFreeSlotLinksToTheRootAndSharesItsStorage()
    {
        var (surfaces, page, panel) = Table();
        var arena = surfaces.ArenaNext;
        var sub = surfaces.CreateSub(page, 10, 10, 38, 26);
        Assert.Equal((ushort)3, sub);
        Assert.Equal((short)10, surfaces.Left(sub));
        Assert.Equal((short)26, surfaces.Bottom(sub));
        Assert.True(surfaces.IsAllocated(sub));
        Assert.Equal((ushort)0, surfaces.Paragraphs(sub));           // nothing from the arena
        Assert.Equal(arena, surfaces.ArenaNext);
        Assert.Equal((ushort)(page * 2), surfaces.Base(sub));         // the link is the root's byte offset in the word tables
        Assert.Equal(page, surfaces.Root(sub));
        Assert.Equal(panel, surfaces.Root(panel));
    }

    [Fact]
    public void ASubSurfaceOfASubSurfaceLinksToTheSameRootButIsCheckedAgainstItsImmediateParent()
    {
        var (surfaces, page, _) = Table();
        var outer = surfaces.CreateSub(page, 20, 20, 120, 120);
        var inner = surfaces.CreateSub(outer, 30, 30, 60, 60);
        Assert.Equal((ushort)(page * 2), surfaces.Base(inner));
        Assert.Equal(page, surfaces.Root(inner));
        // inside the page but outside the immediate parent: refused
        Assert.Equal((ushort)0xFFFF, surfaces.CreateSub(outer, 10, 30, 60, 60));
        Assert.Equal((ushort)0xFFFF, surfaces.CreateSub(outer, 30, 30, 130, 60));
    }

    [Theory]
    [InlineData(-1, 0, 100, 100)]
    [InlineData(0, -1, 100, 100)]
    [InlineData(0, 0, 320, 100)]
    [InlineData(0, 0, 100, 200)]
    public void ACornerOutsideTheParentRefusesTheRectangleAndLeavesTheSlotFree(int left, int top, int right, int bottom)
    {
        var (surfaces, page, _) = Table();
        Assert.Equal((ushort)0xFFFF, surfaces.CreateSub(page, (short)left, (short)top, (short)right, (short)bottom));
        Assert.False(surfaces.IsAllocated(3));
        // the slot is still the first free one
        Assert.Equal((ushort)3, surfaces.CreateSub(page, 0, 0, 10, 10));
    }

    [Fact]
    public void ARefusedRectangleLeavesTheCornersThatPassedInTheFreeSlot()
    {
        var (surfaces, page, _) = Table();
        Assert.Equal((ushort)0xFFFF, surfaces.CreateSub(page, 5, 6, 400, 7));       // left and top pass, right does not
        Assert.Equal(((short)5, (short)6), (surfaces.Left(3), surfaces.Top(3)));
        Assert.Equal(((short)0, (short)0), (surfaces.Right(3), surfaces.Bottom(3)));
    }

    [Fact]
    public void ReversedCornersAreNotRefusedAndNoFreeSlotAnswersFFFF()
    {
        var (surfaces, page, _) = Table();
        Assert.Equal((ushort)3, surfaces.CreateSub(page, 50, 50, 10, 10));            // right < left, bottom < top: nothing checks the order
        for (var k = 0; k < 252; k++)
        {
            Assert.NotEqual((ushort)0xFFFF, surfaces.CreateSub(page, 0, 0, 1, 1));
        }
        Assert.Equal((ushort)0xFFFF, surfaces.CreateSub(page, 0, 0, 1, 1));           // all 256 slots are taken
    }

    [Fact]
    public void ReleasingASubSurfaceFreesItsSlotWithoutTouchingTheArena()
    {
        var (surfaces, page, panel) = Table();
        var arena = surfaces.ArenaNext;
        var sub = surfaces.CreateSub(page, 10, 10, 20, 20);
        var after = surfaces.CreateSub(page, 30, 30, 40, 40);
        Assert.Equal(-1, surfaces.Release((short)sub));
        Assert.False(surfaces.IsAllocated(sub));
        Assert.True(surfaces.IsAllocated(after));
        Assert.True(surfaces.IsAllocated(panel));
        Assert.Equal(arena, surfaces.ArenaNext);
        Assert.Equal(sub, surfaces.CreateSub(page, 0, 0, 5, 5));                      // the freed slot is the first free one again
    }
}
