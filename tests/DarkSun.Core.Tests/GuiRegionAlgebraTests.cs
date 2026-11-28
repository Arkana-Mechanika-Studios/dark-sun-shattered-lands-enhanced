using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>
/// The clip algebra (src/DarkSun.Core/Frontend/GuiRegion.Algebra.cs): sub_3D982, sub_3E5E5, sub_3DA48, sub_3E766, sub_3DADB, sub_3E69A and sub_3E7D7 from their
/// matched C. Expectations are worked out from the C; no original case captured them.
/// </summary>
public sealed class GuiRegionAlgebraTests
{
    private static GuiRegion Of(params GuiRectangle[] rectangles)
    {
        var region = new GuiRegion();
        foreach (var rectangle in rectangles)
        {
            region.Add(rectangle);
        }
        GuiRegionBounds.Recompute(region);
        return region;
    }

    private static GuiRectangle[] Rectangles(GuiRegion region) => [.. Enumerable.Range(0, region.Count).Select(i => region[i])];

    private static GuiRectangle R(int left, int top, int right, int bottom) => new(left, top, right, bottom);

    [Fact]
    public void ARegionMadeFromARectangleHoldsOnlyThatRectangleAndItsBounds()
    {
        var region = Of(R(0, 0, 1, 1), R(5, 5, 6, 6));
        Assert.Equal(1, region.SetToRectangle(R(10, 20, 30, 40)));
        Assert.Equal([R(10, 20, 30, 40)], Rectangles(region));
        Assert.Equal(R(10, 20, 30, 40), region.Bounds);
        Assert.True(GuiRectangles.IsZero(region[1]), "the other slots are cleared");
    }

    [Fact]
    public void TheOverlapOfTwoRegionsHoldsEveryPairThatOverlapsFirstRegionFirst()
    {
        var first = Of(R(0, 0, 10, 10), R(20, 0, 30, 10));
        var second = Of(R(5, 5, 25, 8), R(100, 100, 110, 110));
        var output = new GuiRegion();
        Assert.Equal(0, GuiRegion.Intersect(first, second, output));
        Assert.Equal([R(5, 5, 10, 8), R(20, 5, 25, 8)], Rectangles(output));
        Assert.Equal(R(5, 5, 25, 8), output.Bounds);
    }

    [Fact]
    public void TheSeventeenthOverlapFailsTheWholeOperation()
    {
        var first = Of(Enumerable.Range(0, 9).Select(i => R(i * 10, 0, i * 10 + 5, 10)).ToArray());
        var second = Of(Enumerable.Range(0, 2).Select(i => R(0, i * 5, 100, i * 5 + 2)).ToArray());
        var output = Of(R(1, 2, 3, 4));
        Assert.Equal(-1, GuiRegion.Intersect(first, second, output));        // 9 * 2 = 18 overlaps, and a region holds 16
        Assert.Equal([R(1, 2, 3, 4)], Rectangles(output));
    }

    [Fact]
    public void TheOutputMayBeOneOfTheInputs()
    {
        var first = Of(R(0, 0, 10, 10));
        var second = Of(R(5, 5, 20, 20));
        Assert.Equal(0, GuiRegion.Intersect(first, second, first));
        Assert.Equal([R(5, 5, 10, 10)], Rectangles(first));
    }

    [Fact]
    public void IntersectingWithARectangleKeepsTheOverlapsAndDropsTheRest()
    {
        var region = Of(R(0, 0, 10, 10), R(50, 50, 60, 60), R(5, 20, 8, 30));
        var output = new GuiRegion();
        Assert.Equal(0, GuiRegion.IntersectRectangle(region, R(4, 4, 55, 25), output));
        Assert.Equal([R(4, 4, 10, 10), R(5, 20, 8, 25)], Rectangles(output));
    }

    [Fact]
    public void TranslatingMovesEveryUsedRectangleAndRecomputesTheBounds()
    {
        var region = Of(R(0, 0, 10, 10), R(20, 5, 30, 15));
        var output = new GuiRegion();
        Assert.Equal(0, GuiRegion.Translate(region, 3, -2, output));
        Assert.Equal([R(3, -2, 13, 8), R(23, 3, 33, 13)], Rectangles(output));
        Assert.Equal(R(3, -2, 33, 13), output.Bounds);
        Assert.Equal([R(0, 0, 10, 10), R(20, 5, 30, 15)], Rectangles(region));
    }

