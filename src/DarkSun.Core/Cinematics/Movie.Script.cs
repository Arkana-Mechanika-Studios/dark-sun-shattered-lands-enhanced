namespace DarkSun.Core.Cinematics;

/// <summary>What a script operation does: it reads its operands from the script words after the script position and answers 1 to go on, 0 to stop.</summary>
public delegate int MovieHandler();

/// <summary>An entry of the operation table: the handler, and whether the interpreter treats an answer of 0 as an error.</summary>
/// <param name="Handler">the routine the operation calls</param>
/// <param name="Checked">true when an answer of 0 ends the script with an error; false when the interpreter ignores the answer</param>
public readonly record struct MovieOperation(MovieHandler Handler, bool Checked = true);

// The script interpreter and the operations that belong to the player module itself: reset, waits, claiming the input, shutdown.
public sealed partial class Movie
{
    /// <summary>The number of operations the table has: the opcode is the high byte of the instruction word and the table stops at 0x7F.</summary>
    public const int OperationCount = 0x80;

    /// <summary>
    /// The operation table: the handler of each opcode, null where the opcode does nothing but the poll that follows every instruction. Opcode 0
    /// ends the script and is not in the table.
    /// </summary>
    // orig: the jump table of the interpreter (128 words, filled by MovieOperations), whose live entries call the overlay stubs 432A (stills), 432E (transitions),
    // 433C (movie transitions), 4347 (sound), 434B (scenes) and 4351 (palette) and the near routines of this module; MovieOperations fills it
    public MovieOperation?[] Operations { get; } = new MovieOperation?[OperationCount];

    /// <summary>The player's state, for the routines of other modules that read the script and the tick counters.</summary>
    public MovieState State => _state;

    /// <summary>
    /// Plays a cinematic script: sets the counters up, initialises the player once, loads the script of the resource, registers the streams its
    /// register operations name (a first pass over the script that runs nothing else), then runs the script instruction by instruction, polling the
    /// keyboard after each one, until it ends, runs off its length or the player stops it.
    /// </summary>
    /// <param name="resource">the "ACF " resource id</param>
    /// <returns>1 when the script ended, 0 after reporting when it failed or the keyboard stopped it</returns>
    // orig: sub_98640 exe 0x91D10 asm (checked against the disassembly); tests: MovieScriptTests
    // C: an instruction is a word whose high byte is the opcode and whose low byte is twice its length in words (the opcode word included); the
    // next position is the position plus half the low byte, in 16 bits, so a low byte of 0 or 1 makes a script that never advances (the poll after
    // each instruction is its only way out)
    // C: the first pass skips every instruction but the register operation (1) and the end (0); the end leaves the position on the end instruction
    // C: the register operation stores the frame count (word 2) and the size (word 3) at the table index DS:9D54, which only it counts up, and
    // keeps its word 1 (the stream number) in DS:9D56 as a signed word; a number below 0 or above 0x100 ends the whole function with 0 and no
    // error report
    // C: after an operation only the opcodes in the table whose entry is checked can fail the script; the return value of the input release (4)
    // and of the colour-entry operation (0x14) is ignored; every instruction, ended or not, is followed by the poll
    // DIVERGENCE: the original first passes 0xFFFF0000 to its error hook, which ignores it; here the remembered error code is cleared
    // DIVERGENCE: the allocation of the script cannot fail; a missing resource reports 0x36000F like an empty one
    // C: the script length (DS:9D48) is taken as the resource's size in bytes, as the loader reports it; the end test of the second pass
    // compares the position, counted in words, against it, which matters only without a terminating opcode 0
    public int Run(uint resource)
    {
        var state = _state;
        var finished = false;
        LastError = 0;
        state.Late = false;
        state.StillLateTicks = 0;
        state.Ticks = 0;
        state.LateTicks = 0;
        state.FrameNumber = 0;
        state.StreamOffset = 0;
        state.PlayFlag = false;
        state.StreamResource = resource;
        if (!state.Initialised && Initialize() == 0)
        {
            return ReportError(0x360000);
        }
        state.Script = null;
        var bytes = _host.ReadScript(resource);
        state.Script = bytes is null ? null : ToWords(bytes);
        state.ScriptLength = bytes is null ? 0u : (uint)bytes.Length;
        if (state.ScriptLength == 0)
        {
            return ReportError(0x36000F);
        }
        state.ScriptPointer = 0;
        state.ChunkCount = 0;
        while (!finished)
        {
            if (Poll() == 0)
            {
                return ReportError(0x36000A);
            }
            var word = ReadScriptWord(state.ScriptPointer);
            var opcode = word >> 8;
            var next = (ushort)(state.ScriptPointer + ((word & 0xFF) >> 1));
            if (opcode == 0)
            {
                finished = true;
                continue;
            }
            if (opcode == 1)
            {
                state.StreamRegistered = true;
                state.CurrentChunk = (short)Operand(1);
                if (state.CurrentChunk < 0 || state.CurrentChunk > 0x100)
                {
                    return 0;
                }
                var chunks = state.Chunks ?? throw new InvalidOperationException("the movie is not initialised");
                chunks.Set(
                    state.ChunkCount,
                    Operand(3),
                    Operand(2));
                state.ChunkCount++;
            }
            state.ScriptPointer = next;
        }
        if (state.StreamRegistered)
        {
            state.CurrentChunk = 0;
            state.LoadedChunk = -1;
            state.FirstFrame = 0;
            state.LastFrame = (short)((state.Chunks?.Frames(0) ?? 0) - 1);
        }
        state.ScriptPointer = 0;
        finished = false;
        while (!finished)
        {
            var word = ReadScriptWord(state.ScriptPointer);
            var opcode = word >> 8;
            var next = (ushort)(state.ScriptPointer + ((word & 0xFF) >> 1));
            if (opcode == 0)
            {
                finished = true;
                continue;
            }
            if (opcode < OperationCount && Operations[opcode] is { } operation)
            {
                var answer = operation.Handler();
                if (operation.Checked && answer == 0)
                {
                    return ReportError(0x360000);
                }
            }
            if (Poll() == 0)
            {
                return ReportError(0x36000A);
            }
            state.ScriptPointer = next;
            if (state.ScriptPointer >= state.ScriptLength)
            {
                finished = true;
            }
        }
        return 1;
    }

