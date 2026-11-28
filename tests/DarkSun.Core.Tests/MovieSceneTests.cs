using DarkSun.Core.Cinematics;

namespace DarkSun.Core.Tests;

/// <summary>
/// The scene operations of the cinematic script (MovieScene): the four plain scrolls and the two layered ones, as the symbolic assembly reads. The
/// original has no captured case for any of them (NOT REPLAYABLE: the gap audit lists no case for these offsets). Time passes one tick per
/// keyboard poll; the pictures are one-byte bitmaps naming their id (id + 10).
/// </summary>
public sealed class MovieSceneTests
{
    private static int Op(int opcode, int words) => opcode << 8 | words * 2;

    private static CinemaKit Scene(int opcode, params int[] operands)
    {
        var kit = new CinemaKit().WithScript(new[] { Op(opcode, operands.Length + 1) }.Concat(operands).ToArray());
        for (var id = 1; id <= 4; id++)
        {
            kit.Host.Stills[id] = [(byte)(id * 11)];
        }
        return kit;
    }

    private const string Draw = "flags 0 bitmap";

    [Fact]
    public void ScrollLeftMovesTheWindowsRightEdgeInAndTheSecondPictureInFromTheRight()
    {
        var kit = Scene(0x79, 1, 2, 10, 20, 109, 79, 100, 50, 5);
        Assert.Equal(1, kit.Scene.ScrollLeft());
        Assert.Equal(
            [
                "create 0,0,319,199 -> 2", "create 0,0,319,199 -> 3",
                "sub 1 10,20,109,79 -> 4", "sub 1 109,20,109,79 -> 5", "sub 2 0,0,319,199 -> 6",
                "read still 1", "draw 6 0,0 flags 0 bitmap 11 frame 0", "draw 4 10,20 flags 0 bitmap 11 frame 0",
                "read still 2", "draw 3 0,0 flags 0 bitmap 22 frame 0",
                "copy 1 0",
                "right 4 59", "left 5 59", "left 6 50", "copy 6 4", "copy 3 5", "flip",
                "right 4 10", "left 5 10", "left 6 99", "copy 6 4", "copy 3 5", "flip",
                "release 6", "release 5", "release 4", "release 3", "release 2",
            ],
            kit.Log);
        Assert.Equal(5, kit.Host.Polls);
        Assert.False(kit.State.Late);
    }

    [Fact]
    public void ScrollRightGrowsTheWindowFromItsLeftEdgeAndBringsTheSecondPictureInFromTheLeft()
    {
        var kit = Scene(0x7A, 1, 2, 10, 20, 109, 79, 100, 50, 5);
        Assert.Equal(1, kit.Scene.ScrollRight());
        Assert.Equal(
            [
                "create 0,0,319,199 -> 2", "create 0,0,319,199 -> 3",
                "sub 1 10,20,10,79 -> 4", "sub 1 10,20,109,79 -> 5", "sub 3 0,0,319,199 -> 6",
                "read still 1", "draw 2 0,0 flags 0 bitmap 11 frame 0", "draw 5 10,20 flags 0 bitmap 11 frame 0",
                "read still 2", "draw 6 0,0 flags 0 bitmap 22 frame 0", "left 6 109",
                "copy 1 0",
                "right 4 60", "left 5 60", "left 6 59", "copy 2 5", "copy 6 4", "flip",
                "right 4 109", "left 5 109", "left 6 10", "copy 2 5", "copy 6 4", "flip",
                "release 6", "release 5", "release 4", "release 3", "release 2",
            ],
            kit.Log);
        Assert.Equal(5, kit.Host.Polls);
    }

    [Fact]
    public void ScrollUpIsTheVerticalFormOfScrollLeftWithTopAndBottomEdges()
    {
        var kit = Scene(0x7B, 1, 2, 10, 20, 109, 79, 40, 20, 5);
        Assert.Equal(1, kit.Scene.ScrollUp());
        Assert.Equal(
            [
                "create 0,0,319,199 -> 2", "create 0,0,319,199 -> 3",
                "sub 1 10,20,109,79 -> 4", "sub 1 10,79,109,79 -> 5", "sub 2 0,0,319,199 -> 6",
                "read still 1", "draw 6 0,0 flags 0 bitmap 11 frame 0", "draw 4 10,20 flags 0 bitmap 11 frame 0",
                "read still 2", "draw 3 0,0 flags 0 bitmap 22 frame 0",
                "copy 1 0",
                "bottom 4 59", "top 5 59", "top 6 20", "copy 6 4", "copy 3 5", "flip",
                "bottom 4 39", "top 5 39", "top 6 40", "copy 6 4", "copy 3 5", "flip",
                "release 6", "release 5", "release 4", "release 3", "release 2",
            ],
            kit.Log);
    }

