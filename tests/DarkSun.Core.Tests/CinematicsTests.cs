using DarkSun.Core.Cinematics;

namespace DarkSun.Core.Tests;

/// <summary>
/// The cinematic player (Movie): the behaviour of the ported routines as their matched C and symbolic assembly read; the original has no captured case
/// for any of them (NOT REPLAYABLE: the gap audit lists no case for these offsets).
/// </summary>
public sealed class CinematicsTests
{
    private sealed class Host(MovieState state) : IMovieHost
    {
        public List<string> Calls { get; } = [];
        public Queue<int> Events { get; } = new();
        public bool InstallResult { get; set; } = true;
        public ushort TimerResult { get; set; } = 3;
        public byte[] Stream { get; set; } = [];
        public bool FailRead { get; set; }
        public Dictionary<int, byte[]> Palettes { get; } = [];
        public int PumpedCycles { get; set; }
        public int EventsPerTick { get; set; } = 1;
        public int PollCount { get; private set; }
        public List<(int Surface, int Frame, byte[] Bitmap)> Draws { get; } = [];
        public List<(uint Resource, uint Start, int Length)> Reads { get; } = [];

        public bool InstallInputQueue()
        {
            Calls.Add("queue");
            return InstallResult;
        }

        // Time passes while the movie polls: one tick every EventsPerTick polls (the timer callback of the original).
        public int NextInputEvent()
        {
            PollCount++;
            if (PollCount % EventsPerTick == 0)
            {
                state.Ticks++;
            }
            return Events.Count > 0 ? Events.Dequeue() : 0;
        }

        public ushort RegisterTimer()
        {
            Calls.Add("register");
            return TimerResult;
        }

        public void SetTimerFrequency(ushort handle, int hertz) => Calls.Add($"frequency {handle} {hertz}");

        public void StartTimer(ushort handle) => Calls.Add($"start {handle}");

        public bool ReadStream(uint resource, uint start, Span<byte> destination)
        {
            Reads.Add((resource, start, destination.Length));
            if (FailRead)
            {
                return false;
            }
            Stream.AsSpan((int)start, destination.Length).CopyTo(destination);
            return true;
        }

        public byte[]? ReadPalette(int id) => Palettes.GetValueOrDefault(id);

        public void WritePalette(byte[] colours, int first, int count) => Calls.Add($"palette {colours.Length} {first} {count}");

        public void DrawBitmap(int surface, int x, int y, int flags, byte[] bitmap, int frame)
        {
            Assert.Equal((0, 0, 0), (x, y, flags));
            Draws.Add((surface, frame, bitmap));
        }

        public void PumpColorCycle() => PumpedCycles++;

        public void FlipPages() => Calls.Add("flip");

        public void RemoveInputQueue() => Calls.Add("remove queue");

        public void StopTimer(ushort handle) => Calls.Add($"stop {handle}");

        public void ReleaseTimer(ushort handle) => Calls.Add($"release {handle}");

        public byte[]? ReadScript(uint resource) => null;

        public byte[]? ReadStill(int id) => null;

        public (byte Red, byte Green, byte Blue) ReadPaletteEntry(int index) => (0, 0, 0);

        public void WritePaletteEntry(int index, byte red, byte green, byte blue)
        {
        }

        public void StartColorCycle(int slot, int first, int count, int rate)
        {
        }

        public void EnableColorCycle(int slot)
        {
        }

        public void DisableColorCycle(int slot)
        {
        }

        public void StopColorCycles()
        {
        }

        public void FadeSequence(int milliseconds, int mode)
        {
        }

        public void AwaitTimer()
        {
        }

        public void FillSurface(int surface, int colour)
        {
        }
    }

    private static (MovieState State, Host Host, Movie Movie) Player()
    {
        var state = new MovieState();
        var host = new Host(state);
        return (state, host, new Movie(state, host));
    }

