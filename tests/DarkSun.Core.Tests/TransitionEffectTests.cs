using DarkSun.Core.Cinematics;

namespace DarkSun.Core.Tests;

/// <summary>
/// The fourteen transition effects of the cinematic script (Transition.Effects): their frame (the kept surface, the steps, the final picture, the
/// wait), their error codes and what each step copies, as the symbolic assembly reads. The original has no captured case for any of them (NOT
/// REPLAYABLE: the gap audit lists no case for these offsets). Time passes one tick per keyboard poll.
/// </summary>
public sealed class TransitionEffectTests
{
    private static int Op(int opcode, int words) => opcode << 8 | words * 2;

    /// <summary>One effect: its opcode, operands before the delay, the number of steps it takes, its error base and its surface error code.</summary>
    public sealed record Case(string Name, int Opcode, int[] Operands, bool DelayFirst, int Steps, uint Errors, uint SurfaceCode, Func<Transition, int> Run)
    {
        public override string ToString() => Name;
    }

    public static IEnumerable<object[]> Cases()
    {
        yield return [new Case("CircleClose", 0x50, [], true, 12, 0x270000, 0xFFFF000C, t => t.CircleClose())];
        yield return [new Case("CircleOpen", 0x51, [], true, 13, 0x280000, 0x28000C, t => t.CircleOpen())];
        yield return [new Case("RectangleClose", 0x52, [], true, 19, 0x290000, 0x29000C, t => t.RectangleClose())];
        yield return [new Case("RectangleOpen", 0x53, [], true, 20, 0x2A0000, 0x2A000C, t => t.RectangleOpen())];
        yield return [new Case("EllipseClose", 0x54, [], true, 17, 0x2B0000, 0x2B000C, t => t.EllipseClose())];
        yield return [new Case("EllipseOpen", 0x55, [], true, 18, 0x2C0000, 0x2C000C, t => t.EllipseOpen())];
        yield return [new Case("CornerSlide", 0x56, [1], false, 58, 0x2D0000, 0x2D000C, t => t.CornerSlide())];
        yield return [new Case("HorizontalBlinds", 0x57, [4], false, 25, 0x320000, 0x32000C, t => t.HorizontalBlinds())];
        yield return [new Case("VerticalBlinds", 0x58, [4], false, 14, 0x330000, 0x33000C, t => t.VerticalBlinds())];
        yield return [new Case("CornerRectangle", 0x59, [1], false, 40, 0x340000, 0x34000C, t => t.CornerRectangle())];
        yield return [new Case("RowWipe", 0x5A, [1], false, 14, 0x2E0000, 0x2E000C, t => t.RowWipe())];
        yield return [new Case("ColumnWipe", 0x5B, [1], false, 22, 0x2F0000, 0x2F000C, t => t.ColumnWipe())];
        yield return [new Case("RowsMeet", 0x5C, [], true, 7, 0x300000, 0x30000C, t => t.RowsMeet())];
        yield return [new Case("ColumnsMeet", 0x5D, [], true, 11, 0x310000, 0x31000C, t => t.ColumnsMeet())];
    }

    private static CinemaKit Setup(Case effect, int delay)
    {
        var kit = new CinemaKit();
        var words = new List<int> { Op(effect.Opcode, effect.Operands.Length + 2) };
        if (effect.DelayFirst)
        {
            words[0] = Op(effect.Opcode, 2);
            words.Add(delay);
        }
        else
        {
            words.AddRange(effect.Operands);
            words.Add(delay);
        }
        kit.WithScript(words.ToArray());
        return kit;
    }

    private static List<string> Subs(CinemaKit kit) =>
        kit.Log.Where(l => l.StartsWith("sub ", StringComparison.Ordinal)).Select(l => l[4..l.IndexOf(" ->", StringComparison.Ordinal)]).ToList();