    // The script as 16-bit words, little-endian; an odd last byte is the low byte of a last word.
    private static ushort[] ToWords(byte[] bytes)
    {
        var words = new ushort[(bytes.Length + 1) / 2];
        for (var i = 0; i < words.Length; i++)
        {
            var low = bytes[2 * i];
            var high = 2 * i + 1 < bytes.Length ? bytes[2 * i + 1] : (byte)0;
            words[i] = (ushort)(low | high << 8);
        }
        return words;
    }

    /// <summary>
    /// Takes the player down: stops the colour cycles and the timer when there is one, gives the keyboard queue, the chunk table, the stream buffer,
    /// the script and the still pictures back, and clears the initialised flag.
    /// </summary>
    /// <returns>1</returns>
    // orig: sub_98C52 exe 0x92322 matched (the frees are the garbage collector's; the driver calls are the host's); tests: MovieScriptTests
    // C: the timer is released when its handle is not 0xFFFF (the value the original keeps when it never got one)
    public int Shutdown()
    {
        var state = _state;
        if (state.TimerHandle != MovieState.NoTimer)
        {
            _host.StopColorCycles();
            _host.StopTimer(state.TimerHandle);
            _host.ReleaseTimer(state.TimerHandle);
        }
        _host.RemoveInputQueue();
        state.Chunks = null;
        state.Buffer = null;
        state.Script = null;
        Array.Clear(state.Stills);
        state.Initialised = false;
        return 1;
    }

    /// <summary>
    /// The rewind operation: puts the stream back at its start (first chunk, first frame, offset 0, end flag off) and the tick counter at 0.
    /// </summary>
    /// <returns>1</returns>
    // orig: sub_99122 exe 0x927F2 matched; tests: MovieScriptTests
    // C: the last frame is the first chunk's frame count minus 1 as a 16-bit word (a count of 0 gives -1)
    // DIVERGENCE: with no chunk table (the player not initialised) the count is read as 0; the original reads the null table's low memory
    public int Rewind()
    {
        var state = _state;
        state.Ticks = 0;
        state.FrameNumber = 0;
        state.CurrentChunk = 0;
        state.LoadedChunk = -1;
        state.FirstFrame = 0;
        state.LastFrame = (short)((state.Chunks?.Frames(0) ?? 0) - 1);
        state.StreamOffset = 0;
        state.PlayFlag = true;
        state.EndOfChunk = false;
        return 1;
    }

    /// <summary>
    /// The wait operation: waits for as many timer ticks as the operand says, one tick at a time, without looking at the keyboard; a wait that
    /// ended on a tick that came late adds that many ticks to the late count.
    /// </summary>
    /// <returns>1</returns>
    // orig: sub_990D1 exe 0x927A1 matched (the operand is the script word after the script position); tests: MovieScriptTests
    // C: the ticks of the last pass (SI in the original) are tested signed against 1 and added whole, not minus one, to the late count; with an
    // operand of 0 the original tests the caller's SI, left over from whatever ran before; here 0
    // DIVERGENCE: the original spins on the tick counter in a tight loop; the host is given the chance to let time pass (IMovieHost.AwaitTimer)
    public int WaitTicks()
    {
        WaitForTicks(Operand(1), () =>
        {
            _host.AwaitTimer();
            return true;
        });
        return 1;
    }