    [Fact]
    public void ScrollDownIsTheVerticalFormOfScrollRight()
    {
        var kit = Scene(0x7C, 1, 2, 10, 20, 109, 79, 40, 20, 5);
        Assert.Equal(1, kit.Scene.ScrollDown());
        Assert.Equal(
            [
                "create 0,0,319,199 -> 2", "create 0,0,319,199 -> 3",
                "sub 1 10,20,109,20 -> 4", "sub 1 10,20,109,79 -> 5", "sub 3 0,0,319,199 -> 6",
                "read still 1", "draw 2 0,0 flags 0 bitmap 11 frame 0", "draw 5 10,20 flags 0 bitmap 11 frame 0",
                "read still 2", "draw 6 0,0 flags 0 bitmap 22 frame 0", "top 6 79",
                "copy 1 0",
                "bottom 4 40", "top 5 40", "top 6 59", "copy 2 5", "copy 6 4", "flip",
                "bottom 4 60", "top 5 60", "top 6 39", "copy 2 5", "copy 6 4", "flip",
                "release 6", "release 5", "release 4", "release 3", "release 2",
            ],
            kit.Log);
    }

    [Fact]
    public void TheWindowAndTheLengthsAreLimitedAndOrderedBeforeUse()
    {
        // window given backwards and beyond the screen; the distance and step beyond the screen are cut to its size
        var kit = Scene(0x79, 1, 2, 500, 300, 100, 50, 900, 900, 0);
        kit.Host.StopAfterPolls = 0;
        Assert.Equal(0, kit.Scene.ScrollLeft());
        Assert.Contains("sub 1 100,50,319,199 -> 4", kit.Log);
        Assert.Contains("sub 1 319,50,319,199 -> 5", kit.Log);
    }

    [Fact]
    public void AVerticalWindowIsLimitedTheSameWay()
    {
        var kit = Scene(0x7B, 1, 2, 0xFFF0, 300, 5, 0, 900, 900, 0);
        kit.Host.StopAfterPolls = 0;
        Assert.Equal(0, kit.Scene.ScrollUp());
        // a negative left stays negative (the compare is signed), the top 300 is cut to 199 and swapped with the bottom 0
        Assert.Contains("sub 1 -16,0,5,199 -> 4", kit.Log);
    }

    [Theory]
    [InlineData(0x79)]
    [InlineData(0x7A)]
    [InlineData(0x7B)]
    [InlineData(0x7C)]
    public void AScrollWithAPictureIdOfZeroReturnsZeroWithNoReportAndNoWork(int opcode)
    {
        var kit = Scene(opcode, 0, 2, 10, 20, 109, 79, 100, 50, 5);
        Assert.Equal(0, Run(kit, opcode));
        Assert.Empty(kit.Log);
        Assert.Equal(0u, kit.Movie.LastError);
        var second = Scene(opcode, 1, 0, 10, 20, 109, 79, 100, 50, 5);
        Assert.Equal(0, Run(second, opcode));
        Assert.Empty(second.Log);
    }

    private static int Run(CinemaKit kit, int opcode) => opcode switch
    {
        0x79 => kit.Scene.ScrollLeft(),
        0x7A => kit.Scene.ScrollRight(),
        0x7B => kit.Scene.ScrollUp(),
        0x7C => kit.Scene.ScrollDown(),
        0x7E => kit.Scene.ScrollLayersLeft(),
        _ => kit.Scene.ScrollLayersRight(),
    };

    [Theory]
    [InlineData(0x79, 0x1D000Cu)]
    [InlineData(0x7A, 0x1E000Cu)]
    public void TheHorizontalScrollsCheckTheTwoPrivateSurfacesBeforeMakingSubSurfaces(int opcode, uint code)
    {
        var kit = Scene(opcode, 1, 2, 10, 20, 109, 79, 100, 50, 5);
        kit.Video.FailCreate = n => n == 2;
        Assert.Equal(0, Run(kit, opcode));
        Assert.Equal(["create 0,0,319,199 -> 2", "create 0,0,319,199 -> -1"], kit.Log);
        Assert.Equal(code, kit.Movie.LastError);
    }

