using DarkSun.Core.Cinematics;

namespace DarkSun.Core.Tests;

/// <summary>
/// The palette, sound and still-picture operations of the cinematic script (Movie.Palette, Movie.Sound, Movie.Stills): the behaviour of the ported
/// routines as their matched C reads. The original has no captured case for any of them (NOT REPLAYABLE: the gap audit lists no case for these
/// offsets). Operands follow the opcode word, so the script position stays at word 0 and the operands are words 1, 2, ...
/// </summary>
public sealed class MovieOperationsTests
{
    private static CinemaKit Scripted(params int[] words) => new CinemaKit().WithScript(words);

    // ---- palette -------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void SetStagedColourStoresRedGreenAndBlueByIndex()
    {
        var kit = Scripted(0x1406, 0x0A11, 0x2233);
        Assert.Equal(1, kit.Movie.SetStagedColour());
        var staged = kit.State.StagedPalette;
        Assert.Equal([0x11, 0x22, 0x33], staged.Skip(10 * 3).Take(3));
        Assert.Equal(3, staged.Count(b => b != 0));
    }

    [Fact]
    public void SetStagedColourReachesTheLastIndex()
    {
        var kit = Scripted(0x1406, 0xFF01, 0x0203);
        kit.Movie.SetStagedColour();
        Assert.Equal([1, 2, 3], kit.State.StagedPalette.Skip(255 * 3));
    }

    [Fact]
    public void CommitWritesTheWholeStagedPaletteFromColourZero()
    {
        var kit = Scripted(0x1502);
        Assert.Equal(1, kit.Movie.CommitStagedPalette());
        Assert.Equal(["palette 768 0 256"], kit.Log);
    }

    [Fact]
    public void LoadPaletteOperationLoadsTheResourceOfItsOperandAndRefusesZero()
    {
        var kit = Scripted(0x1604, 5);
        kit.Host.Palettes[5] = new byte[768];
        Assert.Equal(1, kit.Movie.LoadPaletteOperation());
        Assert.Equal(["palette 768 0 256"], kit.Log);
        var none = Scripted(0x1604, 0);
        Assert.Equal(0, none.Movie.LoadPaletteOperation());
        Assert.Empty(none.Log);
    }