    [Fact]
    public void TranslatingWrapsAt16Bits()
    {
        var region = Of(R(32760, 0, 32767, 1));
        var output = new GuiRegion();
        GuiRegion.Translate(region, 10, 0, output);
        Assert.Equal(R(-32766, 0, -32759, 1), output[0]);
    }

    // a 10 x 10 rectangle with a cut that touches it in each of the nine ways the original distinguishes
    public static TheoryData<string, GuiRectangle, GuiRectangle[]> Cuts() => new()
    {
        { "no overlap keeps it whole", R(20, 20, 30, 30), [R(0, 0, 9, 9)] },
        { "covering it removes it", R(-1, -1, 10, 10), [] },
        { "left and top shared, right shared: the part below", R(0, 0, 9, 3), [R(0, 4, 9, 9)] },
        { "left and top shared, bottom shared: the part right", R(0, 0, 3, 9), [R(4, 0, 9, 9)] },
        { "left and top shared only: the part right of the cut, then the part below", R(0, 0, 3, 3), [R(4, 0, 9, 3), R(0, 4, 9, 9)] },
        { "right and top shared, bottom shared: the part left", R(6, 0, 9, 9), [R(0, 0, 5, 9)] },
        { "right and top shared only: the part left of the cut, then the part below", R(6, 0, 9, 3), [R(0, 0, 5, 3), R(0, 4, 9, 9)] },
        { "right and bottom shared, left shared: the part above", R(0, 6, 9, 9), [R(0, 0, 9, 5)] },
        { "right and bottom shared only: the part above, then the part left of the cut", R(6, 6, 9, 9), [R(0, 0, 9, 5), R(0, 6, 5, 9)] },
        { "left and bottom shared only: the part above, then the part right of the cut", R(0, 6, 3, 9), [R(0, 0, 9, 5), R(4, 6, 9, 9)] },
        { "top shared, bottom shared: the parts left and right", R(4, 0, 5, 9), [R(0, 0, 3, 9), R(6, 0, 9, 9)] },
        { "top shared only: left, right, then below", R(4, 0, 5, 3), [R(0, 0, 3, 3), R(6, 0, 9, 3), R(0, 4, 9, 9)] },
        { "right shared, left shared: above and below", R(0, 4, 9, 5), [R(0, 0, 9, 3), R(0, 6, 9, 9)] },
        { "right shared only: above, left, below", R(6, 4, 9, 5), [R(0, 0, 9, 3), R(0, 4, 5, 5), R(0, 6, 9, 9)] },
        { "bottom shared only: above, left, right", R(4, 6, 5, 9), [R(0, 0, 9, 5), R(0, 6, 3, 9), R(6, 6, 9, 9)] },
        { "left shared only: above, right, below", R(0, 4, 3, 5), [R(0, 0, 9, 3), R(4, 4, 9, 5), R(0, 6, 9, 9)] },
        { "inside: above, left, right, below", R(4, 4, 5, 5), [R(0, 0, 9, 3), R(0, 4, 3, 5), R(6, 4, 9, 5), R(0, 6, 9, 9)] },
    };

    [Theory]
    [MemberData(nameof(Cuts))]
    public void ARectangleCutsTheWayTheOriginalSplitsIt(string case_, GuiRectangle cut, GuiRectangle[] expected)
    {
        _ = case_;
        var output = new GuiRegion();
        Assert.Equal(0, GuiRegion.SubtractRectangle(Of(R(0, 0, 9, 9)), cut, output));
        Assert.Equal(expected, Rectangles(output));
    }

    [Fact]
    public void AZeroRectangleCutsNothingAndCopiesTheRegion()
    {
        var region = Of(R(0, 0, 9, 9), R(20, 20, 30, 30));
        var output = new GuiRegion();
        Assert.Equal(0, GuiRegion.SubtractRectangle(region, default, output));
        Assert.Equal(Rectangles(region), Rectangles(output));
        Assert.Equal(region.Bounds, output.Bounds);
    }

