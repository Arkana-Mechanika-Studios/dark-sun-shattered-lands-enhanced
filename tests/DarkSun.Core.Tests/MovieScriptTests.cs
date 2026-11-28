using DarkSun.Core.Cinematics;

namespace DarkSun.Core.Tests;

/// <summary>
/// The script interpreter of the cinematic player and the operations of its own module: the run loop and its two passes, the shutdown, the rewind,
/// the waits, the input claim and the divisor helper, as their matched C and symbolic assembly read. The original has no captured case for any of
/// them (NOT REPLAYABLE: the gap audit lists no case for these offsets).
/// </summary>
public sealed class MovieScriptTests
{
    // A script instruction: the opcode in the high byte, twice the length in words (the opcode word included) in the low byte.
    private static int Op(int opcode, int words) => opcode << 8 | words * 2;

    private static byte[] Bytes(params int[] words) => words.SelectMany(w => new[] { (byte)w, (byte)(w >> 8) }).ToArray();

    private static CinemaKit Player()
    {
        var kit = new CinemaKit();
        MovieOperations.Install(kit.Movie, kit.Transition, kit.MovieTransition, kit.Scene);
        return kit;
    }

    [Fact]
    public void ARunInitialisesRegistersTheStreamsRunsTheOperationsAndEndsOnTheEndInstruction()
    {
        var kit = Player();
        // register stream 3 with 7 frames of 200 bytes, wait 2 ticks, end
        kit.Host.Scripts[9] = Bytes(Op(1, 4), 3, 7, 200, Op(6, 2), 2, Op(0, 1));
        Assert.Equal(1, kit.Movie.Run(9));
        Assert.Equal(["queue", "register", "frequency 3 70"], kit.Log);
        Assert.True(kit.State.Initialised);
        Assert.True(kit.State.StreamRegistered);
        Assert.Equal(1, kit.State.ChunkCount);
        Assert.Equal(200, kit.State.Chunks!.Size(0));
        Assert.Equal(7, kit.State.Chunks.Frames(0));
        Assert.Equal((short)6, kit.State.LastFrame);
        Assert.Equal((short)-1, kit.State.LoadedChunk);
        Assert.Equal(9u, kit.State.StreamResource);
        Assert.Equal(0u, kit.Movie.LastError);
        Assert.Equal(14u, kit.State.ScriptLength);
    }

    [Fact]
    public void TheFirstPassPollsBeforeEveryInstructionAndTheSecondAfterEveryOneButTheEnd()
    {
        var kit = Player();
        kit.Host.Scripts[1] = Bytes(Op(0x7D, 1), Op(0x7D, 1), Op(0, 1));
        Assert.Equal(1, kit.Movie.Run(1));
        // first pass: two instructions and the end; second pass: two instructions
        Assert.Equal(3 + 2, kit.Host.Polls);
    }

    [Fact]
    public void ASecondRunKeepsThePlayerInitialised()
    {
        var kit = Player();
        kit.Host.Scripts[1] = Bytes(Op(0, 1));
        Assert.Equal(1, kit.Movie.Run(1));
        kit.Log.Clear();
        Assert.Equal(1, kit.Movie.Run(1));
        Assert.Empty(kit.Log);
    }

    [Fact]
    public void AnInstructionOfLengthZeroNeverAdvancesSoOnlyTheKeyboardEndsTheRun()
    {
        var kit = Player();
        kit.Host.Scripts[1] = Bytes(Op(0x7D, 0), Op(0, 1));
        kit.Host.StopAfterPolls = 10;
        Assert.Equal(0, kit.Movie.Run(1));
        Assert.Equal(0x36000Au, kit.Movie.LastError);
    }

    [Fact]
    public void ARefusedKeyboardOrTimerEndsTheRunBeforeTheScriptIsLoaded()
    {
        var kit = Player();
        kit.Host.InstallResult = false;
        kit.Host.Scripts[1] = Bytes(Op(0, 1));
        Assert.Equal(0, kit.Movie.Run(1));
        Assert.Equal(0x360000u, kit.Movie.LastError);
        Assert.Equal(0, kit.Host.Polls);
    }