    // A player that has been initialised with a stream of the given chunks registered (size, frames), the stream bytes being 0, 1, 2, ... mod 251.
    private static (MovieState State, Host Host, Movie Movie) Playing(params (ushort Size, ushort Frames)[] chunks)
    {
        var (state, host, movie) = Player();
        Assert.Equal(1, movie.Initialize());
        for (var i = 0; i < chunks.Length; i++)
        {
            state.Chunks!.Set(i, chunks[i].Size, chunks[i].Frames);
        }
        state.ChunkCount = (short)chunks.Length;
        state.StreamRegistered = true;
        state.StreamResource = 77;
        state.LoadedChunk = -1;
        state.LastFrame = (short)(chunks[0].Frames - 1);
        host.Stream = Enumerable.Range(0, chunks.Sum(c => c.Size)).Select(i => (byte)(i % 251)).ToArray();
        return (state, host, movie);
    }

    [Fact]
    public void TheErrorHookAnswersZeroAndRemembersTheCode()
    {
        var (_, _, movie) = Player();
        Assert.Equal(0, movie.ReportError(0x20007));
        Assert.Equal(0x20007u, movie.LastError);
        Assert.Equal(0, movie.ReportError(0));
    }

    [Fact]
    public void ReleasingTheInputClearsOnlyAHeldClaim()
    {
        var (state, _, movie) = Player();
        movie.ReleaseInput();
        Assert.False(state.InputClaimed);
        state.InputClaimed = true;
        movie.ReleaseInput();
        Assert.False(state.InputClaimed);
    }

    [Theory]
    [InlineData(-1, 0, 0x380010u)]
    [InlineData(1, 0, 0x38000Au)]
    [InlineData(0, 1, 0u)]
    [InlineData(2, 1, 0u)]
    [InlineData(0x7F, 1, 0u)]
    public void ThePollStopsOnAKeyPressOrAMissingQueue(int eventCode, int answer, uint error)
    {
        var (_, host, movie) = Player();
        host.Events.Enqueue(eventCode);
        Assert.Equal(answer, movie.Poll());
        Assert.Equal(error, movie.LastError);
    }

    [Fact]
    public void ScriptWordsPastTheLengthReadAsZeroAndThePositionEqualToItIsRead()
    {
        var (state, _, movie) = Player();
        state.Script = [0x0105, 0x0201, 0x0003];
        state.ScriptLength = 2;
        Assert.Equal(0x0105, movie.ReadScriptWord(0));
        Assert.Equal(0x0003, movie.ReadScriptWord(2));        // "greater than": the position equal to the length is read
        Assert.Equal(0, movie.ReadScriptWord(3));
        Assert.Equal(0, movie.ReadScriptWord(0x10000));
    }

    [Fact]
    public void AScriptPositionPastTheArrayReadsZeroAndTheWordAddressWrapsAtSixteenBits()
    {
        var (state, _, movie) = Player();
        state.Script = [7, 8, 9];
        state.ScriptLength = 0xFFFF;
        Assert.Equal(0, movie.ReadScriptWord(10));
        Assert.Equal(8, movie.ReadScriptWord(0x8001));         // (0x8001 << 1) wraps to 2: word 1
        Assert.Equal(0, new Movie(new MovieState(), new Host(state)).ReadScriptWord(0));    // no script loaded
    }

    [Fact]
    public void ThePaletteIsWrittenWhole()
    {
        var (_, host, movie) = Player();
        host.Palettes[4] = new byte[768];
        movie.LoadPalette(4);
        movie.LoadPalette(5);
        Assert.Equal(["palette 768 0 256"], host.Calls);
    }

    [Fact]
    public void ColourCyclingIsPumpedOnlyWhileItRuns()
    {
        var (state, host, movie) = Player();
        movie.PumpColorCycle();
        Assert.Equal(0, host.PumpedCycles);
        state.ColorCycling = true;
        movie.PumpColorCycle();
        movie.PumpColorCycle();
        Assert.Equal(2, host.PumpedCycles);
    }

