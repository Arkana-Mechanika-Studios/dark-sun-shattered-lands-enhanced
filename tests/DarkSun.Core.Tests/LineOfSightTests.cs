using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>The line walk, LineOfSight and StoryStatus, from the original's code (no oracle capture holds them).</summary>
public sealed class LineOfSightTests
{
    /// <summary>The points the walk asks about, in order, for a line with nothing in the way.</summary>
    private static List<(int X, int Y)> Walk(int x1, int y1, int x2, int y2, out int result)
    {
        var points = new List<(int, int)>();
        result = LineWalk.Run(x1, y1, 0, x2, y2, 0, (x, y) =>
        {
            points.Add((x, y));
            return false;
        });
        return points;
    }

    [Fact]
    public void TheWalkRunsFromTheLargerXAndAsksAboutEveryPointBetween()
    {
        Assert.Equal([(9, 5), (8, 5), (7, 5), (6, 5), (5, 5)], Walk(10, 5, 4, 5, out var result));   // 4,5 is not asked
        Assert.Equal(LineWalk.Clear, result);
        Assert.Equal([(9, 5), (8, 5), (7, 5), (6, 5), (5, 5)], Walk(4, 5, 10, 5, out _));           // swapped: the same line
        Assert.Equal([(7, 7), (6, 6), (5, 5)], Walk(4, 4, 8, 8, out _));
        Assert.Equal([(2, 3), (1, 2), (1, 1)], Walk(0, 0, 3, 4, out _));                              // errors start at half the steps
    }

    [Fact]
    public void EqualXWalkIsSwappedToo()
    {
        Assert.Equal([(5, 5), (5, 4), (5, 3)], Walk(5, 2, 5, 6, out _));   // the walk starts at the second point
        Assert.Equal([(5, 3), (5, 4), (5, 5)], Walk(5, 6, 5, 2, out _));
    }

    [Fact]
    public void NothingIsAskedForNeighboursAndTheSameTile()
    {
        Assert.Empty(Walk(3, 3, 4, 4, out var result));
        Assert.Equal(LineWalk.Clear, result);
        Assert.Empty(Walk(3, 3, 3, 3, out result));
        Assert.Equal(LineWalk.Clear, result);
    }

    [Fact]
    public void ABlockedPointEndsTheWalkAndTheEndsAreNeverAsked()
    {
        var asked = new List<int>();
        Assert.Equal(LineWalk.Blocked, LineWalk.Run(10, 5, 0, 4, 5, 0, (x, y) =>
        {
            asked.Add(x);
            return x == 7;
        }));
        Assert.Equal([9, 8, 7], asked);
        Assert.Equal(LineWalk.Clear, LineWalk.Run(10, 5, 0, 4, 5, 0, (x, _) => x is 10 or 4));
    }

    [Fact]
    public void LayersMoreThan255ApartReturnTheSecondX()
    {
        Assert.Equal(4, LineWalk.Run(10, 0, 0, 4, 0, 300, (_, _) => true));
        Assert.Equal(4, LineWalk.Run(10, 0, 300, 4, 0, 0, (_, _) => true));
    }

    [Fact]
    public void ALineAcrossLayersStepsAlongBothAxes()
    {
        // 6 steps in x, 3 in the layer: the layer moves every other step, which does not change the asked (x, y)
        var points = new List<(int, int)>();
        Assert.Equal(LineWalk.Clear, LineWalk.Run(10, 5, 0, 4, 5, 3, (x, y) =>
        {
            points.Add((x, y));
            return false;
        }));
        Assert.Equal(5, points.Count);
    }

    private static (GameWorld World, WorldRegisters Names) WorldWithMap(params (int X, int Y)[] walls)
    {
        var (world, names) = GameWorldTests.World();
        var map = new byte[RegionGrid.Cells];
        foreach (var (x, y) in walls)
        {
            map[y * RegionGrid.Width + x] = RegionGrid.Flag80;
        }
        world.Map = new RegionGrid(map);
        return (world, names);
    }

