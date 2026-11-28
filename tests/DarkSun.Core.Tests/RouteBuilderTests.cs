using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The route builder. The routes were produced by the original's code (sub_193A3 run on the maps below in the port runtime's x86
/// interpreter); the C# agrees with it on thousands of random maps, and these are the shapes worth keeping: open ground, a wall, a
/// pocket and a closed room (no way), and a wide walker.
/// </summary>
public sealed class RouteBuilderTests
{
    private static (int Result, string Route) Plan(int fromX, int fromY, int toX, int toY, (int X, int Y)[] walls, int half = 0, int depth = 0)
    {
        var cells = new byte[RegionGrid.Cells];
        foreach (var (x, y) in walls)
        {
            cells[y * RegionGrid.Width + x] |= RegionGrid.Flag40;
        }
        var grid = new RegionGrid(cells);
        var frame = new RouteFrame();
        var builder = new RouteBuilder(frame, () => grid) { Attempts = 1 };
        builder.SetFootprint(half, depth);
        var result = builder.Build(fromX, fromY, toX, toY, RouteFrame.PlanCapacity, 1, RouteFrame.RouteCapacity, 0);
        var route = new List<string>();
        for (var node = 0; node < RouteFrame.RouteCapacity && frame.Route(node, 2) != -1; node++)
        {
            route.Add($"({frame.Route(node, 0)},{frame.Route(node, 1)})");
        }
        return (result, string.Join(" ", route));
    }

    [Fact]
    public void OpenGroundIsTheStraightLineWithTheDiagonalFirst()
    {
        Assert.Equal((0, "(5,5) (6,6) (7,7) (8,8) (9,8)"), Plan(5, 5, 9, 8, []));
    }

    [Fact]
    public void AWallIsWalkedRoundOnTheSideThatReachesTheRouteFirst()
    {
        (int, int)[] wall = [.. Enumerable.Range(3, 5).Select(y => (10, y))];
        Assert.Equal((0, "(5,5) (6,5) (7,5) (8,5) (9,5) (9,4) (9,3) (9,2) (10,2) (11,2) (11,3) (11,4) (11,5) (12,5) (13,5) (14,5) (15,5)"),
            Plan(5, 5, 15, 5, wall));
    }

    [Fact]
    public void AWiderWalkerGivesTheWallMoreRoom()
    {
        (int, int)[] wall = [.. Enumerable.Range(3, 5).Select(y => (10, y))];
        Assert.Equal((0, "(5,5) (6,5) (7,5) (8,5) (8,4) (8,3) (8,2) (9,2) (10,2) (11,2) (12,2) (12,3) (12,4) (12,5) (13,5) (14,5) (15,5)"),
            Plan(5, 5, 15, 5, wall, half: 1));
    }

    [Fact]
    public void ADestinationBehindAClosedWallHasNoRoute()
    {
        (int, int)[] pocket = [(8, 4), (8, 5), (8, 6), (9, 4), (9, 6), (10, 4), (10, 5), (10, 6)];
        (int, int)[] room = [.. Enumerable.Range(3, 5).SelectMany(i => new[] { (9, i), (11, i) }), (10, 3), (10, 7)];
        Assert.Equal(-1, Plan(5, 5, 10, 5, pocket).Result);
        Assert.Equal(-1, Plan(5, 5, 10, 5, room).Result);
    }

    [Fact]
    public void DirectionsAreEightWayOrFourWay()
    {
        var builder = new RouteBuilder(new RouteFrame(), () => null);
        Assert.Equal(new short[] { 0, 1, 2, 3, 4, 5, 6, 7 },
            new[] { (0, -3), (3, -3), (3, 0), (3, 3), (0, 3), (-3, 3), (-3, 0), (-3, -3) }.Select(d => builder.Direction(0, 0, d.Item1, d.Item2)).ToArray());
        Assert.Equal(0, builder.Direction(5, 5, 5, 5));                     // no delta: the table's first answer
        builder.Diagonal = 0;
        Assert.Equal(new short[] { 2, 4, 6, 0 }, new[] { (5, 1), (1, 5), (-5, 1), (1, -5) }.Select(d => builder.Direction(0, 0, d.Item1, d.Item2)).ToArray());
    }

    [Fact]
    public void ARouteIsShortenedToTheFurthestCellInALine()
    {
        var frame = new RouteFrame();
        var builder = new RouteBuilder(frame, () => new RegionGrid(new byte[RegionGrid.Cells]));
        Assert.Equal(0, builder.Build(5, 5, 9, 8, RouteFrame.PlanCapacity, 1, RouteFrame.RouteCapacity, 0));
        var reached = builder.Shorten(5, 5);
        builder.Orient();
        Assert.Equal(4, reached);                                           // the whole route is a line
        Assert.Equal(new short[] { 3, 3, 3, 2, 8 }, Enumerable.Range(0, 5).Select(node => frame.Output(node, 2)).ToArray());
    }
}