    [Fact]
    public void LoadPaletteOperationOfAnUnknownResourceDoesNothingButAnswersOne()
    {
        var kit = Scripted(0x1604, 9);
        Assert.Equal(1, kit.Movie.LoadPaletteOperation());
        Assert.Empty(kit.Log);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(0xFFFF, 1)]
    public void RequireOperandRefusesOnlyZero(int operand, int answer)
    {
        Assert.Equal(answer, Scripted(0x1704, operand).Movie.RequireOperand());
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 0, 1)]
    [InlineData(0, 1, 1)]
    [InlineData(5, 5, 1)]
    public void RequireEitherOperandRefusesOnlyWhenBothAreZero(int first, int second, int answer)
    {
        Assert.Equal(answer, Scripted(0x1806, first, second).Movie.RequireEitherOperand());
    }

    [Fact]
    public void StartingAColourCycleDefinesItEnablesItAndStartsTheTimerOnce()
    {
        var kit = Scripted(0x190A, 2, 16, 31, 700);
        kit.State.TimerHandle = 4;
        Assert.Equal(1, kit.Movie.StartColorCycleOperation());
        Assert.Equal(["cycle 2 16 16 700", "enable cycle 2", "start 4"], kit.Log);
        Assert.True(kit.State.ColorCycling);
        kit.Log.Clear();
        Assert.Equal(1, kit.Movie.StartColorCycleOperation());
        Assert.Equal(["cycle 2 16 16 700", "enable cycle 2"], kit.Log);
    }

    [Theory]
    [InlineData(16, 0, 10)]
    [InlineData(0, 256, 10)]
    [InlineData(0, 10, 256)]
    public void StartingAColourCycleRefusesASlotAbove15OrAColourAbove255(int slot, int first, int last)
    {
        var kit = Scripted(0x190A, slot, first, last, 1);
        Assert.Equal(0, kit.Movie.StartColorCycleOperation());
        Assert.Empty(kit.Log);
        Assert.False(kit.State.ColorCycling);
    }

    [Fact]
    public void ALastColourBelowTheFirstGivesANonPositiveCount()
    {
        var kit = Scripted(0x190A, 0, 20, 10, 1);
        kit.Movie.StartColorCycleOperation();
        Assert.Equal("cycle 0 20 -9 1", kit.Log[0]);
    }

    [Fact]
    public void StoppingAColourCycleDisablesItAndClearsTheFlag()
    {
        var kit = Scripted(0x1A04, 15);
        kit.State.ColorCycling = true;
        Assert.Equal(1, kit.Movie.StopColorCycleOperation());
        Assert.Equal(["disable cycle 15"], kit.Log);
        Assert.False(kit.State.ColorCycling);
        var bad = Scripted(0x1A04, 16);
        bad.State.ColorCycling = true;
        Assert.Equal(0, bad.Movie.StopColorCycleOperation());
        Assert.True(bad.State.ColorCycling);
    }

    [Fact]
    public void StoppingEveryColourCycleStopsTheTimerAndClearsTheFlag()
    {
        var kit = Scripted(0x1B02);
        kit.State.TimerHandle = 6;
        kit.State.ColorCycling = true;
        Assert.Equal(1, kit.Movie.StopAllColorCycles());
        Assert.Equal(["stop cycles", "stop 6"], kit.Log);
        Assert.False(kit.State.ColorCycling);
    }

    // ---- sound ---------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheFadeOperationsRampTheMusicWithModes0x32And0x33()
    {
        var kit = Scripted(0x6504, 5000);
        Assert.Equal(1, kit.Movie.FadeMusicOut());
        Assert.Equal(1, kit.Movie.FadeMusicIn());
        Assert.Equal(["fade 5000 50", "fade 5000 51"], kit.Log);
    }

    [Fact]
    public void TheFadeTimeIsASignedWord()
    {
        var kit = Scripted(0x6504, 0xFFFF);
        kit.Movie.FadeMusicOut();
        Assert.Equal(["fade -1 50"], kit.Log);
    }

    // ---- stills --------------------------------------------------------------------------------------------------------------------------

    private static CinemaKit WithStill(int slot, int id, params int[] words)
    {
        var kit = Scripted(words);
        kit.Host.Stills[id] = [(byte)(id + 1)];
        return kit;
    }

    [Fact]
    public void LoadingAStillKeepsThePictureInItsSlotAndWaitsOutTwoTicks()
    {
        var kit = WithStill(1, 7, 0x2806, 1, 7);
        Assert.Equal(1, kit.Movie.LoadStill());
        Assert.Equal(["read still 7"], kit.Log);
        Assert.Equal([8], kit.State.Stills[1]);
        Assert.Equal(2, kit.Host.Polls);
        Assert.False(kit.State.Late);
    }

    [Fact]
    public void LoadingAStillThatTookLongerThanTwoTicksSetsTheLateFlag()
    {
        var kit = WithStill(0, 3, 0x2806, 0, 3);
        kit.Host.TicksPerPoll = 5;
        Assert.Equal(1, kit.Movie.LoadStill());
        Assert.True(kit.State.Late);
        Assert.Equal((ushort)(5 - 2), kit.State.StillLateTicks);
        Assert.Equal(1, kit.Host.Polls);
    }

    [Theory]
    [InlineData(5, 0xD0008u)]
    [InlineData(0xFFFF, 0xD0008u)]
    public void LoadingIntoASlotBeyondTheFiveReports0xD0008(int slot, uint code)
    {
        var kit = WithStill(0, 3, 0x2806, slot, 3);
        Assert.Equal(0, kit.Movie.LoadStill());
        Assert.Equal(code, kit.Movie.LastError);
        Assert.Empty(kit.Log);
    }

    [Fact]
    public void LoadingIntoASlotInUseReportsAndKeepsTheOldPicture()
    {
        var kit = WithStill(0, 3, 0x2806, 2, 3);
        kit.State.Stills[2] = [99];
        Assert.Equal(0, kit.Movie.LoadStill());
        Assert.Equal(0xD000Eu, kit.Movie.LastError);
        Assert.Equal([99], kit.State.Stills[2]);
    }

    [Fact]
    public void LoadingAMissingPictureReports0xD0009()
    {
        var kit = Scripted(0x2806, 0, 77);
        Assert.Equal(0, kit.Movie.LoadStill());
        Assert.Equal(0xD0009u, kit.Movie.LastError);
        Assert.Null(kit.State.Stills[0]);
    }

    [Fact]
    public void ALoadStoppedByTheKeyboardAtItsFirstPollReports0xD000A()
    {
        var kit = WithStill(0, 3, 0x2806, 0, 3);
        kit.Host.StopAfterPolls = 0;
        Assert.Equal(0, kit.Movie.LoadStill());
        Assert.Equal(0xD000Au, kit.Movie.LastError);
    }

    [Fact]
    public void ALoadStoppedWhileWaitingForItsSecondTickReports0xD000A()
    {
        var kit = WithStill(0, 3, 0x2806, 0, 3);
        kit.Host.StopAfterPolls = 1;
        Assert.Equal(0, kit.Movie.LoadStill());
        Assert.Equal(0xD000Au, kit.Movie.LastError);
    }

    [Fact]
    public void ReleasingAStillClearsItsSlotAndWaitsOutTwoTicks()
    {
        var kit = Scripted(0x2904, 4);
        kit.State.Stills[4] = [1];
        Assert.Equal(1, kit.Movie.ReleaseStill());
        Assert.Null(kit.State.Stills[4]);
        Assert.Equal(2, kit.Host.Polls);
        Assert.Equal(1, Scripted(0x2904, 4).Movie.ReleaseStill());
    }

    [Fact]
    public void ReleasingFromASlotBeyondTheFiveReports0xE0008()
    {
        var kit = Scripted(0x2904, 5);
        Assert.Equal(0, kit.Movie.ReleaseStill());
        Assert.Equal(0xE0008u, kit.Movie.LastError);
    }

    [Fact]
    public void AReleaseStoppedAtItsFirstPollReports0xE000AButInItsWaitLoopTheLoadersCode0xD000A()
    {
        var first = Scripted(0x2904, 0);
        first.Host.StopAfterPolls = 0;
        Assert.Equal(0, first.Movie.ReleaseStill());
        Assert.Equal(0xE000Au, first.Movie.LastError);
        var loop = Scripted(0x2904, 0);
        loop.Host.StopAfterPolls = 1;
        Assert.Equal(0, loop.Movie.ReleaseStill());
        Assert.Equal(0xD000Au, loop.Movie.LastError);
    }

    [Fact]
    public void DrawingAStillDrawsFrameZeroOnTheHiddenPageAtThePosition()
    {
        var kit = Scripted(0x2A08, 3, 10, 0xFFF6);
        kit.State.Stills[3] = [42];
        Assert.Equal(1, kit.Movie.DrawStill());
        Assert.Equal(["draw 1 10,-10 flags 0 bitmap 42 frame 0"], kit.Log);
        Assert.Equal(2, kit.Host.Polls);
    }

    [Fact]
    public void DrawingFromABadOrEmptySlotReportsWithoutDrawing()
    {
        var bad = Scripted(0x2A08, 6, 0, 0);
        Assert.Equal(0, bad.Movie.DrawStill());
        Assert.Equal(0xF0008u, bad.Movie.LastError);
        var empty = Scripted(0x2A08, 1, 0, 0);
        Assert.Equal(0, empty.Movie.DrawStill());
        Assert.Equal(0xF000Bu, empty.Movie.LastError);
        Assert.Empty(empty.Log);
    }

    [Fact]
    public void ADrawStoppedAtItsFirstPollReports0xF000A()
    {
        var kit = Scripted(0x2A08, 1, 0, 0);
        kit.State.Stills[1] = [1];
        kit.Host.StopAfterPolls = 0;
        Assert.Equal(0, kit.Movie.DrawStill());
        Assert.Equal(0xF000Au, kit.Movie.LastError);
        Assert.Single(kit.Log);
    }
}
