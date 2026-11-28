using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The area shapes of an effect marker: sub_69CB0 exe 0x5FEC0, sub_69E31 exe 0x60041, sub_6A30B exe 0x6051B, sub_6A336 exe 0x60546 and sub_6A462 exe 0x60672, worked out by hand from
/// the matched C; the original has no captured case for them.
/// </summary>
public sealed class EffectShapesTests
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

    private static EffectOutlines Outlines(Func<int, int, int>? random = null) => new(World(), QuarterTurn, random ?? ((low, _) => low));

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
    public void AScatteredEdgeStepsAcrossTheWidthAtAStepScaledByTheHeightWithTheRandomNumbersAtTheirLowest()
    {
        // 0x6400 / 20 = 1280, a rate of 0x100 gives a step of 1280 (5.0); x runs -5, 0 (the point at 5 is not below the right edge); the heights are the top, (-10 << 8) / 0x100
        var points = new OutlinePoint[10];
        var count = Outlines().ScatteredEdge(-5, -10, 5, 10, 0x100, 0x100, points, 10);
        Assert.Equal(2, count);
        Assert.Equal("-5,-10 0,-10", Cells(points, count));
    }

    [Fact]
    public void AScatteredEdgeDrawsThePushTheHeightAndTheDivisorInThatOrder()
    {
        var calls = new List<(int Low, int High)>();
        var outlines = Outlines((low, high) =>
        {
            calls.Add((low, high));
            return high;
        });
        var points = new OutlinePoint[10];
        var count = outlines.ScatteredEdge(0, -10, 3, 10, 0x100, 0x200, points, 10);
        // x = 0 is below 3; the step is 1280 (5.0), so the push draws from 0 to 5 and the highest is 5; the height draws from -10 to 10, the highest 10, over the divisor 0x200: (10 << 8) / 0x200 = 5; then x = 5 stops
        Assert.Equal(1, count);
        Assert.Equal([(0, 5), (-10, 10), (0x100, 0x200)], calls);
        Assert.Equal("5,5", Cells(points, count));
    }

    [Fact]
    public void AScatteredEdgeStopsWhenTheRoomIsUsedAndAZeroOrNegativeRoomMakesNone()
    {
        var points = new OutlinePoint[10];
        Assert.Equal(2, Outlines().ScatteredEdge(-5, -10, 25, 10, 0x100, 0x100, points, 2));
        Assert.Equal(0, Outlines().ScatteredEdge(-5, -10, 25, 10, 0x100, 0x100, points, 0));
        Assert.Equal(0, Outlines().ScatteredEdge(-5, -10, 25, 10, 0x100, 0x100, points, -3));
    }

    [Fact]
    public void AScatteredEdgeOfNoHeightIsADivideError()
    {
        Assert.Throws<DivideByZeroException>(() => Outlines().ScatteredEdge(0, 5, 10, 5, 0x100, 0x100, new OutlinePoint[4], 4));
    }

    [Fact]
    public void OrderingPutsTheNearestFirstAndAPointAtTheSameDistanceInFrontOfTheOthersOfThatDistance()
    {
        OutlinePoint[] points = [new(10, 0), new(1, 0), new(5, 0), new(0, 5), new(3, 0)];
        Outlines().OrderFromCentre(0, 0, points, 5);
        Assert.Equal("1,0 3,0 0,5 5,0 10,0", Cells(points, 5));
    }

    [Fact]
    public void OrderingMeasuresFromTheGivenCentreAndOnlyTheFirstCountPoints()
    {
        OutlinePoint[] points = [new(20, 20), new(11, 10), new(30, 30), new(0, 0)];
        Outlines().OrderFromCentre(10, 10, points, 3);
        Assert.Equal("11,10 20,20 30,30 0,0", Cells(points, 4));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(-4)]
    public void AListOfOneOrFewerPointsIsLeftAlone(short count)
    {
        OutlinePoint[] points = [new(9, 0), new(1, 0)];
        Outlines().OrderFromCentre(0, 0, points, count);
        Assert.Equal("9,0 1,0", Cells(points, 2));
    }

    [Fact]
    public void ARingOf200ByThe10PixelSpacingMakes63PointsOnTheEllipseTurnedAndMoved()
    {
        // mean (200 + 200 + 1) / 2 = 200, length 200 * 0x324 >> 8 = 628, (628 + 5) / 10 = 63 points per turn, the span of 0..255 is 256 so all 63; point 0 is the table's (0, -256) on the
        // radius 100: (0, -100), turned a quarter (0x40): (100, 0), moved by (3, 4)
        var points = new OutlinePoint[100];
        var count = Outlines().RingPoints(0, 0xFF, 0x40, 200, 200, 3, 4, 10, points, 100);
        Assert.Equal(63, count);
        Assert.Equal((103, 4), (points[0].X, points[0].Y));
        // every point lies close to the radius round the moved centre
        Assert.All(Enumerable.Range(0, count), k =>
        {
            var distance = Math.Sqrt(Math.Pow(points[k].X - 3, 2) + Math.Pow(points[k].Y - 4, 2));
            Assert.InRange(distance, 97, 102);
        });
    }

    [Fact]
    public void ARingStopsWhenTheRoomIsUsedAndTheFullRingIsTheArcFrom0To255()
    {
        var points = new OutlinePoint[100];
        var outlines = Outlines();
        Assert.Equal(5, outlines.RingPoints(0, 0xFF, 0, 200, 200, 0, 0, 10, points, 5));
        var (a, b) = (new OutlinePoint[100], new OutlinePoint[100]);
        Assert.Equal(outlines.RingPoints(0, 0xFF, 0x80, 120, 80, -4, 9, 6, a, 100), outlines.FullRingPoints(0x80, 120, 80, -4, 9, 6, b, 100));
        Assert.Equal(a.Select(p => (p.X, p.Y)), b.Select(p => (p.X, p.Y)));
    }

    [Fact]
    public void AHalfRingMakesHalfThePoints()
    {
        // the span 0..127 is 128 of 256: 63 * 128 >> 8 = 31 points
        Assert.Equal(31, Outlines().RingPoints(0, 0x7F, 0, 200, 200, 0, 0, 10, new OutlinePoint[100], 100));
    }

    [Fact]
    public void ARingWithNoSpacingIsADivideError()
    {
        Assert.Throws<DivideByZeroException>(() => Outlines().RingPoints(0, 0xFF, 0, 200, 200, 0, 0, 0, new OutlinePoint[10], 10));
    }

    [Fact]
    public void ARectangleShapeMakesTheScatteredEdgeTurnedAndOrdered()
    {
        // corners (-5, -10), (5, 10); mode 1 uses them as they are: the points (-5, -10) and (0, -10), no turn, nearest first
        var points = new OutlinePoint[10];
        var count = Outlines().ShapePoints(0, 0x100, 0x100, 0, 10, 20, 0, 0, 1, points, 10);
        Assert.Equal(2, count);
        Assert.Equal("0,-10 -5,-10", Cells(points, count));
    }

    [Fact]
    public void ARectangleShapeOfMode0TurnsTheCornersAQuarterAndTheListBack()
    {
        // the corners turn to (10, -5) and (-10, 5), their x values swap: (-10, -5) to (10, 5); the edge has the points (-10, -5) and (0, -5); the turn 0 - 0x40 = 0xC0 gives (-5, 10) and (-5, 0)
        var points = new OutlinePoint[10];
        var count = Outlines().ShapePoints(0, 0x100, 0x100, 0, 10, 20, 0, 0, 0, points, 10);
        Assert.Equal(2, count);
        Assert.Equal("-5,0 -5,10", Cells(points, count));
    }

    [Fact]
    public void ACircleShapeIsTheFullArcTurnedAndOrderedFromTheOffset()
    {
        var outlines = Outlines();
        var shaped = new OutlinePoint[300];
        var count = outlines.ShapePoints(1, 10, 0x100, 0x40, 200, 200, 0, 0, 0, shaped, 300);
        var expected = new OutlinePoint[300];
        var made = outlines.ArcPoints(0, 0xFF, 200, 200, 0, 0, 10, 0x100, expected);
        outlines.RotatePoints(0, 0, expected, 0x40, (short)made);
        outlines.OrderFromCentre(0, 0, expected, (short)made);
        Assert.Equal(made, count);
        Assert.True(count > 100);
        Assert.Equal(Cells(expected, made), Cells(shaped, count));
    }

    [Fact]
    public void AnEllipseShapeIsTheArcAboutTheDiagonalWithTheSizesExchanged()
    {
        var outlines = Outlines();
        var world = World();
        var shaped = new OutlinePoint[400];
        var count = outlines.ShapePoints(2, 10, 0x100, 0, 80, 40, 3, -2, 0, shaped, 400);
        var angle = (short)world.Areas.Angle(20, 80, 40, 0);
        var expected = new OutlinePoint[400];
        var made = outlines.ArcPoints((short)(0x100 - angle), angle, 40, 80, 3, -2, 10, 0x100, expected);
        outlines.OrderFromCentre(3, -2, expected, (short)made);
        Assert.Equal(made, count);
        Assert.True(count > 0);
        Assert.Equal(Cells(expected, made), Cells(shaped, count));
    }

    [Fact]
    public void AShapeOrModeThatIsNotKnownMakesNoPointsAndTheRoomLimitsAnArc()
    {
        var points = new OutlinePoint[10];
        Assert.Equal(0, Outlines().ShapePoints(3, 0x100, 0x100, 0, 10, 20, 0, 0, 1, points, 10));
        Assert.Equal(0, Outlines().ShapePoints(0, 0x100, 0x100, 0, 10, 20, 0, 0, 2, points, 10));
        Assert.Equal(4, Outlines().ShapePoints(1, 10, 0x100, 0, 200, 200, 0, 0, 0, points, 4));
        Assert.Equal(0, Outlines().ShapePoints(1, 10, 0x100, 0, 200, 200, 0, 0, 0, points, -1));
    }
}
