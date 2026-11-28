using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The rectangle tests and the clip region record (src/DarkSun.Core/Frontend/GuiGeometry.cs, GuiRegion.cs): the behaviour of the matched C and the asm where the original has no case.</summary>
public sealed class GuiGeometryTests
{
    [Fact]
    public void AZeroRectangleHasAllFourWordsZero()
    {
        Assert.True(GuiRectangles.IsZero(new GuiRectangle(0, 0, 0, 0)));
        Assert.False(GuiRectangles.IsZero(new GuiRectangle(1, 0, 0, 0)));
        Assert.False(GuiRectangles.IsZero(new GuiRectangle(0, 1, 0, 0)));
        Assert.False(GuiRectangles.IsZero(new GuiRectangle(0, 0, 1, 0)));
        Assert.False(GuiRectangles.IsZero(new GuiRectangle(0, 0, 0, 1)));
        Assert.True(GuiRectangles.IsZero(new GuiRectangle(0x10000, 0, 0, 0)));   // only the low 16 bits are words
    }

    [Fact]
    public void EqualRectanglesAgreeOnEveryWord()
    {
        var a = new GuiRectangle(1, 2, 3, 4);
        Assert.True(GuiRectangles.AreEqual(a, new GuiRectangle(1, 2, 3, 4)));
        Assert.False(GuiRectangles.AreEqual(a, new GuiRectangle(9, 2, 3, 4)));
        Assert.False(GuiRectangles.AreEqual(a, new GuiRectangle(1, 9, 3, 4)));
        Assert.False(GuiRectangles.AreEqual(a, new GuiRectangle(1, 2, 9, 4)));
        Assert.False(GuiRectangles.AreEqual(a, new GuiRectangle(1, 2, 3, 9)));
    }

    [Fact]
    public void APointIsInsideWithAllFourEdgesIncluded()
    {
        var r = new GuiRectangle(10, 20, 30, 40);
        Assert.True(GuiRectangles.Contains(r, 10, 20));
        Assert.True(GuiRectangles.Contains(r, 30, 40));
        Assert.True(GuiRectangles.Contains(r, 20, 30));
        Assert.False(GuiRectangles.Contains(r, 9, 30));
        Assert.False(GuiRectangles.Contains(r, 31, 30));
        Assert.False(GuiRectangles.Contains(r, 20, 19));
        Assert.False(GuiRectangles.Contains(r, 20, 41));
        Assert.False(GuiRectangles.Contains(new GuiRectangle(30, 20, 10, 40), 20, 30));   // a reversed rectangle holds nothing
    }

    [Fact]
    public void OverlapOfNormalRectanglesIsTheUsualIntersection()
    {
        // every pair of ranges inside 0..4: the asm's three cases are exactly "the ranges intersect" when low <= high
        for (var l1 = 0; l1 < 5; l1++)
        {
            for (var r1 = l1; r1 < 5; r1++)
            {
                for (var l2 = 0; l2 < 5; l2++)
                {
                    for (var r2 = l2; r2 < 5; r2++)
                    {
                        var expected = l2 <= r1 && l1 <= r2;
                        var actual = GuiRectangles.Overlaps(new GuiRectangle(l1, 0, r1, 3), new GuiRectangle(l2, 1, r2, 2));
                        Assert.Equal(expected, actual);
                    }
                }
            }
        }
    }

    [Fact]
    public void OverlapNeedsBothAxes()
    {
        var a = new GuiRectangle(0, 0, 10, 10);
        Assert.True(GuiRectangles.Overlaps(a, new GuiRectangle(10, 10, 20, 20)));    // a shared corner counts
        Assert.False(GuiRectangles.Overlaps(a, new GuiRectangle(11, 0, 20, 10)));
        Assert.False(GuiRectangles.Overlaps(a, new GuiRectangle(0, 11, 10, 20)));
        Assert.True(GuiRectangles.Overlaps(a, new GuiRectangle(-5, -5, 15, 15)));    // the second surrounds the first
        Assert.True(GuiRectangles.Overlaps(new GuiRectangle(-5, -5, 15, 15), a));    // the first surrounds the second
    }

    [Fact]
    public void OverlapDoesNotSwapAReversedRange()
    {
        // second x range 8..2 (reversed): its low end 8 is inside 0..10, so the x axis passes whatever the high end says
        Assert.True(GuiRectangles.Overlaps(new GuiRectangle(0, 0, 10, 10), new GuiRectangle(8, 0, 2, 10)));
        // first x range 10..0: the second's ends 12 and 20 are not inside it and 12 <= 10 is false
        Assert.False(GuiRectangles.Overlaps(new GuiRectangle(10, 0, 0, 10), new GuiRectangle(12, 0, 20, 10)));
    }

    [Fact]
    public void ARegionAppendsUpToSixteenRectangles()
    {
        var region = new GuiRegion();
        for (var i = 0; i < GuiRegion.Capacity; i++)
        {
            Assert.Equal(0, region.Add(new GuiRectangle(i, i, i + 1, i + 1)));
            Assert.Equal(i + 1, region.Count);
        }
        Assert.Equal(-1, region.Add(new GuiRectangle(99, 99, 99, 99)));
        Assert.Equal(16, region.Count);
        Assert.Equal(new GuiRectangle(15, 15, 16, 16), region[15]);
    }

    [Fact]
    public void ACopyTakesTheCountTheBoundsAndEverySlot()
    {
        var source = new GuiRegion { Bounds = new GuiRectangle(1, 2, 3, 4) };
        source.Add(new GuiRectangle(5, 6, 7, 8));
        source.Add(new GuiRectangle(9, 10, 11, 12));
        var destination = new GuiRegion();
        for (var i = 0; i < 5; i++)
        {
            destination.Add(new GuiRectangle(100 + i, 0, 0, 0));
        }
        Assert.Equal(0, GuiRegion.Copy(source, destination));
        Assert.Equal(2, destination.Count);
        Assert.Equal(source.Bounds, destination.Bounds);
        Assert.Equal(new GuiRectangle(5, 6, 7, 8), destination[0]);
        Assert.Equal(new GuiRectangle(9, 10, 11, 12), destination[1]);
        Assert.Equal(default, destination[2]);   // a slot above the count is copied too: the source's, which was never written
    }

    [Fact]
    public void ACopyWithAMissingRegionDoesNothingAndAnswersZero()
    {
        var region = new GuiRegion();
        region.Add(new GuiRectangle(1, 1, 1, 1));
        Assert.Equal(0, GuiRegion.Copy(null, region));
        Assert.Equal(0, GuiRegion.Copy(region, null));
        Assert.Equal(0, GuiRegion.Copy(null, null));
        Assert.Equal(1, region.Count);
    }
}
