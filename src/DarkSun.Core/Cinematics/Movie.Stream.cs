namespace DarkSun.Core.Cinematics;

// The movie's stream: bitmap containers read in pieces from the BMA resource into the stream buffer, one frame drawn per timer tick.
public sealed partial class Movie
{
    /// <summary>
    /// Reads the next piece of the current chunk into the stream buffer: on entering a chunk it takes the chunk's size from the table, then reads
    /// the bytes asked for (all that is left when the request is 0 or reaches the end, which marks the chunk read whole).
    /// </summary>
    /// <param name="request">how many bytes to read, 0 for the rest of the chunk</param>
    /// <returns>1, or 0 (reporting the error when there is one; also 0, silently, when the chunk was already read whole)</returns>
    // orig: sub_98E92 exe 0x92562 asm (checked against the disassembly); the read is gff_read_range with the tag "BMA " (IMovieHost.ReadStream);
    // tests: CinematicsTests
    // C: the table size is a 16-bit word widened to 32 bits, so the "more than 0x10000" test can never fire (code 0x20005 is dormant); the huge-pointer
    // normalisation sub_412BA (exe 0x366BA) of the buffer address is a no-op on a flat array (replaced.csv)
    // C: when the request takes the rest of the chunk the remaining count is set to 0 and then the bytes read are subtracted from it, so it ends at
    // 2^32 minus the request (the original does the same; nothing reads it once the end flag is set)
    // DIVERGENCE: reading before the player is initialised throws; the original reads through a null pointer
    public int FillBuffer(uint request)
    {
        var state = _state;
        if (!state.StreamRegistered)
        {
            return ReportError(0x20007);
        }
        var chunks = state.Chunks ?? throw new InvalidOperationException("the movie is not initialised");
        if (state.LoadedChunk != state.CurrentChunk)
        {
            state.LoadedChunk = state.CurrentChunk;
            state.ChunkBytes = chunks.Size(state.CurrentChunk);
            state.Remaining = state.ChunkBytes;
            state.Consumed = 0;
            if (state.ChunkBytes > 0x10000)
            {
                return ReportError(0x20005);
            }
        }
        if (state.EndOfChunk)
        {
            return 0;
        }
        if (request >= state.Remaining || request == 0)
        {
            request = state.Remaining;
            state.EndOfChunk = true;
            state.Remaining = 0;
            state.ChunkBytes = 0;
        }
        else
        {
            state.EndOfChunk = false;
        }
        var buffer = state.Buffer ?? throw new InvalidOperationException("the movie is not initialised");
        if (!_host.ReadStream(state.StreamResource, state.StreamOffset, buffer.AsSpan((int)state.Consumed, (int)request)))
        {
            return ReportError(0x2000F);
        }
        state.StreamOffset += request;
        state.Consumed += request;
        state.Remaining -= request;
        return 1;
    }

    /// <summary>
    /// Draws the next frame of the stream onto the visible page when a timer tick has passed since the last one, fetching more of the chunk while
    /// it waits, and moves on to the next chunk after the chunk's last frame.
    /// </summary>
    /// <returns>1 when a frame was drawn; 0 (reporting when there is a code) when the stream is not registered, the keyboard says stop, or a read fails</returns>
    // orig: sub_98FDA exe 0x926AA asm (checked against the disassembly); tests: CinematicsTests
    // C: the ticks that passed are a 16-bit difference, tested signed against 1 (so a counter that wrapped past the player counts as no lateness);
    // the late ticks are added only on the path that fetched the rest of the chunk (a chunk already read whole adds none)
    public int DrawFrame()
    {
        var state = _state;
        if (!state.StreamRegistered)
        {
            return ReportError(0x90007);
        }
        if (!WaitForTick(0x9000A))
        {
            return 0;
        }
        var passed = (ushort)(state.Ticks - state.LastTick);
        if (!state.EndOfChunk)
        {
            if (FillBuffer(0) == 0)
            {
                return 0;
            }
            if ((short)passed > 1)
            {
                state.LateTicks += (ushort)(passed - 1);
            }
        }
        var buffer = state.Buffer ?? throw new InvalidOperationException("the movie is not initialised");
        _host.DrawBitmap(VideoPages.Visible, 0, 0, 0, buffer, (short)(state.FrameNumber - state.FirstFrame));
        state.FrameNumber++;
        state.LastTick += passed;
        if (state.FrameNumber > state.LastFrame)
        {
            state.CurrentChunk++;
            state.FirstFrame = state.FrameNumber;
            state.LastFrame = (short)(state.FrameNumber + (state.Chunks?.Frames(state.CurrentChunk) ?? 0) - 1);
            state.EndOfChunk = false;
        }
        return 1;
    }