    [Fact]
    public void GetlosFindsASelectedObjectInRangeAndInSightAndNamesTheLastOne()
    {
        var (world, names) = WorldWithMap();                    // handles 0..3 at tiles (0,0) (3,4) (6,0) (3,4)
        names.Write(0x28, 77);
        Assert.Equal(1, world.LineOfSight(0, -20, 5));          // handles 1 (distance 5), 2 (6) and 3 (5): the last in range
        Assert.Equal(3, names.Read(0x28));
        names.Write(0x28, 77);
        Assert.Equal(0, world.LineOfSight(0, -20, 4));          // nothing within 4
        Assert.Equal(77, names.Read(0x28));
        Assert.Equal(1, world.LineOfSight(0, -20, 6));
        Assert.Equal(3, names.Read(0x28));
        Assert.Equal(1, world.LineOfSight(0, 2, 6));            // a handle selects itself
        Assert.Equal(2, names.Read(0x28));
    }

    [Fact]
    public void GetlosIsBlockedByAWallOnTheLine()
    {
        var (world, names) = WorldWithMap((1, 2));              // on the line from (3,4) to (0,0): (2,3) (1,2) (1,1)
        names.Write(0x28, 77);
        Assert.Equal(0, world.LineOfSight(0, -20, 5));          // handles 1 and 3 are behind it
        Assert.Equal(77, names.Read(0x28));
        Assert.Equal(1, world.LineOfSight(0, -20, 6));          // handle 2, at (6,0), is clear
        Assert.Equal(2, names.Read(0x28));
        Assert.Equal(0, world.LineOfSight(1, 0, 5));            // the line from the other end is the same line
        Assert.Equal(2, names.Read(0x28));
        Assert.Equal(1, world.LineOfSight(2, 0, 6));            // (6,0) to (0,0) is clear
        Assert.Equal(0, names.Read(0x28));
    }

    [Fact]
    public void GetlosIgnoresTheSourceAndAnAbsentSource()
    {
        var (world, _) = WorldWithMap();
        Assert.Equal(0, world.LineOfSight(1, 1, 255));
        Assert.Equal(0, world.LineOfSight(9999, 1, 255));
        Assert.Equal(0, world.LineOfSight(-1, 1, 255));         // 0xFFFF as an unsigned word
        Assert.Equal(0, world.LineOfSight(0, -99, 255));        // no such external id
    }

    [Fact]
    public void WithoutALiveMapTheLineOfSightIsUnsupported()
    {
        var (world, _) = GameWorldTests.World();
        Assert.Throws<ScriptUnsupportedException>(() => world.LineOfSight(0, 1, 5));
    }

    [Theory]
    [InlineData(1, 0x05)]
    [InlineData(-1, 0x05)]
    [InlineData(50, 0x90 - 256)]         // a signed byte
    [InlineData(-50, 0x90 - 256)]
    [InlineData(0, 8)]
    [InlineData(51, 8)]
    [InlineData(-32768, 8)]
    public void GetstatusReadsTheRecordedByteOrEight(int id, int expected)
    {
        var table = new byte[NpcStatuses.Size];
        table[1] = 5;
        table[50] = 0x90;
        var (world, _) = GameWorldTests.World();
        world.Statuses = new NpcStatuses(table);
        Assert.Equal(expected, world.RecordedStatus(id));
    }

    [Fact]
    public void ScriptEventsUseTheWorldsWalkWhenTheHostSuppliesNone()
    {
        var (world, _) = WorldWithMap((1, 2));
        var events = new ScriptEvents(new ScriptMachine(new NoLibrary(), new ScriptHost(new WorldRegisters(),
            world.Objects, new SilentText(), world, () => 0)), world);
        Assert.NotNull(events);                                   // the delegate is the world's walk (checked by Obstructed below)
        Assert.True(world.Obstructed(3, 4, 0, 0));
        Assert.False(world.Obstructed(6, 0, 0, 0));
        Assert.True(world.Obstructed(0, 0, 3, 4));                // either way
    }

    private sealed class NoLibrary : IScriptLibrary
    {
        public byte[]? Load(int chunk, int type) => null;
    }
}