    [Fact]
    public void InitialisingAllocatesTheBuffersStartsTheTimerAndClearsTheCounters()
    {
        var (state, host, movie) = Player();
        state.Stills[2] = [1];
        state.ChunkCount = 9;
        state.LastTick = 5;
        state.LateTicks = 6;
        state.FrameNumber = 7;
        state.StreamOffset = 8;
        state.PlayFlag = true;
        Assert.Equal(1, movie.Initialize());
        Assert.Equal(["queue", "register", "frequency 3 70"], host.Calls);
        Assert.Equal(MovieState.BufferSize, state.Buffer!.Length);
        Assert.NotNull(state.Chunks);
        Assert.All(state.Stills, still => Assert.Null(still));
        Assert.Equal(3, state.TimerHandle);
        Assert.True(state.Initialised);
        Assert.Equal((0, 0, 0, 0u, false), (state.ChunkCount, (int)state.LastTick, (int)state.FrameNumber, state.StreamOffset, state.PlayFlag));
        Assert.Equal((0, 0), ((int)state.LateTicks, state.LoadedChunk));
    }

    [Fact]
    public void InitialisingStartsTheTimerAtOnceWhenColourCyclingIsOn()
    {
        var (state, host, movie) = Player();
        state.ColorCycling = true;
        Assert.Equal(1, movie.Initialize());
        Assert.Equal(["queue", "register", "frequency 3 70", "start 3"], host.Calls);
    }

    [Fact]
    public void InitialisingFailsWhenTheKeyboardDriverOrTheTimerRefuses()
    {
        var (state, host, movie) = Player();
        host.InstallResult = false;
        Assert.Equal(0, movie.Initialize());
        Assert.Equal(0x10u, movie.LastError);
        Assert.False(state.Initialised);
        Assert.Null(state.Buffer);

        host.InstallResult = true;
        host.TimerResult = 0xFFFF;
        Assert.Equal(0, movie.Initialize());
        Assert.Equal(0xDu, movie.LastError);
        Assert.False(state.Initialised);
        Assert.Equal(0xFFFF, state.TimerHandle);
    }

    [Fact]
    public void FillingRefusesBeforeAStreamIsRegistered()
    {
        var (_, _, movie) = Player();
        Assert.Equal(0, movie.FillBuffer(10));
        Assert.Equal(0x20007u, movie.LastError);
    }

    [Fact]
    public void FillingReadsPiecesAndMarksTheChunkReadWholeWhenTheRequestReachesItsEnd()
    {
        var (state, host, movie) = Playing((100, 2), (60, 1));
        Assert.Equal(1, movie.FillBuffer(30));
        Assert.Equal((0, 100u, 70u, 30u, 30u), (state.LoadedChunk, state.ChunkBytes, state.Remaining, state.Consumed, state.StreamOffset));
        Assert.False(state.EndOfChunk);
        Assert.Equal(1, movie.FillBuffer(70));                  // the request equals what is left
        Assert.True(state.EndOfChunk);
        Assert.Equal((unchecked(0u - 70u), 0u, 100u, 100u), (state.Remaining, state.ChunkBytes, state.Consumed, state.StreamOffset));   // C: 0 minus the 70 read
        Assert.Equal([(77u, 0u, 30), (77u, 30u, 70)], host.Reads);
        Assert.Equal(host.Stream[..100], state.Buffer![..100]);
        Assert.Equal(0, movie.FillBuffer(5));                   // already read whole: nothing, no error
        Assert.Equal(0u, movie.LastError);
        Assert.Equal(2, host.Reads.Count);
    }

    [Fact]
    public void ARequestOfZeroReadsTheRestOfTheChunkAndTheNextChunkStartsAtItsOwnOffset()
    {
        var (state, host, movie) = Playing((100, 2), (60, 1));
        movie.FillBuffer(40);
        Assert.Equal(1, movie.FillBuffer(0));
        Assert.True(state.EndOfChunk);
        Assert.Equal([(77u, 0u, 40), (77u, 40u, 60)], host.Reads);
        state.CurrentChunk = 1;
        state.EndOfChunk = false;
        Assert.Equal(1, movie.FillBuffer(0xFA0));               // more than the chunk holds: all of it
        Assert.Equal((1, 0u, unchecked(0u - 60u), 60u, 160u), (state.LoadedChunk, state.ChunkBytes, state.Remaining, state.Consumed, state.StreamOffset));
        Assert.Equal((77u, 100u, 60), host.Reads[2]);
        Assert.Equal(host.Stream[100..160], state.Buffer![..60]);
    }