    /// <summary>
    /// Shows one frame of the stream, counted from 1 over the whole stream, on the hidden page: finds the chunk that holds it, reads that chunk's start
    /// (waiting for a timer tick as the frame routine does), draws, and puts the stream position back as it was.
    /// </summary>
    /// <returns>1, or 0 (reporting when there is a code) when the stream is not registered, the frame is past the last chunk, the keyboard says stop,
    /// or a read fails</returns>
    // orig: sub_93BCC exe 0x8CC6C matched (the operand is the script word after the script position); tests: CinematicsTests
    // UNCERTAIN: the frame drawn from the chunk is the operand minus 1, counted over the whole stream, not the frame's place inside the chunk, so
    // it is the frame asked for only when the chunk is the first one; the original does it this way
    // C: only the success path puts the stream position back (the error paths leave the chunk, the offset and the end flag as the search set them);
    // the buffer, the chunk's remaining count and the consumed count keep what the read left
    public int ShowStreamFrame()
    {
        var state = _state;
        var counted = 0;
        if (!state.StreamRegistered)
        {
            return ReportError(0x110007);
        }
        var chunks = state.Chunks ?? throw new InvalidOperationException("the movie is not initialised");
        var wanted = Operand(1);
        if (wanted == 0)
        {
            wanted = 1;
        }
        var chunkBefore = state.CurrentChunk;
        var loadedBefore = state.LoadedChunk;
        var tickBefore = state.LastTick;
        var endBefore = state.EndOfChunk;
        var offsetBefore = state.StreamOffset;
        state.LoadedChunk = -1;
        state.EndOfChunk = false;
        state.StreamOffset = 0;
        state.CurrentChunk = 0;
        if (state.CurrentChunk < state.ChunkCount)
        {
            do
            {
                ushort position = 0;
                while (chunks.Frames(state.CurrentChunk) > position)
                {
                    counted++;
                    if (wanted == (ushort)counted)
                    {
                        break;
                    }
                    position++;
                }
                if (wanted == (ushort)counted)
                {
                    break;
                }
                state.StreamOffset += chunks.Size(state.CurrentChunk);
                state.CurrentChunk++;
            }
            while (state.CurrentChunk < state.ChunkCount);
        }
        if (state.CurrentChunk == state.ChunkCount && wanted != (ushort)counted)
        {
            return ReportError(0x110006);
        }
        if (!WaitForTick(0x11000A))
        {
            return 0;
        }
        if (!state.EndOfChunk && FillBuffer(0) == 0)
        {
            return 0;
        }
        var buffer = state.Buffer ?? throw new InvalidOperationException("the movie is not initialised");
        _host.DrawBitmap(VideoPages.Hidden, 0, 0, 0, buffer, (ushort)(wanted - 1));
        state.CurrentChunk = chunkBefore;
        state.LoadedChunk = loadedBefore;
        state.LastTick = tickBefore;
        state.EndOfChunk = endBefore;
        state.StreamOffset = offsetBefore;
        return 1;
    }

    /// <summary>Swaps the visible and the hidden page.</summary>
    /// <returns>1</returns>
    // orig: sub_93BB4 exe 0x8CC54 matched (calls the page flip sub_1F014 with -1, the host's FlipPages); tests: CinematicsTests
    public int FlipPages()
    {
        _host.FlipPages();
        return 1;
    }

    /// <summary>A handler that does nothing and answers 1.</summary>
    /// <returns>1</returns>
    // orig: sub_93BC4 exe 0x8CC64 matched; tests: CinematicsTests
    public static int NoOperation() => 1;

    /// <summary>
    /// Waits until the tick counter has moved from the last tick the player caught up with: while it stands still, polls the keyboard and tops up
    /// the buffer (0xFA0 bytes at a time) unless the chunk is already read whole.
    /// </summary>
    /// <param name="stopCode">the error code reported when the keyboard says stop</param>
    /// <returns>false when the keyboard said stop or a read failed (the caller answers 0)</returns>
    // orig: the wait loop shared by sub_98FDA exe 0x926AA and sub_93BCC exe 0x8CC6C (each has its own copy, differing only in the error code)
    private bool WaitForTick(uint stopCode)
    {
        var state = _state;
        while ((ushort)(state.Ticks - state.LastTick) == 0)
        {
            if (Poll() == 0)
            {
                ReportError(stopCode);
                return false;
            }
            if (!state.EndOfChunk && FillBuffer(0xFA0) == 0)
            {
                return false;
            }
        }
        return true;
    }
}