    [Fact]
    public void OnlyTheRectanglesTheCutTouchesAreSplitAndTheOthersKeepTheirPlace()
    {
        var region = Of(R(0, 0, 9, 9), R(20, 0, 29, 9), R(40, 0, 49, 9));
        var output = new GuiRegion();
        GuiRegion.SubtractRectangle(region, R(25, -5, 100, 20), output);
        Assert.Equal([R(0, 0, 9, 9), R(20, 0, 24, 9)], Rectangles(output));
    }

    [Fact]
    public void ACutThatNeedsMoreThanSixteenRectanglesFailsAndLeavesTheOutput()
    {
        var full = new GuiRegion();
        for (var i = 0; i < GuiRegion.Capacity; i++)
        {
            full.Add(R(i * 20, 0, i * 20 + 9, 9));
        }
        var output = Of(R(1, 2, 3, 4));
        // a hole in the first rectangle makes four pieces, the fifteen others are kept: nineteen do not fit
        Assert.Equal(-1, GuiRegion.SubtractRectangle(full, R(4, 4, 5, 5), output));
        Assert.Equal([R(1, 2, 3, 4)], Rectangles(output));
    }

    [Fact]
    public void SubtractingARegionCutsItsRectanglesOutOneAfterTheOther()
    {
        var region = Of(R(0, 0, 9, 9));
        var cut = Of(R(0, 0, 3, 3), R(6, 6, 9, 9));
        var output = new GuiRegion();
        Assert.Equal(0, GuiRegion.SubtractRegion(region, cut, output));
        Assert.Equal([R(4, 0, 9, 3), R(0, 4, 9, 5), R(0, 6, 5, 9)], Rectangles(output));
    }

    [Fact]
    public void SubtractingAnEmptyRegionCopiesTheFirst()
    {
        var region = Of(R(0, 0, 9, 9));
        var output = Of(R(7, 7, 8, 8));
        Assert.Equal(0, GuiRegion.SubtractRegion(region, new GuiRegion(), output));
        Assert.Equal([R(0, 0, 9, 9)], Rectangles(output));
        var zeros = Of(default, default);
        GuiRegion.SubtractRegion(region, zeros, output);
        Assert.Equal([R(0, 0, 9, 9)], Rectangles(output));
    }

    [Fact]
    public void AUnionCutsTheRectangleOutFirstAndAppendsItWhole()
    {
        var region = Of(R(0, 0, 9, 9));
        var output = new GuiRegion();
        Assert.Equal(0, GuiRegion.UnionRectangle(region, R(4, 4, 15, 5), output));
        Assert.Equal([R(0, 0, 9, 3), R(0, 4, 3, 5), R(0, 6, 9, 9), R(4, 4, 15, 5)], Rectangles(output));
        Assert.Equal(R(0, 0, 15, 9), output.Bounds);
    }

    [Fact]
    public void AUnionWithAZeroRectangleCopiesTheRegion()
    {
        var region = Of(R(0, 0, 9, 9));
        var output = new GuiRegion();
        Assert.Equal(0, GuiRegion.UnionRectangle(region, default, output));
        Assert.Equal([R(0, 0, 9, 9)], Rectangles(output));
    }

    [Fact]
    public void AUnionIntoAFullRegionFailsOnTheAppend()
    {
        var full = new GuiRegion();
        for (var i = 0; i < GuiRegion.Capacity; i++)
        {
            full.Add(R(i * 10, 0, i * 10 + 5, 5));
        }
        var output = new GuiRegion();
        Assert.Equal(-1, GuiRegion.UnionRectangle(full, R(500, 0, 510, 5), output));
        Assert.Equal(0, output.Count);
    }

    [Fact]
    public void TheOutputMayBeTheInputRegionForEveryOperation()
    {
        var region = Of(R(0, 0, 9, 9));
        GuiRegion.UnionRectangle(region, R(20, 20, 25, 25), region);
        Assert.Equal([R(0, 0, 9, 9), R(20, 20, 25, 25)], Rectangles(region));
        GuiRegion.SubtractRectangle(region, R(0, 0, 9, 9), region);
        Assert.Equal([R(20, 20, 25, 25)], Rectangles(region));
        GuiRegion.Translate(region, 1, 1, region);
        Assert.Equal([R(21, 21, 26, 26)], Rectangles(region));
    }
}