    [Fact]
    public void AFailedReadReportsAfterTheChunkWasMarkedWhole()
    {
        var (state, host, movie) = Playing((100, 2));
        host.FailRead = true;
        Assert.Equal(0, movie.FillBuffer(0));
        Assert.Equal(0x2000Fu, movie.LastError);
        Assert.True(state.EndOfChunk);                          // the flags are written before the read
        Assert.Equal((0u, 0u), (state.StreamOffset, state.Consumed));
    }

    [Fact]
    public void DrawingRefusesBeforeAStreamIsRegistered()
    {
        var (_, _, movie) = Player();
        Assert.Equal(0, movie.DrawFrame());
        Assert.Equal(0x90007u, movie.LastError);
    }

    [Fact]
    public void DrawingShowsTheFrameOnTheVisiblePageOnceATickHasPassed()
    {
        var (state, host, movie) = Playing((100, 3));
        state.Ticks = 1;
        Assert.Equal(1, movie.DrawFrame());
        Assert.Equal([(VideoPages.Visible, 0, state.Buffer!)], host.Draws);
        Assert.Equal((1, 1, 0), ((int)state.FrameNumber, (int)state.LastTick, host.PollCount));
        Assert.True(state.EndOfChunk);                          // a request of 0 took the whole chunk
        Assert.Equal(0, state.LateTicks);
        state.Ticks = 2;
        Assert.Equal(1, movie.DrawFrame());
        Assert.Equal(1, host.Draws[1].Frame);
        Assert.Single(host.Reads);                              // the chunk was read once
    }

    [Fact]
    public void DrawingWaitsForATickPollingAndTopsUpTheBuffer()
    {
        var (state, host, movie) = Playing((0x2000, 4));
        host.EventsPerTick = 3;
        Assert.Equal(1, movie.DrawFrame());
        Assert.Equal(3, host.PollCount);
        Assert.Equal(1, state.Ticks);
        // two top-ups of 0xFA0 bytes while it waited, then the rest of the chunk
        Assert.Equal([(77u, 0u, 0xFA0), (77u, 0xFA0u, 0xFA0), (77u, 0x1F40u, 0xC0)], host.Reads.ToArray());
        Assert.True(state.EndOfChunk);
    }

    [Fact]
    public void DrawingStopsWhenTheKeyboardSaysStop()
    {
        var (state, host, movie) = Playing((100, 3));
        host.Events.Enqueue(1);
        Assert.Equal(0, movie.DrawFrame());
        Assert.Equal(0x9000Au, movie.LastError);
        Assert.Empty(host.Draws);
        Assert.Equal(0, state.FrameNumber);
    }

    [Fact]
    public void DrawingStopsWhenAReadFailsWhileItWaits()
    {
        var (_, host, movie) = Playing((0x2000, 4));
        host.FailRead = true;
        Assert.Equal(0, movie.DrawFrame());
        Assert.Equal(0x2000Fu, movie.LastError);
        Assert.Empty(host.Draws);
    }

    [Fact]
    public void LateTicksAreCountedOnlyWhenTheChunkWasFetchedHere()
    {
        var (state, _, movie) = Playing((100, 5));
        state.Ticks = 4;                                        // four ticks passed: three late
        Assert.Equal(1, movie.DrawFrame());
        Assert.Equal((3, 4), ((int)state.LateTicks, (int)state.LastTick));
        state.Ticks = 9;                                        // the chunk is whole now: no lateness is counted
        Assert.Equal(1, movie.DrawFrame());
        Assert.Equal((3, 9), ((int)state.LateTicks, (int)state.LastTick));
    }

    [Fact]
    public void ATickCounterThatWrappedPastThePlayerCountsAsNoLateness()
    {
        var (state, _, movie) = Playing((100, 5));
        state.LastTick = 10;
        state.Ticks = 5;                                        // a difference of 0xFFFB: negative as a signed word
        Assert.Equal(1, movie.DrawFrame());
        Assert.Equal(0, state.LateTicks);
        Assert.Equal(5, state.LastTick);
    }