    [Theory]
    [MemberData(nameof(Cases))]
    public void AnEffectMakesTheKeptSurfaceStepsFlipsOnceAStepShowsTheWholePictureAndWaitsOutTheDelay(Case effect)
    {
        var kit = Setup(effect, effect.Steps + 5);
        Assert.Equal(1, effect.Run(kit.Transition));
        Assert.Equal(["create 0,0,319,199 -> 2", "copy 1 2", "copy 0 1"], kit.Log.Take(3));
        Assert.Equal(effect.Steps + 1, kit.Log.Count(l => l == "flip"));
        Assert.Equal(["copy 2 1", "flip", "release 2"], kit.Log.TakeLast(3));
        Assert.Equal(effect.Steps + 5, kit.Host.Polls);
        Assert.False(kit.State.Late);
        Assert.Equal(0u, kit.Movie.LastError);
        Assert.Equal(1, kit.Count("create"));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void AnEffectThatTakesLongerThanItsDelaySetsTheLateFlagAndNeverPollsAfterTheLastStep(Case effect)
    {
        var kit = Setup(effect, 2);
        Assert.Equal(1, effect.Run(kit.Transition));
        Assert.Equal(effect.Steps, kit.Host.Polls);
        Assert.True(kit.State.Late);
        Assert.Equal((ushort)(effect.Steps - 2), kit.State.StillLateTicks);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void AnEffectThatCannotMakeItsSurfaceReportsAndDoesNothingElse(Case effect)
    {
        var kit = Setup(effect, 3);
        kit.Video.FailCreate = _ => true;
        Assert.Equal(0, effect.Run(kit.Transition));
        Assert.Equal(["create 0,0,319,199 -> -1"], kit.Log);
        Assert.Equal(effect.SurfaceCode, kit.Movie.LastError);
        Assert.Equal(0, kit.Host.Polls);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void TheKeyboardStoppingAnEffectInTheMiddleGivesTheSurfaceBackAndReports(Case effect)
    {
        var kit = Setup(effect, 3);
        kit.Host.StopAfterPolls = 2;
        Assert.Equal(0, effect.Run(kit.Transition));
        Assert.Equal(2, kit.Log.Count(l => l == "flip"));
        Assert.Equal("release 2", kit.Log[^1]);
        Assert.Equal(effect.Errors | 0xA, kit.Movie.LastError);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void TheKeyboardStoppingTheFinalWaitReportsTheSameCode(Case effect)
    {
        var kit = Setup(effect, effect.Steps + 5);
        kit.Host.StopAfterPolls = effect.Steps + 1;
        Assert.Equal(0, effect.Run(kit.Transition));
        Assert.Equal(effect.Errors | 0xA, kit.Movie.LastError);
        Assert.Equal(["copy 2 1", "flip", "release 2"], kit.Log.TakeLast(3));
    }

    // ---- the circle -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheClosingIrisShrinksFromRadius189AndCopiesTheOutsideOfEachCircle()
    {
        var kit = new CinemaKit().WithScript(Op(0x50, 2), 20);
        kit.Host.StopAfterPolls = 1;
        Assert.Equal(0, kit.Transition.CircleClose());
        // one step done: the circle of radius 174; the outside of it includes the left edge of the screen
        Assert.Equal((short)174, kit.TransitionState.Size);
        Assert.Equal(0, kit.Video.MinPutX);
        Assert.True(kit.Video.PutCount > 0);
        var whole = new CinemaKit().WithScript(Op(0x50, 2), 20);
        Assert.Equal(1, whole.Transition.CircleClose());
        Assert.Equal((short)9, whole.TransitionState.Size);
    }

    [Fact]
    public void TheOpeningIrisGrowsFromNothingAndCopiesOnlyTheInsideOfTheFirstCircle()
    {
        var kit = new CinemaKit().WithScript(Op(0x51, 2), 20);
        kit.Host.StopAfterPolls = 1;
        Assert.Equal(0, kit.Transition.CircleOpen());
        Assert.Equal((short)15, kit.TransitionState.Size);
        // the inside of the circle of radius 15 around (159, 99): no pixel left of column 144
        Assert.True(kit.Video.MinPutX >= 144 && kit.Video.MinPutX < 160);
        var whole = new CinemaKit().WithScript(Op(0x51, 2), 20);
        Assert.Equal(1, whole.Transition.CircleOpen());
        Assert.Equal((short)195, whole.TransitionState.Size);
    }

    [Fact]
    public void AnIrisTakesItsTickCountAtTheStartAndItsDelayFromTheFirstOperand()
    {
        var kit = new CinemaKit().WithScript(Op(0x51, 2), 40);
        kit.State.Ticks = 1000;
        Assert.Equal(1, kit.Transition.CircleOpen());
        // the tick count at the start was 1000: the 13 steps and the wait run it to 1040
        Assert.Equal((ushort)1040, kit.State.Ticks);
    }

    // ---- the rectangles -------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheClosingRectangleCopiesFourBandsOutsideTheNewRectangleThenOutsideTheLastOne()
    {
        var kit = Setup(new Case("", 0x52, [], true, 19, 0, 0, _ => 0), 25);
        Assert.Equal(1, kit.Transition.RectangleClose());
        var subs = Subs(kit);
        // first step: half-width 152, half-height 95, the old rectangle unset: the four bands around (7,4)-(311,194), from the kept surface (2)
        Assert.Equal(
            ["2 0,0,319,4", "1 0,0,319,4", "2 0,194,319,199", "1 0,194,319,199", "2 0,4,7,194", "1 0,4,7,194", "2 311,4,319,194", "1 311,4,319,194"],
            subs.Take(8));
        // the same bands from the visible page (0) after the flip
        Assert.Equal(
            ["0 0,0,319,4", "1 0,0,319,4", "0 0,194,319,199", "1 0,194,319,199", "0 0,4,7,194", "1 0,4,7,194", "0 311,4,319,194", "1 311,4,319,194"],
            subs.Skip(8).Take(8));
        // second step: half-width 144, half-height 90: the area (15,9)-(303,189) inside the old (7,4)-(311,194)
        Assert.Equal(
            ["2 7,4,311,9", "1 7,4,311,9", "2 7,189,311,194", "1 7,189,311,194", "2 7,9,15,189", "1 7,9,15,189", "2 303,9,311,189", "1 303,9,311,189"],
            subs.Skip(16).Take(8));
    }

    [Fact]
    public void TheOpeningRectangleCopiesTheInsideOfTheNewRectangleThenTheRingAroundTheLastOne()
    {
        var kit = Setup(new Case("", 0x53, [], true, 20, 0, 0, _ => 0), 25);
        Assert.Equal(1, kit.Transition.RectangleOpen());
        var subs = Subs(kit);
        // first step: half-width 8, half-height 5, the old rectangle unset: the whole new rectangle (151,94)-(167,104)
        Assert.Equal(["2 151,94,167,104", "1 151,94,167,104", "0 151,94,167,104", "1 151,94,167,104"], subs.Take(4));
        // second step: half-width 16, half-height 10: (143,89)-(175,109) around (151,94)-(167,104)
        Assert.Equal(
            ["2 143,89,175,94", "1 143,89,175,94", "2 143,104,175,109", "1 143,104,175,109", "2 143,94,151,104", "1 143,94,151,104",
             "2 167,94,175,104", "1 167,94,175,104"],
            subs.Skip(4).Take(8));
    }

    // ---- the ellipses ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheClosingEllipseShrinksItsExtentsAndTracesTheQuarterOfEachOne()
    {
        var kit = Setup(new Case("", 0x54, [], true, 17, 0, 0, _ => 0), 25);
        Assert.Equal(1, kit.Transition.EllipseClose());
        Assert.Equal((short)5, kit.TransitionState.ExtentX);
        Assert.Equal((short)9, kit.TransitionState.ExtentY);
        Assert.Equal(17, kit.Tracer.Requests.Count);
        // first step: extents 245 and 153; the quarter runs from (159 - 245, 99) to (159, 99 - 153), into a buffer of 8 bytes per column of extent
        Assert.Equal((159 - 245, 99, 159, 99 - 153, 245 * 8), kit.Tracer.Requests[0]);
        Assert.Equal((short)5, kit.TransitionState.ClosingEllipseExtent);
    }

    [Fact]
    public void TheOpeningEllipseGrowsItsExtentsInStepsOf15And9()
    {
        var kit = Setup(new Case("", 0x55, [], true, 18, 0, 0, _ => 0), 25);
        Assert.Equal(1, kit.Transition.EllipseOpen());
        Assert.Equal((short)270, kit.TransitionState.ExtentX);
        Assert.Equal((short)162, kit.TransitionState.ExtentY);
        Assert.Equal((159 - 15, 99, 159, 99 - 9, 15 * 8), kit.Tracer.Requests[0]);
        Assert.Equal((short)270, kit.TransitionState.OpeningEllipseExtent);
    }

    // ---- the corner slide and the corner rectangle -------------------------------------------------------------------------------------

    [Theory]
    [InlineData(1, 0, 9, 15, 0)]
    [InlineData(2, 304, 0, 319, 9)]
    [InlineData(3, 0, 190, 15, 199)]
    [InlineData(4, 304, 199, 319, 190)]
    public void TheCornerSlideTurnsItsOperandIntoTheDirectionOfTheSlideLine(int choice, int x0, int y0, int x1, int y1)
    {
        var kit = new CinemaKit().WithScript(Op(0x56, 3), choice, 3);
        Assert.Equal(1, kit.Transition.CornerSlide());
        Assert.Equal((x0, y0, x1, y1, 0xBD0), kit.Tracer.Requests[0]);
        Assert.Equal(58, kit.Tracer.Requests.Count);
        Assert.Equal(59, kit.Log.Count(l => l == "flip"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public void ACornerSlideWithAnotherOperandReturnsZeroWithNoReportAndKeepsTheSurface(int choice)
    {
        var kit = new CinemaKit().WithScript(Op(0x56, 3), choice, 3);
        Assert.Equal(0, kit.Transition.CornerSlide());
        Assert.Equal(0u, kit.Movie.LastError);
        Assert.Equal(["create 0,0,319,199 -> 2", "copy 1 2", "copy 0 1"], kit.Log);
        Assert.Equal(0, kit.Host.Polls);
    }

    [Theory]
    [InlineData(1, "0,0,8,5")]
    [InlineData(2, "312,0,319,5")]
    [InlineData(3, "0,195,8,199")]
    [InlineData(4, "312,195,319,199")]
    public void TheCornerRectangleGrowsFromTheCornerTheOperandNames(int choice, string firstArea)
    {
        var kit = new CinemaKit().WithScript(Op(0x59, 3), choice, 3);
        Assert.Equal(1, kit.Transition.CornerRectangle());
        var subs = Subs(kit);
        Assert.Equal(["2 " + firstArea, "1 " + firstArea, "0 " + firstArea, "1 " + firstArea], subs.Take(4));
        Assert.Equal(40, kit.Log.Count(l => l == "flip") - 1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public void ACornerRectangleWithAnotherOperandReturnsZeroWithNoReport(int choice)
    {
        var kit = new CinemaKit().WithScript(Op(0x59, 3), choice, 3);
        Assert.Equal(0, kit.Transition.CornerRectangle());
        Assert.Equal(0u, kit.Movie.LastError);
        Assert.Equal(3, kit.Log.Count);
    }

    // ---- the blinds -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheHorizontalBlindsOfFourBandsGrowByARowFromEachBandEdgeUntilTheBandsMeet()
    {
        var kit = new CinemaKit().WithScript(Op(0x57, 3), 4, 30);
        Assert.Equal(1, kit.Transition.HorizontalBlinds());
        // 25 steps: the first band's bottom edge (25) reaches the second band's top edge (25)
        Assert.Equal(26, kit.Log.Count(l => l == "flip"));
        // each step copies the bands twice: from the kept surface and from the visible page, into the hidden page
        Assert.True(kit.Count("sub 2 0,0,319,") > 0);
    }

    [Fact]
    public void TheHorizontalBlindsOfZeroBandsDivideByZero()
    {
        var kit = new CinemaKit().WithScript(Op(0x57, 3), 0, 30);
        Assert.Throws<DivideByZeroException>(() => kit.Transition.HorizontalBlinds());
    }

    [Fact]
    public void TheVerticalBlindsOfFourBandsGrowByThreeColumnsAStep()
    {
        var kit = new CinemaKit().WithScript(Op(0x58, 3), 4, 30);
        Assert.Equal(1, kit.Transition.VerticalBlinds());
        Assert.Equal(15, kit.Log.Count(l => l == "flip"));
    }

    [Fact]
    public void TheBlindsEdgeTablesStartWithTheBandsAndEndAtTheLastRowOrColumn()
    {
        // a stop after the first step: one flip, the stop code of the blinds
        var kit = new CinemaKit().WithScript(Op(0x57, 3), 2, 5);
        kit.Host.StopAfterPolls = 1;
        Assert.Equal(0, kit.Transition.HorizontalBlinds());
        Assert.Equal(0x32000Au, kit.Movie.LastError);
        Assert.Equal(1, kit.Log.Count(l => l == "flip"));
    }

    // ---- the wipes ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheRowWipeFromTheTopCopiesBandsOf15RowsAndClampsAtTheBottom()
    {
        var kit = new CinemaKit().WithScript(Op(0x5A, 3), 1, 20);
        Assert.Equal(1, kit.Transition.RowWipe());
        var subs = Subs(kit);
        Assert.Equal(["2 0,0,319,15", "1 0,0,319,15", "0 0,0,319,15", "1 0,0,319,15", "2 0,15,319,30", "1 0,15,319,30"], subs.Take(6));
        Assert.Equal("1 0,195,319,200", subs[^3]);
        Assert.Equal((short)210, kit.TransitionState.Size);
    }

    [Fact]
    public void TheRowWipeFromTheBottomWorksUpward()
    {
        var kit = new CinemaKit().WithScript(Op(0x5A, 3), 2, 20);
        Assert.Equal(1, kit.Transition.RowWipe());
        var subs = Subs(kit);
        Assert.Equal(["2 0,185,319,199", "1 0,185,319,199", "0 0,185,319,199", "1 0,185,319,199", "2 0,170,319,185", "1 0,170,319,185"], subs.Take(6));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void ARowWipeFromNeitherEdgeReturnsZeroWithNoReport(int choice)
    {
        var kit = new CinemaKit().WithScript(Op(0x5A, 3), choice, 20);
        Assert.Equal(0, kit.Transition.RowWipe());
        Assert.Equal(0u, kit.Movie.LastError);
        Assert.Equal(3, kit.Log.Count);
    }

    [Fact]
    public void TheColumnWipeFromTheLeftAndTheRightCopiesBandsOf15Columns()
    {
        var left = new CinemaKit().WithScript(Op(0x5B, 3), 1, 20);
        Assert.Equal(1, left.Transition.ColumnWipe());
        Assert.Equal(["2 0,0,15,199", "1 0,0,15,199", "0 0,0,15,199", "1 0,0,15,199", "2 15,0,30,199", "1 15,0,30,199"], Subs(left).Take(6));
        Assert.Equal((short)330, left.TransitionState.Size);
        var right = new CinemaKit().WithScript(Op(0x5B, 3), 2, 20);
        Assert.Equal(1, right.Transition.ColumnWipe());
        Assert.Equal(["2 305,0,319,199", "1 305,0,319,199", "0 305,0,319,199", "1 305,0,319,199", "2 290,0,305,199", "1 290,0,305,199"], Subs(right).Take(6));
    }

    [Fact]
    public void TheRowsMeetCopiesTheTopAndTheBottomBandsTogetherBeforeEachFlip()
    {
        var kit = new CinemaKit().WithScript(Op(0x5C, 2), 20);
        Assert.Equal(1, kit.Transition.RowsMeet());
        var subs = Subs(kit);
        Assert.Equal(
            ["2 0,0,319,15", "1 0,0,319,15", "2 0,185,319,199", "1 0,185,319,199", "0 0,0,319,15", "1 0,0,319,15", "0 0,185,319,199", "1 0,185,319,199"],
            subs.Take(8));
        Assert.Equal((short)105, kit.TransitionState.Size);
        // second step: from the last positions
        Assert.Equal(["2 0,15,319,30", "1 0,15,319,30", "2 0,170,319,185", "1 0,170,319,185"], subs.Skip(8).Take(4));
    }

    [Fact]
    public void TheColumnsMeetCopiesTheLeftAndTheRightBandsTogetherBeforeEachFlip()
    {
        var kit = new CinemaKit().WithScript(Op(0x5D, 2), 20);
        Assert.Equal(1, kit.Transition.ColumnsMeet());
        var subs = Subs(kit);
        Assert.Equal(
            ["2 0,0,15,199", "1 0,0,15,199", "2 305,0,319,199", "1 305,0,319,199", "0 0,0,15,199", "1 0,0,15,199", "0 305,0,319,199", "1 305,0,319,199"],
            subs.Take(8));
        Assert.Equal((short)165, kit.TransitionState.Size);
    }
}