    [Theory]
    [InlineData(0x7B, 0x1F000Cu)]
    [InlineData(0x7C, 0x20000Cu)]
    public void TheVerticalScrollsMakeTheirSubSurfacesBeforeCheckingThePrivateSurfaces(int opcode, uint code)
    {
        var kit = Scene(opcode, 1, 2, 10, 20, 109, 79, 40, 20, 5);
        kit.Video.FailCreate = n => n == 1;
        Assert.Equal(0, Run(kit, opcode));
        Assert.Equal(5, kit.Log.Count);
        Assert.Equal(3, kit.Log.Count(l => l.StartsWith("sub ", StringComparison.Ordinal)));
        Assert.Equal(code, kit.Movie.LastError);
    }

    [Theory]
    [InlineData(0x79, 0x1D000Cu)]
    [InlineData(0x7A, 0x1E000Cu)]
    [InlineData(0x7B, 0x1F000Cu)]
    [InlineData(0x7C, 0x20000Cu)]
    public void ASubSurfaceThatCannotBeMadeReportsTheSurfaceCode(int opcode, uint code)
    {
        var kit = Scene(opcode, 1, 2, 10, 20, 109, 79, 40, 20, 5);
        kit.Video.FailSub = n => n == 2;
        Assert.Equal(0, Run(kit, opcode));
        Assert.Equal(code, kit.Movie.LastError);
        Assert.DoesNotContain(kit.Log, l => l.StartsWith("read", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0x79, 1, 0x1D0009u)]
    [InlineData(0x79, 2, 0x1D0009u)]
    [InlineData(0x7A, 1, 0x1E0009u)]
    [InlineData(0x7B, 2, 0x1F0009u)]
    [InlineData(0x7C, 1, 0x200009u)]
    public void AMissingPictureReportsTheLoadCodeAndLeavesTheSurfacesAsTheyAre(int opcode, int missing, uint code)
    {
        var kit = Scene(opcode, 1, 2, 10, 20, 109, 79, 40, 20, 5);
        kit.Host.Stills.Remove(missing);
        Assert.Equal(0, Run(kit, opcode));
        Assert.Equal(code, kit.Movie.LastError);
        Assert.DoesNotContain(kit.Log, l => l.StartsWith("release", StringComparison.Ordinal));
        Assert.DoesNotContain(kit.Log, l => l == "flip");
    }

    [Theory]
    [InlineData(0x79, 0x1D000Au)]
    [InlineData(0x7A, 0x1E000Au)]
    [InlineData(0x7B, 0x1F000Au)]
    [InlineData(0x7C, 0x20000Au)]
    public void TheKeyboardStoppingAScrollGivesAllFiveSurfacesBackAndReports(int opcode, uint code)
    {
        var kit = Scene(opcode, 1, 2, 10, 20, 109, 79, 40, 20, 5);
        kit.Host.StopAfterPolls = 1;
        Assert.Equal(0, Run(kit, opcode));
        Assert.Equal(["release 6", "release 5", "release 4", "release 3", "release 2"], kit.Log.TakeLast(5));
        Assert.Equal(1, kit.Log.Count(l => l == "flip"));
        Assert.Equal(code, kit.Movie.LastError);
    }

    [Fact]
    public void AScrollThatRunsOverItsBudgetJustEndsWithoutTouchingTheLateCounters()
    {
        var kit = Scene(0x79, 1, 2, 10, 20, 109, 79, 100, 50, 1);
        Assert.Equal(1, kit.Scene.ScrollLeft());
        Assert.Equal(3, kit.Host.Polls);
        Assert.False(kit.State.Late);
        Assert.Equal((ushort)0, kit.State.StillLateTicks);
    }

    [Fact]
    public void AScrollWaitsOutItsBudgetPollingTheKeyboardAndCanBeStoppedThere()
    {
        var kit = Scene(0x79, 1, 2, 10, 20, 109, 79, 100, 50, 9);
        kit.Host.StopAfterPolls = 4;
        Assert.Equal(0, kit.Scene.ScrollLeft());
        Assert.Equal(0x1D000Au, kit.Movie.LastError);
        Assert.Equal(["release 6", "release 5", "release 4", "release 3", "release 2"], kit.Log.TakeLast(5));
    }

    [Fact]
    public void AStepOfZeroIsADivideError()
    {
        var kit = Scene(0x79, 1, 2, 10, 20, 109, 79, 100, 0, 5);
        Assert.Throws<DivideByZeroException>(() => kit.Scene.ScrollLeft());
    }

    // ---- the layered scrolls ---------------------------------------------------------------------------------------------------------

    private static CinemaKit Layers(int opcode, int total, int step, int pan, int budget) =>
        Scene(opcode, 1, 2, 3, 4, 10, 20, 109, 79, total, step, pan, budget);

    [Fact]
    public void ScrollLayersLeftScrollsThePictureOutAndPansTheTwoOtherPicturesAcrossTheWindow()
    {
        var kit = Layers(0x7E, 100, 50, 10, 5);
        Assert.Equal(1, kit.Scene.ScrollLayersLeft());
        Assert.Equal(
            [
                "create 0,0,319,199 -> 2", "create 0,0,319,199 -> 3",
                "sub 1 10,20,109,79 -> 4", "sub 1 10,20,109,79 -> 5", "sub 1 109,20,109,79 -> 6", "sub 2 0,0,319,199 -> 7",
                "read still 1", "draw 7 0,0 flags 0 bitmap 11 frame 0", "draw 5 10,20 flags 0 bitmap 11 frame 0",
                "read still 2", "draw 3 0,0 flags 0 bitmap 22 frame 0",
                "read still 3", "read still 4",
                "draw 4 0,20 flags 0 bitmap 33 frame 0",
                "copy 1 0",
                "right 5 59", "left 6 59", "left 7 50", "copy 7 5", "copy 3 6",
                "draw 4 -10,20 flags 0 bitmap 33 frame 0", "draw 4 310,20 flags 0 bitmap 44 frame 0", "flip",
                "right 5 10", "left 6 10", "left 7 99", "copy 7 5", "copy 3 6",
                "draw 4 -20,20 flags 0 bitmap 33 frame 0", "draw 4 300,20 flags 0 bitmap 44 frame 0", "flip",
                "release 7", "release 6", "release 5", "release 4", "release 3", "release 2",
            ],
            kit.Log);
        Assert.Equal(5, kit.Host.Polls);
    }

    [Fact]
    public void ScrollLayersRightIsTheMirrorOfScrollLayersLeft()
    {
        var kit = Layers(0x7F, 100, 50, 10, 5);
        Assert.Equal(1, kit.Scene.ScrollLayersRight());
        Assert.Equal(
            [
                "create 0,0,319,199 -> 2", "create 0,0,319,199 -> 3",
                "sub 1 10,20,109,79 -> 4", "sub 1 10,20,10,79 -> 5", "sub 1 10,20,109,79 -> 6", "sub 3 0,0,319,199 -> 7",
                "read still 1", "draw 2 0,0 flags 0 bitmap 11 frame 0", "draw 6 10,20 flags 0 bitmap 11 frame 0",
                "read still 2", "draw 7 0,0 flags 0 bitmap 22 frame 0", "left 7 109",
                "read still 3", "read still 4",
                "draw 4 0,20 flags 0 bitmap 33 frame 0",
                "copy 1 0",
                "right 5 60", "left 6 60", "left 7 59", "copy 2 6", "copy 7 5",
                "draw 4 10,20 flags 0 bitmap 33 frame 0", "draw 4 -310,20 flags 0 bitmap 44 frame 0", "flip",
                "right 5 109", "left 6 109", "left 7 10", "copy 2 6", "copy 7 5",
                "draw 4 20,20 flags 0 bitmap 33 frame 0", "draw 4 -300,20 flags 0 bitmap 44 frame 0", "flip",
                "release 7", "release 6", "release 5", "release 4", "release 3", "release 2",
            ],
            kit.Log);
    }

    [Theory]
    [InlineData(0x7E)]
    [InlineData(0x7F)]
    public void ALayeredScrollWithAStepOfZeroKeepsTheEdgesStillAndMovesOnlyThePanByOne(int opcode)
    {
        var kit = Layers(opcode, 3, 0, 1, 0);
        Assert.Equal(1, Run(kit, opcode));
        Assert.Equal(3, kit.Log.Count(l => l == "flip"));
        var rights = kit.Log.Where(l => l.StartsWith("right ", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, rights.Count);
        Assert.Single(rights.Distinct());
    }

    [Theory]
    [InlineData(0x7E)]
    [InlineData(0x7F)]
    public void ALayeredScrollWithAPictureIdOfZeroInTheFirstTwoReturnsZeroWithNoWork(int opcode)
    {
        var kit = Scene(opcode, 0, 2, 3, 4, 10, 20, 109, 79, 100, 50, 10, 5);
        Assert.Equal(0, Run(kit, opcode));
        Assert.Empty(kit.Log);
        var third = Scene(opcode, 1, 2, 0, 0, 10, 20, 109, 79, 100, 50, 10, 5);
        Assert.Equal(0, Run(third, opcode));
        Assert.True(third.Log.Count > 0);
        Assert.Equal(opcode == 0x7E ? 0x210009u : 0x220009u, third.Movie.LastError);
    }

    [Theory]
    [InlineData(0x7E, 1, 0x21000Cu)]
    [InlineData(0x7F, 1, 0x1E000Cu)]
    public void ALayeredScrollThatCannotMakeASubSurfaceReportsAndGivesTheRestBack(int opcode, int fail, uint code)
    {
        var kit = Layers(opcode, 100, 50, 10, 5);
        kit.Video.FailSub = n => n == fail + 1;
        Assert.Equal(0, Run(kit, opcode));
        Assert.Equal(code, kit.Movie.LastError);
        // the surfaces made are released (not the failed one), in the order of the common exit
        Assert.DoesNotContain(kit.Log, l => l.StartsWith("read", StringComparison.Ordinal));
        Assert.Equal(["release 2", "release 3", "release 4", "release 5", "release 6"], kit.Log.Where(l => l.StartsWith("release", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(0x7E, 1, 0x210009u)]
    [InlineData(0x7E, 2, 0x210009u)]
    [InlineData(0x7E, 3, 0x210009u)]
    [InlineData(0x7E, 4, 0x210009u)]
    [InlineData(0x7F, 1, 0x220009u)]
    [InlineData(0x7F, 2, 0x220009u)]
    [InlineData(0x7F, 3, 0x220009u)]
    [InlineData(0x7F, 4, 0x220009u)]
    public void AMissingPictureInALayeredScrollReportsTheLoadCodeAndGivesAllSurfacesBack(int opcode, int missing, uint code)
    {
        var kit = Layers(opcode, 100, 50, 10, 5);
        kit.Host.Stills.Remove(missing);
        Assert.Equal(0, Run(kit, opcode));
        Assert.Equal(code, kit.Movie.LastError);
        Assert.Equal(
            ["release 2", "release 3", "release 4", "release 5", "release 6", "release 7"],
            kit.Log.Where(l => l.StartsWith("release", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(0x7E, 0x21000Au)]
    [InlineData(0x7F, 0x22000Au)]
    public void TheKeyboardStoppingALayeredScrollInItsLoopReportsTheLoopCode(int opcode, uint code)
    {
        var kit = Layers(opcode, 100, 50, 10, 5);
        kit.Host.StopAfterPolls = 1;
        Assert.Equal(0, Run(kit, opcode));
        Assert.Equal(code, kit.Movie.LastError);
        Assert.Equal(["release 2", "release 3", "release 4", "release 5", "release 6", "release 7"], kit.Log.TakeLast(6));
    }

    [Theory]
    [InlineData(0x7E, 0x21000Au)]
    [InlineData(0x7F, 0x1E000Au)]
    public void TheKeyboardStoppingTheFinalWaitOfALayeredScrollReportsTheTailCode(int opcode, uint code)
    {
        var kit = Layers(opcode, 100, 50, 10, 9);
        kit.Host.StopAfterPolls = 4;
        Assert.Equal(0, Run(kit, opcode));
        Assert.Equal(code, kit.Movie.LastError);
        Assert.Equal(["release 7", "release 6", "release 5", "release 4", "release 3", "release 2"], kit.Log.TakeLast(6));
    }

    [Fact]
    public void TheRightLayeredScrollDividesByZeroForAPanStepOfZeroButTheLeftOneUsesOne()
    {
        var right = Layers(0x7F, 100, 50, 0, 5);
        Assert.Throws<DivideByZeroException>(() => right.Scene.ScrollLayersRight());
        var left = Layers(0x7E, 100, 50, 0, 5);
        Assert.Equal(1, left.Scene.ScrollLayersLeft());
        Assert.Contains("draw 4 -1,20 flags 0 bitmap 33 frame 0", left.Log);
    }
}