    [Fact]
    public void AfterTheLastFrameOfAChunkTheNextChunkIsEnteredAndTheEndFlagCleared()
    {
        var (state, host, movie) = Playing((50, 2), (30, 3));
        for (var tick = 1; tick <= 2; tick++)
        {
            state.Ticks = (ushort)tick;
            Assert.Equal(1, movie.DrawFrame());
        }
        Assert.Equal([0, 1], host.Draws.Select(d => d.Frame));
        Assert.Equal((1, 2, 2, 4, false), ((int)state.CurrentChunk, (int)state.FirstFrame, (int)state.FrameNumber, (int)state.LastFrame, state.EndOfChunk));
        state.Ticks = 3;
        Assert.Equal(1, movie.DrawFrame());                     // the second chunk is read when its first frame is drawn
        Assert.Equal(0, host.Draws[2].Frame);
        Assert.Equal((77u, 50u, 30), host.Reads[^1]);
    }

    [Fact]
    public void TheFrameAfterTheLastChunkFindsAnEmptyEntry()
    {
        var (state, _, movie) = Playing((50, 1));
        state.Ticks = 1;
        movie.DrawFrame();
        Assert.Equal((1, 1, 0), ((int)state.CurrentChunk, (int)state.FirstFrame, (int)state.LastFrame));   // 1 + 0 - 1
    }

    [Fact]
    public void ShowingAFrameRefusesBeforeAStreamIsRegistered()
    {
        var (_, _, movie) = Player();
        Assert.Equal(0, movie.ShowStreamFrame());
        Assert.Equal(0x110007u, movie.LastError);
    }

    [Fact]
    public void ShowingAFrameFindsItsChunkDrawsOnTheHiddenPageAndRestoresTheStreamPosition()
    {
        var (state, host, movie) = Playing((50, 2), (30, 3), (20, 1));
        state.Script = [0, 4];
        state.ScriptLength = 2;
        state.ScriptPointer = 0;                                // the operand is the word after the position: frame 4
        state.Ticks = 1;
        state.CurrentChunk = 2;
        state.LoadedChunk = 1;
        state.LastTick = 0;
        state.EndOfChunk = true;
        state.StreamOffset = 123;
        Assert.Equal(1, movie.ShowStreamFrame());
        // frames 1,2 are chunk 0; 3,4,5 chunk 1: frame 4 is in chunk 1, which starts at byte 50 and is read whole
        Assert.Equal([(77u, 50u, 30)], host.Reads);
        Assert.Equal([(VideoPages.Hidden, 3, state.Buffer!)], host.Draws);     // the operand minus 1, over the whole stream
        Assert.Equal((2, 1, 0, true, 123u), ((int)state.CurrentChunk, (int)state.LoadedChunk, (int)state.LastTick, state.EndOfChunk, state.StreamOffset));
    }

    [Fact]
    public void ShowingFrameZeroShowsFrameOne()
    {
        var (state, host, movie) = Playing((50, 2));
        state.Script = [0, 0];
        state.ScriptLength = 2;
        state.Ticks = 1;
        Assert.Equal(1, movie.ShowStreamFrame());
        Assert.Equal(0, host.Draws[0].Frame);
    }

    [Fact]
    public void ShowingAFrameBeyondTheLastChunkReportsAndLeavesTheSearchState()
    {
        var (state, host, movie) = Playing((50, 2), (30, 3));
        state.Script = [0, 6];
        state.ScriptLength = 2;
        state.CurrentChunk = 1;
        state.StreamOffset = 9;
        Assert.Equal(0, movie.ShowStreamFrame());
        Assert.Equal(0x110006u, movie.LastError);
        Assert.Equal((2, -1, 80u), ((int)state.CurrentChunk, (int)state.LoadedChunk, state.StreamOffset));
        Assert.Empty(host.Draws);
    }

    [Fact]
    public void ShowingAFrameStopsOnAKeyPressWhileItWaits()
    {
        var (state, host, movie) = Playing((50, 2));
        state.Script = [0, 1];
        state.ScriptLength = 2;
        host.Events.Enqueue(1);
        Assert.Equal(0, movie.ShowStreamFrame());
        Assert.Equal(0x11000Au, movie.LastError);
    }

    [Fact]
    public void FlippingThePagesAndTheNoOperationAnswerOne()
    {
        var (_, host, movie) = Player();
        Assert.Equal(1, movie.FlipPages());
        Assert.Equal(["flip"], host.Calls);
        Assert.Equal(1, Movie.NoOperation());
    }
}