    [Fact]
    public void AMissingOrEmptyScriptReports36000F()
    {
        var kit = Player();
        Assert.Equal(0, kit.Movie.Run(5));
        Assert.Equal(0x36000Fu, kit.Movie.LastError);
        Assert.Null(kit.State.Script);
        kit.Host.Scripts[5] = [];
        Assert.Equal(0, kit.Movie.Run(5));
        Assert.Equal(0x36000Fu, kit.Movie.LastError);
    }

    [Fact]
    public void TheKeyboardStoppingEitherPassReports36000A()
    {
        var first = Player();
        first.Host.Scripts[1] = Bytes(Op(0x7D, 1), Op(0, 1));
        first.Host.StopAfterPolls = 0;
        Assert.Equal(0, first.Movie.Run(1));
        Assert.Equal(0x36000Au, first.Movie.LastError);
        var second = Player();
        second.Host.Scripts[1] = Bytes(Op(0x7D, 1), Op(0, 1));
        second.Host.StopAfterPolls = 2;
        Assert.Equal(0, second.Movie.Run(1));
        Assert.Equal(0x36000Au, second.Movie.LastError);
        Assert.Equal(3, second.Host.Polls);
    }

    [Theory]
    [InlineData(0x8000)]
    [InlineData(0x101)]
    public void ARegisterOperationWithAStreamNumberOutOfRangeEndsTheRunWithNoReport(int stream)
    {
        var kit = Player();
        kit.Host.Scripts[1] = Bytes(Op(1, 4), stream, 3, 100, Op(0, 1));
        Assert.Equal(0, kit.Movie.Run(1));
        Assert.Equal(0u, kit.Movie.LastError);
        Assert.Equal(0, kit.State.ChunkCount);
    }

    [Fact]
    public void AStreamNumberOf0Or256IsAccepted()
    {
        var kit = Player();
        kit.Host.Scripts[1] = Bytes(Op(1, 4), 0x100, 3, 100, Op(1, 4), 0, 4, 50, Op(0, 1));
        Assert.Equal(1, kit.Movie.Run(1));
        Assert.Equal(2, kit.State.ChunkCount);
        Assert.Equal(4, kit.State.Chunks!.Frames(1));
        Assert.Equal(50, kit.State.Chunks.Size(1));
    }

    [Fact]
    public void AnOperationThatAnswersZeroEndsTheRunWith360000OnlyWhenItsEntryIsChecked()
    {
        var kit = Player();
        kit.Host.Scripts[1] = Bytes(Op(0x20, 1), Op(0x21, 1), Op(0, 1));
        var calls = new List<int>();
        kit.Movie.Operations[0x20] = new MovieOperation(() => { calls.Add(0x20); return 0; }, Checked: false);
        kit.Movie.Operations[0x21] = new MovieOperation(() => { calls.Add(0x21); return 0; });
        Assert.Equal(0, kit.Movie.Run(1));
        Assert.Equal([0x20, 0x21], calls);
        Assert.Equal(0x360000u, kit.Movie.LastError);
        // no poll after the failed checked operation: first pass 3, second pass 1 (after the unchecked one)
        Assert.Equal(4, kit.Host.Polls);
    }

    [Fact]
    public void AnOperationSeesTheScriptPositionOfItsOwnInstruction()
    {
        var kit = Player();
        kit.Host.Scripts[1] = Bytes(Op(0x7D, 2), 0x1234, Op(0x20, 3), 7, 8, Op(0, 1));
        var seen = new List<int>();
        kit.Movie.Operations[0x20] = new MovieOperation(() =>
        {
            seen.Add(kit.State.ScriptPointer);
            seen.Add(kit.Movie.ReadScriptWord((ushort)(kit.State.ScriptPointer + 2)));
            return 1;
        });
        Assert.Equal(1, kit.Movie.Run(1));
        Assert.Equal([2, 8], seen);
    }

