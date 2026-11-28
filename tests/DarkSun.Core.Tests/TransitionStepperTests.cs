using DarkSun.Core.Cinematics;

namespace DarkSun.Core.Tests;

/// <summary>
/// The circle's edge table, the steppers of the circle and ellipse effects and the band copies (Transition.Steppers): as the matched C reads. The
/// original has no captured case for any of them (NOT REPLAYABLE: the gap audit lists no case for these offsets). The edge tables of the circle are
/// checked against an independent re-statement of the C in a script, written once and pasted here as rows.
/// </summary>
public sealed class TransitionStepperTests
{
    private static ScreenRect R(int l, int t, int r, int b) => new((short)l, (short)t, (short)r, (short)b);

    private static List<(int Row, int Left, int Right)> Rows(EdgeTable table) =>
        Enumerable.Range(0, EdgeTable.Rows + 1)
            .Where(r => table.Left(r) != -1 || table.Right(r) != -1)
            .Select(r => (r, (int)table.Left(r), (int)table.Right(r)))
            .ToList();

    // The rectangles the sub-surfaces of a copy were made of, in the order they were made ("parent left,top,right,bottom").
    private static List<string> Subs(CinemaKit kit) =>
        kit.Log.Where(l => l.StartsWith("sub ", StringComparison.Ordinal)).Select(l => l[4..l.IndexOf(" ->", StringComparison.Ordinal)]).ToList();

    [Fact]
    public void TheCircleOfSize5IsRecordedRowByRowAndLeavesItsOctantEnd()
    {
        var kit = new CinemaKit();
        kit.TransitionState.Size = 5;
        var table = new EdgeTable();
        Assert.Equal(1, kit.Transition.BuildCircleEdge(table));
        Assert.Equal(
            [(94, 157, 161), (95, 156, 162), (96, 155, 163), (97, 154, 164), (98, 154, 164), (99, 154, 164), (100, 154, 164), (101, 154, 164),
             (102, 155, 163), (103, 156, 162), (104, 157, 161)],
            Rows(table));
        Assert.Equal((short)4, kit.TransitionState.OctantX);
        Assert.Equal((short)3, kit.TransitionState.OctantY);
    }

    [Fact]
    public void TheCircleOfSize12HasAnOctantEndOf9And8()
    {
        var kit = new CinemaKit();
        kit.TransitionState.Size = 12;
        var table = new EdgeTable();
        kit.Transition.BuildCircleEdge(table);
        Assert.Equal((short)9, kit.TransitionState.OctantX);
        Assert.Equal((short)8, kit.TransitionState.OctantY);
        var rows = Rows(table);
        Assert.Equal(25, rows.Count);
        Assert.Equal((87, 156, 162), rows[0]);
        Assert.Equal((99, 147, 171), rows[12]);
        Assert.Equal((111, 156, 162), rows[^1]);
    }

    [Fact]
    public void TheCircleOfSize0IsASinglePointAtTheCentre()
    {
        var kit = new CinemaKit();
        kit.TransitionState.Size = 0;
        var table = new EdgeTable();
        kit.Transition.BuildCircleEdge(table);
        Assert.Equal([(99, 159, 159)], Rows(table));
        Assert.Equal((short)0, kit.TransitionState.OctantX);
        Assert.Equal((short)0, kit.TransitionState.OctantY);
    }

    [Fact]
    public void TheEightPointsOfAnOctantPointAreLimitedToTheScreenAndRowsAboveTheLastGoToRow200()
    {
        var kit = new CinemaKit();
        var table = new EdgeTable();
        Assert.Equal(1, kit.Transition.PlotCircleOctants(table, 3, 10));
        Assert.Equal([(89, 156, 162), (96, 149, 169), (102, 149, 169), (109, 156, 162)], Rows(table));
        var wide = new EdgeTable();
        kit.Transition.PlotCircleOctants(wide, 200, 5);
        Assert.Equal([(0, 154, 164), (94, 0, 320), (104, 0, 320), (200, 154, 164)], Rows(wide));
        var tall = new EdgeTable();
        kit.Transition.PlotCircleOctants(tall, 100, 150);
        Assert.Equal([(0, 9, 309), (199, 9, 309), (200, 59, 259)], Rows(tall));
    }