    /// <summary>
    /// The timed wait with a background: fills the hidden page with the colour of the first operand, shows it, then waits as many ticks as the
    /// second operand says, looking at the keyboard while a tick has not come.
    /// </summary>
    /// <returns>1, or 0 after reporting 0xC000A when the keyboard says stop</returns>
    // orig: sub_99175 exe 0x92845 matched (the fill is sub_1DF23, exe 0x13323, the host's FillSurface; the flip is the host's); tests: MovieScriptTests
    // C: as for the wait operation the late count gets the ticks of the last pass whole when they are more than 1; with a second operand of 0 the
    // original tests the caller's SI, here 0
    public int WaitWithBackground()
    {
        var colour = Operand(1);
        var count = Operand(2);
        _host.FillSurface(VideoPages.Hidden, colour);
        _host.FlipPages();
        return WaitForTicks(count, () => Poll() != 0) ? 1 : ReportError(0xC000A);
    }

    // waits for count timer ticks, one at a time; while a tick has not come it calls idle, which answers false to stop the wait (false is then the result).
    // The ticks of the last pass (a signed word) are added whole to the late count when they are more than 1.
    private bool WaitForTicks(int count, Func<bool> idle)
    {
        var state = _state;
        short passed = 0;
        while (count > 0)
        {
            while ((passed = (short)(ushort)(state.Ticks - state.LastTick)) == 0)
            {
                if (!idle())
                {
                    return false;
                }
            }
            state.LastTick += (ushort)passed;
            count--;
        }
        if (passed > 1)
        {
            state.LateTicks += (ushort)passed;
        }
        return true;
    }

    /// <summary>
    /// Claims the keyboard for the movie when it is not claimed yet.
    /// </summary>
    /// <returns>1</returns>
    // orig: sub_9925E exe 0x9292E matched (the claim itself, sub_402AB exe 0x356AB, is replaced by the host's SDL input: replaced.csv); tests: MovieScriptTests
    // DORMANT: the original reports 0x10 and answers 0 when the keyboard driver refuses the claim; the host's input always grants it
    public int ClaimInput()
    {
        // the word is tested for non-zero, so a claim held as 2 or -1 stays as it is (setting the flag would turn it into 1)
        if (!_state.InputClaimed)
        {
            _state.InputClaimed = true;
        }
        return 1;
    }

    /// <summary>
    /// The divisor of a number nearest to a wanted size: the size itself when it divides the number, otherwise the nearest divisor below or above
    /// (the lower one on a tie), or -1 when the wanted size is larger than the number.
    /// </summary>
    /// <param name="wanted">the size wanted</param>
    /// <param name="total">the number to divide</param>
    // orig: sub_992B7 exe 0x92987 matched; tests: MovieScriptTests
    // C: 16-bit signed words; a wanted size of 0 divides by zero as in the original (a divide error)
    // C: the scene operations of overlay 206 call it to turn the step the script asks for into a divisor of the distance
    public static short NearestDivisor(short wanted, short total)
    {
        short high = 0;
        short low = 0;
        if (wanted > total)
        {
            return -1;
        }
        if (total % wanted == 0)
        {
            return wanted;
        }
        for (short i = 1; i <= total; i++)
        {
            if (total % i == 0)
            {
                if (i < wanted)
                {
                    low = i;
                }
                else
                {
                    high = i;
                    break;
                }
            }
        }
        if (low == 0)
        {
            return high;
        }
        if (high == 0)
        {
            return low;
        }
        return (short)(wanted - low) > (short)(high - wanted) ? high : low;
    }

    /// <summary>
    /// Waits out what is left of a tick budget after an operation's work: when the ticks since the last catch-up are more than the budget the late
    /// flag is set and the surplus added to the still-late count; otherwise the keyboard is polled until the budget has passed.
    /// </summary>
    /// <param name="budget">the ticks the operation is allowed</param>
    /// <param name="stopCode">the error code reported when the keyboard says stop</param>
    /// <returns>1, or 0 after reporting when the keyboard says stop</returns>
    // orig: the tail shared by the transition effects, the movie transitions and, with a budget of 2 and another
    // order of tests, the still operations; each routine has its own copy differing in the budget word and the code
    internal int FinishTimed(ushort budget, uint stopCode)
    {
        var state = _state;
        var passed = (ushort)(state.Ticks - state.LastTick);
        if (passed > budget)
        {
            state.Late = true;
            state.StillLateTicks += (ushort)(passed - budget);
            return 1;
        }
        while (passed < budget)
        {
            if (Poll() == 0)
            {
                return ReportError(stopCode);
            }
            passed = (ushort)(state.Ticks - state.LastTick);
        }
        return 1;
    }
}
