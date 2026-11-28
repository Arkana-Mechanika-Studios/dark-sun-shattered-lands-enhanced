using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The region queries and the rectangle copy (src/DarkSun.Core/Frontend/GuiRegion.cs, GuiGeometry.cs): sub_3E510, sub_3E553, sub_3E747 and gfx_copy_rect from their C.</summary>
public sealed class GuiRegionQueryTests
{
    private static GuiRegion Of(params GuiRectangle[] rectangles)
    {
        var region = new GuiRegion();
        foreach (var rectangle in rectangles)
        {
            region.Add(rectangle);
        }
        return region;
    }

    [Fact]
    public void ARegionWithoutRectanglesIsEmptyAndContainsNothing()
    {
        var region = new GuiRegion();
        Assert.True(region.IsEmpty());
        Assert.False(region.Contains(0, 0));
    }

    [Fact]
    public void ARegionOfZeroRectanglesIsEmpty()
    {
        Assert.True(Of(new GuiRectangle(0, 0, 0, 0), new GuiRectangle(0, 0, 0, 0)).IsEmpty());
    }

    [Fact]
    public void OneNonZeroRectangleMakesItNonEmpty()
    {
        Assert.False(Of(new GuiRectangle(0, 0, 0, 0), new GuiRectangle(0, 0, 0, 1)).IsEmpty());
    }

    [Fact]
    public void ARectangleWithNoAreaButNonzeroWordsIsNotEmpty()
    {
        // the test is gfx_rect_is_zero, not an area test: a reversed rectangle counts
        Assert.False(Of(new GuiRectangle(5, 5, 1, 1)).IsEmpty());
    }

    [Fact]
    public void APointInAnyRectangleIsInTheRegion()
    {
        var region = Of(new GuiRectangle(0, 0, 9, 9), new GuiRectangle(20, 20, 29, 29));
        Assert.True(region.Contains(5, 5));
        Assert.True(region.Contains(29, 20));
        Assert.True(region.Contains(0, 9));
        Assert.False(region.Contains(15, 15));
        Assert.False(region.Contains(30, 30));
    }

    [Fact]
    public void ThePointTestIsSignedSixteenBit()
    {
        var region = Of(new GuiRectangle(-5, -5, 5, 5));
        Assert.True(region.Contains(-1, -1));
        Assert.True(region.Contains(0x10000 - 1, 0));       // 0xFFFF is -1 as a word
        Assert.False(region.Contains(-6, 0));
    }

    [Fact]
    public void TheCopyWrapperCopiesTheWholeRecord()
    {
        var source = Of(new GuiRectangle(1, 2, 3, 4));
        source.Bounds = new GuiRectangle(9, 9, 9, 9);
        var destination = new GuiRegion();
        GuiRegion.CopyRegion(source, destination);
        Assert.Equal(1, destination.Count);
        Assert.Equal(new GuiRectangle(1, 2, 3, 4), destination[0]);
        Assert.Equal(source.Bounds, destination.Bounds);
        GuiRegion.CopyRegion(null, destination);               // nothing happens
        Assert.Equal(1, destination.Count);
    }

    [Fact]
    public void ARectangleCopyGivesTheSameFourWords()
    {
        var source = new GuiRectangle(1, -2, 3, -4);
        GuiRectangles.Copy(source, out var destination);
        Assert.Equal(source, destination);
    }
}