    [Fact]
    public void TheOpeningCirclesFirstStepCopiesTheWholeSquareOfItsSize()
    {
        var kit = new CinemaKit();
        kit.TransitionState.Size = 15;
        kit.TransitionState.OctantX = 4;
        kit.TransitionState.OctantY = 3;
        kit.Transition.StepOpeningCircle();
        Assert.Equal(["0 144,84,174,114", "1 144,84,174,114"], Subs(kit));
        Assert.Equal((short)15, kit.TransitionState.OpeningCircleSize);
        Assert.Equal(R(156, 95, 162, 103), kit.TransitionState.OpeningCircleBox);
    }

    [Fact]
    public void TheOpeningCirclesLaterStepCopiesTheFourStripsAroundTheLastBox()
    {
        var kit = new CinemaKit();
        kit.TransitionState.Size = 30;
        kit.TransitionState.OctantX = 6;
        kit.TransitionState.OctantY = 5;
        kit.TransitionState.OpeningCircleSize = 15;
        kit.TransitionState.OpeningCircleBox = R(156, 95, 162, 103);
        kit.Transition.StepOpeningCircle();
        Assert.Equal(
            ["0 129,69,189,95", "1 129,69,189,95", "0 129,103,189,129", "1 129,103,189,129",
             "0 129,95,156,103", "1 129,95,156,103", "0 162,95,189,103", "1 162,95,189,103"],
            Subs(kit));
        Assert.Equal(R(154, 93, 164, 105), kit.TransitionState.OpeningCircleBox);
        Assert.Equal((short)30, kit.TransitionState.OpeningCircleSize);
    }

    [Fact]
    public void TheOpeningCircleCopiesTheWholeSquareAgainWhenTheSizeShrinks()
    {
        var kit = new CinemaKit();
        kit.TransitionState.Size = 10;
        kit.TransitionState.OpeningCircleSize = 15;
        kit.Transition.StepOpeningCircle();
        Assert.Equal(["0 149,89,169,109", "1 149,89,169,109"], Subs(kit));
        Assert.Equal((short)10, kit.TransitionState.OpeningCircleSize);
    }

    [Fact]
    public void TheOpeningCircleOfSizeZeroDoesNothing()
    {
        var kit = new CinemaKit();
        kit.TransitionState.Size = 0;
        kit.Transition.StepOpeningCircle();
        Assert.Empty(kit.Log);
        Assert.Equal((short)0, kit.TransitionState.OpeningCircleSize);
    }

    [Fact]
    public void TheClosingCirclesFirstStepStartsFromTheWholeScreen()
    {
        var kit = new CinemaKit();
        kit.TransitionState.Size = 100;
        kit.TransitionState.OctantX = 4;
        kit.TransitionState.OctantY = 3;
        kit.Transition.StepClosingCircle();
        Assert.Equal(
            ["0 0,0,319,95", "1 0,0,319,95", "0 0,103,319,199", "1 0,103,319,199",
             "0 0,95,156,103", "1 0,95,156,103", "0 162,95,319,103", "1 162,95,319,103"],
            Subs(kit));
        Assert.Equal(R(59, -1, 259, 199), kit.TransitionState.ClosingCircleBox);
        Assert.Equal((short)100, kit.TransitionState.ClosingCircleSize);
    }

    [Fact]
    public void TheClosingCirclesLaterStepStartsFromTheLastBox()
    {
        var kit = new CinemaKit();
        kit.TransitionState.Size = 85;
        kit.TransitionState.OctantX = 4;
        kit.TransitionState.OctantY = 3;
        kit.TransitionState.ClosingCircleSize = 100;
        kit.TransitionState.ClosingCircleBox = R(59, -1, 259, 199);
        kit.Transition.StepClosingCircle();
        Assert.Equal(
            ["0 59,-1,259,95", "1 59,-1,259,95", "0 59,103,259,199", "1 59,103,259,199",
             "0 59,95,156,103", "1 59,95,156,103", "0 162,95,259,103", "1 162,95,259,103"],
            Subs(kit));
        Assert.Equal(R(74, 14, 244, 184), kit.TransitionState.ClosingCircleBox);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(0xBE)]
    public void TheClosingCircleDoesNothingForASizeOutsideOneToBD(int size)
    {
        var kit = new CinemaKit();
        kit.TransitionState.Size = (short)size;
        kit.Transition.StepClosingCircle();
        Assert.Empty(kit.Log);
        Assert.Equal((short)0, kit.TransitionState.ClosingCircleSize);
    }