    [Fact]
    public void TheShutdownStopsTheTimerAndFreesTheBuffers()
    {
        var kit = Player();
        kit.Host.Scripts[1] = Bytes(Op(0, 1));
        kit.Movie.Run(1);
        kit.State.Stills[2] = [1];
        kit.Log.Clear();
        Assert.Equal(1, kit.Movie.Shutdown());
        Assert.Equal(["stop cycles", "stop 3", "release timer 3", "remove queue"], kit.Log);
        Assert.False(kit.State.Initialised);
        Assert.Null(kit.State.Chunks);
        Assert.Null(kit.State.Buffer);
        Assert.Null(kit.State.Script);
        Assert.All(kit.State.Stills, s => Assert.Null(s));
    }

    [Fact]
    public void TheShutdownOfAPlayerWithNoTimerLeavesTheTimerAlone()
    {
        var kit = Player();
        kit.State.TimerHandle = 0xFFFF;
        Assert.Equal(1, kit.Movie.Shutdown());
        Assert.Equal(["remove queue"], kit.Log);
    }

    [Fact]
    public void TheRewindResetsTheStreamToItsFirstChunk()
    {
        var kit = Player();
        kit.Movie.Initialize();
        kit.State.Chunks!.Set(0, 500, 12);
        kit.State.Ticks = 99;
        kit.State.FrameNumber = 40;
        kit.State.CurrentChunk = 3;
        kit.State.LoadedChunk = 3;
        kit.State.FirstFrame = 30;
        kit.State.LastFrame = 41;
        kit.State.StreamOffset = 4000;
        kit.State.EndOfChunk = true;
        Assert.Equal(1, kit.Movie.Rewind());
        Assert.Equal((ushort)0, kit.State.Ticks);
        Assert.Equal((short)0, kit.State.FrameNumber);
        Assert.Equal((short)0, kit.State.CurrentChunk);
        Assert.Equal((short)-1, kit.State.LoadedChunk);
        Assert.Equal((short)0, kit.State.FirstFrame);
        Assert.Equal((short)11, kit.State.LastFrame);
        Assert.Equal(0u, kit.State.StreamOffset);
        Assert.True(kit.State.PlayFlag);
        Assert.False(kit.State.EndOfChunk);
    }

    [Fact]
    public void TheRewindOfAnEmptyFirstChunkLeavesTheLastFrameAtMinusOne()
    {
        var kit = Player();
        kit.Movie.Initialize();
        kit.Movie.Rewind();
        Assert.Equal((short)-1, kit.State.LastFrame);
    }

    [Fact]
    public void TheWaitOperationWaitsOneTickAtATimeAndDoesNotPoll()
    {
        var kit = Player().WithScript(Op(6, 2), 3);
        kit.State.LastTick = 0;
        Assert.Equal(1, kit.Movie.WaitTicks());
        Assert.Equal(3, kit.Host.Awaited);
        Assert.Equal(0, kit.Host.Polls);
        Assert.Equal((ushort)3, kit.State.LastTick);
        Assert.Equal((ushort)0, kit.State.LateTicks);
    }

    [Fact]
    public void AWaitThatFindsMoreThanOneTickAtOnceAddsThemToTheLateCount()
    {
        var kit = Player().WithScript(Op(6, 2), 2);
        kit.Host.TicksPerPoll = 4;
        Assert.Equal(1, kit.Movie.WaitTicks());
        Assert.Equal((ushort)8, kit.State.LastTick);
        Assert.Equal((ushort)4, kit.State.LateTicks);
    }

    [Fact]
    public void AWaitOfNoTicksReturnsAtOnce()
    {
        var kit = Player().WithScript(Op(6, 2), 0);
        Assert.Equal(1, kit.Movie.WaitTicks());
        Assert.Equal(0, kit.Host.Awaited);
        Assert.Equal((ushort)0, kit.State.LateTicks);
    }

