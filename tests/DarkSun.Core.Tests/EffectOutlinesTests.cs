using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The effect marker geometry: sub_6A5FE exe 0x6080E, sub_6A19F exe 0x603AF, sub_6A210 exe 0x60420 and sub_69F0D exe 0x6011D, worked out by hand from the matched C and the
/// symbolic assembly; the original has no captured case for them.
/// </summary>
public sealed class EffectOutlinesTests
{
    private static GameWorld World()
    {
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var store = new ObjectStore(new ObjectLayout(Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray(),
            new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]), catalog, [null, new byte[58], null, new byte[71], null]);
        return new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(8),
            new LoggedScriptWorld(_ => { }));
    }

    // an exact turn for multiples of a quarter: up becomes right, right becomes down (clockwise on the screen, as the angle table runs)
    private static void QuarterTurn(short centreX, short centreY, ref short x, ref short y, int turn)
    {
        var (dx, dy) = ((short)(x - centreX), (short)(y - centreY));
        (dx, dy) = ((turn & 0xFF) / 0x40) switch
        {
            0 => (dx, dy),
            1 => ((short)-dy, dx),
            2 => ((short)-dx, (short)-dy),
            _ => (dy, (short)-dx),
        };
        (x, y) = ((short)(centreX + dx), (short)(centreY + dy));
    }

    // the power engine's turn (PowerEngine.RotatePoint), for the cases that stay exact
    private static PointRotation RealTurn(GameWorld world) => (short cx, short cy, ref short px, ref short py, int turn) =>
    {
        px = (short)(px - cx);
        py = (short)(py - cy);
        var angle = world.Areas.Angle(0, 0, px, py);
        var distance = (short)world.Areas.PixelDistance(0, 0, px, py);
        var entry = world.Areas.AngleTable[(angle + turn) & 0xFF];
        px = (short)((long)entry.X * distance >> 8);
        py = (short)((long)entry.Y * distance >> 8);
        px = (short)(px + cx);
        py = (short)(py + cy);
    };

    private static EffectOutlines Outlines(PointRotation? rotate = null, Func<int, int, int>? random = null) =>
        new(World(), rotate ?? QuarterTurn, random ?? ((low, _) => low));

    private static string Cells(ReadOnlySpan<OutlinePoint> points, int count)
    {
        var cells = new List<string>();
        for (var k = 0; k < count; k++)
        {
            cells.Add($"{points[k].X},{points[k].Y}");
        }
        return string.Join(" ", cells);
    }

    [Fact]
    public void RotatePointsTurnsTheFirstCountPointsFromTheLastToTheFirst()
    {
        var calls = new List<(short Cx, short Cy, short X, short Y, int Turn)>();
        var outlines = Outlines((short cx, short cy, ref short x, ref short y, int turn) =>
        {
            calls.Add((cx, cy, x, y, turn));
            x++;
            y--;
        });
        OutlinePoint[] points = [new(1, 2), new(3, 4), new(5, 6), new(7, 8)];
        outlines.RotatePoints(9, -9, points, 0x30, 3);
        Assert.Equal([((short)9, (short)-9, (short)5, (short)6, 0x30), ((short)9, (short)-9, (short)3, (short)4, 0x30), ((short)9, (short)-9, (short)1, (short)2, 0x30)], calls);
        Assert.Equal("2,1 4,3 6,5 7,8", Cells(points, 4));                       // the fourth point is not touched
    }

    [Fact]
    public void RotatePointsWithACountOfZeroTurnsNothingAndANegativeCountRunsOffTheList()
    {
        var outlines = Outlines();
        OutlinePoint[] points = [new(1, 2)];
        outlines.RotatePoints(0, 0, points, 0x40, 0);
        Assert.Equal("1,2", Cells(points, 1));
        Assert.Throws<IndexOutOfRangeException>(() => outlines.RotatePoints(0, 0, points, 0x40, -1));
    }

    [Fact]
    public void AnEdgeRunsDownFromThePivotAtTheSpacingWhileItIsAboveMinusTheLength()
    {
        var outlines = Outlines((short cx, short cy, ref short x, ref short y, int turn) => { });
        var points = new OutlinePoint[10];
        // length 10, spacing 3: y = 0, -3, -6, -9 (the next, -12, is past minus the length); the offsets are added
        var count = outlines.EdgePoints(0, 10, 5, 100, 200, 3, points);
        Assert.Equal(4, count);
        Assert.Equal("100,200 100,197 100,194 100,191", Cells(points, count));
    }

    [Fact]
    public void AnEdgeStopsWhenTheListIsFullAndMakesNothingForAZeroOrNegativeLength()
    {
        var outlines = Outlines((short cx, short cy, ref short x, ref short y, int turn) => { });
        var points = new OutlinePoint[10];
        Assert.Equal(2, outlines.EdgePoints(0, 100, 0, 0, 0, 1, points.AsSpan(0, 2)));
        Assert.Equal(0, outlines.EdgePoints(0, 0, 0, 0, 0, 1, points));
        Assert.Equal(0, outlines.EdgePoints(0, -5, 0, 0, 0, 1, points));
        Assert.Equal(0, outlines.EdgePoints(0, 5, 0, 0, 0, 1, []));
    }

    [Fact]
    public void AnEdgeTurnsEachPointAboutThePivotBeforeTheOffsetsAreAdded()
    {
        var turned = new List<(short Cx, short Cy, short X, short Y, int Turn)>();
        var outlines = Outlines((short cx, short cy, ref short x, ref short y, int turn) => turned.Add((cx, cy, x, y, turn)));
        outlines.EdgePoints(0x80, 4, -7, 0, 0, 2, new OutlinePoint[4]);
        Assert.Equal([((short)0, (short)-7, (short)0, (short)0, 0x80), ((short)0, (short)-7, (short)0, (short)-2, 0x80)], turned);
    }

    [Fact]
    public void AnEdgeWithTheRealTurnWalksTheTopOfARectangleToTheRight()
    {
        var world = World();
        var outlines = new EffectOutlines(world, RealTurn(world), (low, _) => low);
        var points = new OutlinePoint[8];
        // a quarter turn (0x40) takes "up" to "right": the points (0, 0), (0, -2), (0, -4), (0, -6) become (2k, 0), then the offsets (-4, -3) are added
        var count = outlines.EdgePoints(0x40, 8, 0, -4, -3, 2, points);
        Assert.Equal(4, count);
        Assert.Equal("-4,-3 -2,-3 0,-3 2,-3", Cells(points, count));
    }

    [Fact]
    public void ARectangleOutlineWalksItsFourSidesClockwiseFromTheTopLeftCorner()
    {
        var outlines = Outlines();
        var points = new OutlinePoint[40];
        // 8 x 6, centred on the turning point, spacing 2: the sides are the top (4 points), the right (3), the bottom (4) and the left (3)
        var count = outlines.RectangleOutline(0, 8, 6, 0, 0, 2, points);
        Assert.Equal(14, count);
        Assert.Equal("-4,-3 -2,-3 0,-3 2,-3 4,-3 4,-1 4,1 4,3 2,3 0,3 -2,3 -4,3 -4,1 -4,-1", Cells(points, count));
    }

    [Fact]
    public void ARectangleOutlineIsTurnedAsAWholeByTheAngle()
    {
        var outlines = Outlines();
        var points = new OutlinePoint[40];
        var count = outlines.RectangleOutline(0x40, 8, 6, 0, 0, 2, points);
        // each point of the previous case turned a quarter clockwise about (0, 0): (x, y) -> (-y, x)
        Assert.Equal("3,-4 3,-2 3,0 3,2 3,4 1,4 -1,4 -3,4 -3,2 -3,0 -3,-2 -3,-4 -1,-4 1,-4", Cells(points, count));
    }

    [Fact]
    public void ARectangleOutlineDisplacedByTheOffsetPlacesTheSidesRelativeToTheTurningPoint()
    {
        var outlines = Outlines();
        var points = new OutlinePoint[40];
        // 4 x 4 with the offset (1, -2): the corners are (-3, 0), (1, 0), (1, 4) and (-3, 4)
        var count = outlines.RectangleOutline(0, 4, 4, 1, -2, 2, points);
        Assert.Equal("-3,0 -1,0 1,0 1,2 1,4 -1,4 -3,4 -3,2", Cells(points, count));
    }

    [Fact]
    public void ARectangleOutlineGivesEachSideTheRoomTheOthersLeftAndStopsWhenTheListIsFull()
    {
        var outlines = Outlines();
        var points = new OutlinePoint[6];
        var count = outlines.RectangleOutline(0, 8, 6, 0, 0, 2, points);
        Assert.Equal(6, count);                                                     // the four of the top, then two of the right side
        Assert.Equal("-4,-3 -2,-3 0,-3 2,-3 4,-3 4,-1", Cells(points, count));
        Assert.Equal(0, outlines.RectangleOutline(0, 8, 6, 0, 0, 2, []));
    }

    private static string Arc(EffectOutlines outlines, short first, short last, short width, short height, short offsetX, short offsetY, short rate, short spread, int room)
    {
        var points = new OutlinePoint[room];
        var count = outlines.ArcPoints(first, last, width, height, offsetX, offsetY, rate, spread, points);
        return count + ":" + Cells(points, count);
    }

    [Fact]
    public void AnArcStepsTheAngleFromTheFirstToTheLastWithTheStepScaledBySize()
    {
        // 200 x 200: the mean is 200, 3 * mean squared is 360000, 0x445C000 / 360000 = 199, so a rate of 10 steps 10 * 199 >> 8 = 7 of 256 per point; the arc 0..0 ends when the
        // angle's whole part reaches 1: 37 points (acc = 0, 7 .. 252) at index 0 and one more at index 1 (acc = 259). With the random numbers at their lowest the pull is nil
        // and the points are the ellipse's: index 0 is (0, -256) scaled by the radius 100: (0, -100); index 1 is (6, -256): (2, -100)
        var outlines = Outlines(random: (low, _) => low);
        var arc = Arc(outlines, 0, 0, 200, 200, 0, 0, 10, 0x100, 100);
        var parts = arc.Split(':');
        Assert.Equal("38", parts[0]);
        var points = parts[1].Split(' ');
        Assert.All(points.Take(37), p => Assert.Equal("0,-100", p));
        Assert.Equal("2,-100", points[37]);
    }

    [Fact]
    public void AnArcStopsWhenTheListIsFull()
    {
        var outlines = Outlines(random: (low, _) => low);
        Assert.Equal("5:0,-100 0,-100 0,-100 0,-100 0,-100", Arc(outlines, 0, 0, 200, 200, 0, 0, 10, 0x100, 5));
    }

    [Fact]
    public void TheRandomPullBringsThePointInTowardsTheCentre()
    {
        // every random number at its highest: rand(0, 100) = 100, rand(0x20, 0x30) = 48, rand(0x100, 512) = 512. The pull is 100 - (100 << 5) / 48 = 100 - 66 = 34, then
        // (34 << 8) / 512 = 17, the factor (17 << 8) / 100 = 43, and y = (-100 * 43) >> 8 = -17
        var draws = new List<(int Low, int High)>();
        var outlines = Outlines(random: (low, high) =>
        {
            draws.Add((low, high));
            return high;
        });
        Assert.StartsWith("0,-17 ", Arc(outlines, 0, 0, 200, 200, 0, 0, 10, 512, 3).Split(':')[1] + " ");
        // the draws of one point, in the order of the original
        Assert.Equal(new[] { (0, 100), (0x20, 0x30), (0x100, 512) }, draws.Take(3).ToArray());
    }

    [Fact]
    public void TheShortfallOfTheDistanceIsAddedAlongTheDirectionOfTheOffset()
    {
        // the same pull with the offset (0, -50): the point is at distance 17, short of 100 by 83; that is scaled by the offset's distance over 100 (50 << 8) / 100 = 128 to
        // (83 * 128) >> 8 = 41, and added along the offset's direction (straight up, (0, -256)): y = -17 - 41 = -58
        var outlines = Outlines(random: (_, high) => high);
        Assert.StartsWith("0,-58 ", Arc(outlines, 0, 0, 200, 200, 0, -50, 10, 512, 3).Split(':')[1] + " ");
    }

    [Fact]
    public void AnArcThatStartsAtTheAngleTableEndCountsTheAnglesFromThere()
    {
        // 255..0 spans ((0 - 255) & 0xFF) + 1 = 2 angle indices: the first is passed when the angle's whole part wraps from 255 to 0 (acc = 65280 + 7k reaches 65536 at k = 37),
        // the second when it reaches 1 (65792 at k = 74): 75 points
        var outlines = Outlines(random: (low, _) => low);
        var arc = Arc(outlines, 255, 0, 200, 200, 0, 0, 10, 0x100, 100);
        Assert.Equal("75", arc.Split(':')[0]);
    }

    [Fact]
    public void AnArcOfAZeroSizeRaisesTheDivideErrorOfTheOriginal()
    {
        var outlines = Outlines();
        Assert.Throws<DivideByZeroException>(() => Arc(outlines, 0, 0, 0, 0, 0, 0, 10, 0x100, 5));
    }
}