    [Fact]
    public void TheOpeningEllipseCopiesTheBoundsOnItsFirstStepAndTheRingAfterwards()
    {
        var kit = new CinemaKit();
        kit.TransitionState.ExtentX = 60;
        kit.TransitionState.ExtentY = 36;
        kit.TransitionState.OctantX = 4;
        kit.TransitionState.OctantY = 3;
        kit.Transition.StepOpeningEllipse();
        Assert.Equal(["0 99,63,219,135", "1 99,63,219,135"], Subs(kit));
        Assert.Equal((short)60, kit.TransitionState.OpeningEllipseExtent);
        Assert.Equal(R(156, 95, 162, 103), kit.TransitionState.OpeningEllipseBox);
        kit.Log.Clear();
        kit.TransitionState.ExtentX = 75;
        kit.TransitionState.ExtentY = 45;
        kit.Transition.StepOpeningEllipse();
        Assert.Equal(
            ["0 84,54,234,95", "1 84,54,234,95", "0 84,103,234,144", "1 84,103,234,144",
             "0 84,95,156,103", "1 84,95,156,103", "0 162,95,234,103", "1 162,95,234,103"],
            Subs(kit));
    }

    [Fact]
    public void TheOpeningEllipseDoesNothingWithNoExtent()
    {
        var kit = new CinemaKit();
        kit.Transition.StepOpeningEllipse();
        Assert.Empty(kit.Log);
    }

    [Fact]
    public void TheClosingEllipseStartsFromTheWholeScreenThenFromTheLastBox()
    {
        var kit = new CinemaKit();
        kit.TransitionState.ExtentX = 200;
        kit.TransitionState.ExtentY = 120;
        kit.TransitionState.OctantX = 4;
        kit.TransitionState.OctantY = 3;
        kit.Transition.StepClosingEllipse();
        Assert.Equal(
            ["0 0,0,319,95", "1 0,0,319,95", "0 0,103,319,199", "1 0,103,319,199",
             "0 0,95,156,103", "1 0,95,156,103", "0 162,95,319,103", "1 162,95,319,103"],
            Subs(kit));
        Assert.Equal(R(-41, -21, 359, 219), kit.TransitionState.ClosingEllipseBox);
        Assert.Equal((short)200, kit.TransitionState.ClosingEllipseExtent);
        kit.Log.Clear();
        kit.TransitionState.ExtentX = 185;
        kit.TransitionState.ExtentY = 111;
        kit.Transition.StepClosingEllipse();
        Assert.Equal("0 -41,-21,359,95", Subs(kit)[0]);
        Assert.Equal(R(-26, -12, 344, 210), kit.TransitionState.ClosingEllipseBox);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0x105)]
    public void TheClosingEllipseDoesNothingForAnExtentOutsideOneTo104(int extent)
    {
        var kit = new CinemaKit();
        kit.TransitionState.ExtentX = (short)extent;
        kit.Transition.StepClosingEllipse();
        Assert.Empty(kit.Log);
    }

    [Theory]
    [InlineData(8, 100, -1, "0,0,100,199")]
    [InlineData(9, 100, -1, "100,0,319,199")]
    [InlineData(8, 100, 40, "40,0,100,199")]
    [InlineData(9, 100, 160, "100,0,160,199")]
    public void AColumnBandIsTheStretchBetweenTheLastColumnAndTheNewOne(int direction, int position, int last, string rectangle)
    {
        var kit = new CinemaKit();
        Assert.Equal(1, kit.Transition.CopyColumnBand((byte)direction, 0, 1, (short)position, (short)last));
        Assert.Equal(["0 " + rectangle, "1 " + rectangle], Subs(kit));
    }

    [Theory]
    [InlineData(6, 100, -1, "0,0,319,100")]
    [InlineData(7, 100, -1, "0,100,319,199")]
    [InlineData(6, 100, 40, "0,40,319,100")]
    [InlineData(7, 100, 160, "0,100,319,160")]
    public void ARowBandIsTheStretchBetweenTheLastRowAndTheNewOne(int direction, int position, int last, string rectangle)
    {
        var kit = new CinemaKit();
        Assert.Equal(1, kit.Transition.CopyRowBand((byte)direction, 0, 1, (short)position, (short)last));
        Assert.Equal(["0 " + rectangle, "1 " + rectangle], Subs(kit));
    }

    [Theory]
    [InlineData(5, -1)]
    [InlineData(5, 30)]
    [InlineData(0, 30)]
    public void ABandWithAnotherDirectionCopiesNothingHere(int direction, int last)
    {
        var kit = new CinemaKit();
        Assert.Equal(1, kit.Transition.CopyRowBand((byte)direction, 0, 1, 10, (short)last));
        Assert.Equal(1, kit.Transition.CopyColumnBand((byte)direction, 0, 1, 10, (short)last));
        Assert.Empty(kit.Log);
    }
}