    [Fact]
    public void TheWaitWithABackgroundFillsTheHiddenPageShowsItAndWaitsPollingForTicks()
    {
        var kit = Player().WithScript(Op(8, 3), 7, 2);
        Assert.Equal(1, kit.Movie.WaitWithBackground());
        Assert.Equal(["fill 1 7", "flip"], kit.Log);
        Assert.Equal(2, kit.Host.Polls);
        Assert.Equal((ushort)2, kit.State.LastTick);
    }

    [Fact]
    public void TheWaitWithABackgroundStopsWhenTheKeyboardSaysSo()
    {
        var kit = Player().WithScript(Op(8, 3), 7, 2);
        kit.Host.StopAfterPolls = 0;
        Assert.Equal(0, kit.Movie.WaitWithBackground());
        Assert.Equal(0xC000Au, kit.Movie.LastError);
    }

    [Fact]
    public void TheWaitWithABackgroundCountsLateTicks()
    {
        var kit = Player().WithScript(Op(8, 3), 7, 1);
        kit.Host.TicksPerPoll = 3;
        Assert.Equal(1, kit.Movie.WaitWithBackground());
        Assert.Equal((ushort)3, kit.State.LateTicks);
    }

    [Fact]
    public void TheInputClaimIsTakenOnceAndAnsweredOne()
    {
        var kit = Player();
        Assert.Equal(1, kit.Movie.ClaimInput());
        Assert.True(kit.State.InputClaimed);
        Assert.Equal(1, kit.Movie.ClaimInput());
        Assert.True(kit.State.InputClaimed);
    }

    [Theory]
    [InlineData(5, 20, 5)]
    [InlineData(6, 20, 5)]
    [InlineData(7, 20, 5)]
    [InlineData(8, 20, 10)]
    [InlineData(12, 20, 10)]
    [InlineData(15, 20, 10)]
    [InlineData(20, 20, 20)]
    [InlineData(21, 20, -1)]
    [InlineData(1, 20, 1)]
    [InlineData(3, 7, 1)]
    [InlineData(4, 7, 1)]
    [InlineData(5, 7, 7)]
    [InlineData(9, 36, 9)]
    [InlineData(11, 36, 12)]
    [InlineData(10, 36, 9)]
    public void TheNearestDivisorIsFoundBelowOrAboveAndTiesGoToTheLowerOne(int wanted, int total, int expected)
    {
        Assert.Equal((short)expected, Movie.NearestDivisor((short)wanted, (short)total));
    }

    [Fact]
    public void TheNearestDivisorOfZeroDividesByZero()
    {
        Assert.Throws<DivideByZeroException>(() => Movie.NearestDivisor(0, 20));
    }

    [Fact]
    public void TheOperationTableHoldsTheFortyEightLiveOpcodes()
    {
        var kit = Player();
        var live = Enumerable.Range(0, Movie.OperationCount).Where(i => kit.Movie.Operations[i] is not null).ToList();
        Assert.Equal(48, live.Count);
        Assert.Equal([0x03, 0x04, 0x05, 0x06, 0x07, 0x08], live.Take(6));
        Assert.False(kit.Movie.Operations[0x04]!.Value.Checked);
        Assert.False(kit.Movie.Operations[0x14]!.Value.Checked);
        Assert.Equal(46, live.Count(i => kit.Movie.Operations[i]!.Value.Checked));
        Assert.Null(kit.Movie.Operations[0x01]);
        Assert.Null(kit.Movie.Operations[0x7D]);
        Assert.Null(kit.Movie.Operations[0x00]);
    }

    [Theory]
    [InlineData(0x64)]
    [InlineData(0x67)]
    public void TheTwoSoundCueOperationsNeedTheSoundRulesAPlayerWithoutThemRefuses(int opcode)
    {
        var kit = Player();
        Assert.Throws<InvalidOperationException>(() => kit.Movie.Operations[opcode]!.Value.Handler());
    }
}
