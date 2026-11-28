using DarkSun.Core.Audio;

namespace DarkSun.Core.Cinematics;

/// <summary>
/// The cinematic player: it sets up its buffers and its timer, reads the script, polls the keyboard, loads the palette and cycles colours, and
/// (in <c>Movie.Stream.cs</c>) streams the bitmap containers of a movie from the archive and draws their frames at the pace of the timer. The
/// script interpreter that drives these routines is not part of this file.
/// </summary>
// orig: overlay 204, the player module, and the still and frame handlers of overlay 201;
// the routines answer 1 to go on, and 0 after reporting an error to the error hook
public sealed partial class Movie
{
    private readonly MovieState _state;
    private readonly IMovieHost _host;
    private readonly SoundEngine? _sound;

    /// <summary>A player over a state and the machine around it.</summary>
    /// <param name="state">the player's data</param>
    /// <param name="host">the machine around it</param>
    /// <param name="sound">the sound rules the music and sound cues of the script call; without them those two operations cannot run</param>
    public Movie(MovieState state, IMovieHost host, SoundEngine? sound = null)
    {
        _state = state;
        _host = host;
        _sound = sound;
    }

    /// <summary>The code of the last error handed to <see cref="ReportError"/> (0 when none).</summary>
    // DIVERGENCE: the original's error hook ignores its argument; the code is kept so tests and the host can see what went wrong
    public uint LastError { get; private set; }

    /// <summary>
    /// The error hook of the player: every failure path passes it a code (the routine's number in the high word, the cause in the low word) and
    /// returns what it answers, which is 0.
    /// </summary>
    /// <returns>0</returns>
    // orig: sub_9936E exe 0x92A3E matched (a constant 0 whatever the argument; the callers' codes are never acted on); tests: CinematicsTests
    public int ReportError(uint code)
    {
        LastError = code;
        return 0;
    }

    /// <summary>Gives the input claim back: when it is held, the keyboard driver's delivery is released and the claim cleared.</summary>
    // orig: sub_99289 exe 0x92959 matched; the release call sub_402CD (exe 0x356CD) clears the keyboard driver's delivery flag and is replaced by
    // the host's SDL input (replaced.csv), so only the claim flag is the player's; tests: CinematicsTests
    public void ReleaseInput()
    {
        // the word is tested for exactly 1: 2 and -1 stay claimed (answer 10)
        if (_state.InputClaimWord != 1)
        {
            return;
        }
        _state.InputClaimWord = 0;
    }

    /// <summary>
    /// Asks the keyboard whether the player wants to stop: false (after reporting) when no queue is installed or when a key was pressed.
    /// </summary>
    /// <returns>1 to go on, 0 to stop</returns>
    // orig: sub_99325 exe 0x929F5 matched (a ported callee of the frame routines; it reads the keyboard through sub_3FFAC, the host's
    // NextInputEvent); tests: CinematicsTests
    public int Poll()
    {
        var code = _host.NextInputEvent();
        if (code == -1)
        {
            return ReportError(0x380010);
        }
        if (code == 1)
        {
            return ReportError(0x38000A);
        }
        return 1;
    }

    /// <summary>The script word at a position, 0 when the position is beyond the script's length.</summary>
    /// <param name="index">the word position</param>
    // orig: sub_99380 exe 0x92A50 matched (a ported callee of the frame routines); tests: CinematicsTests
    // C: the test is "greater than", so the position equal to the length is read; the word address is (index << 1) in 16-bit arithmetic, so positions
    // from 0x8000 wrap
    // DIVERGENCE: a position past the end of the script array reads whatever follows the block in the original; here 0
    public ushort ReadScriptWord(uint index)
    {
        if (index > _state.ScriptLength)
        {
            return 0;
        }
        var word = (ushort)((ushort)index << 1) >> 1;
        var script = _state.Script;
        return script is not null && word < script.Length ? script[word] : (ushort)0;
    }

    /// <summary>The word that is <paramref name="index"/> words after the current script position (the opcode's operands start at 1).</summary>
    internal ushort Operand(int index) => ReadScriptWord((ushort)(_state.ScriptPointer + index));

    /// <summary>
    /// Loads a palette resource and writes its 256 colours to the VGA palette; nothing happens when the game has no such palette.
    /// </summary>
    /// <param name="id">the "PAL " resource id</param>
    // orig: sub_99210 exe 0x928E0 matched; the buffer free sub_3FB3C is the garbage collector's; tests: CinematicsTests
    public void LoadPalette(int id)
    {
        var palette = _host.ReadPalette(id);
        if (palette is null)
        {
            return;
        }
        _host.WritePalette(palette, 0, 256);
    }

    /// <summary>Steps the palette colour cycles once while cycling is on.</summary>
    // orig: sub_992A0 exe 0x92970 matched; the cycling itself is vga_color_cycle_pump (exe 0x287FC), the host's; tests: CinematicsTests
    public void PumpColorCycle()
    {
        // exactly 1 pumps; 2 and -1 do not (answer 10)
        if (_state.ColorCycleWord != 1)
        {
            return;
        }
        _host.PumpColorCycle();
    }

    /// <summary>
    /// Sets the player up: the keyboard queue, the still slots, the 64 KB stream buffer, the chunk table and the tick timer (70 Hz, started at once
    /// when colour cycling is already on), and clears the stream counters.
    /// </summary>
    /// <returns>1, or 0 after reporting when the keyboard driver or the timer refuses</returns>
    // orig: sub_98D33 exe 0x92403 asm (checked against the disassembly); tests: CinematicsTests
    // DIVERGENCE: the allocations (the 500-byte event queue, the buffer, the table) cannot fail here; the original reports code 5 when they do
    public int Initialize()
    {
        var state = _state;
        if (!_host.InstallInputQueue())
        {
            return ReportError(0x10);
        }
        Array.Clear(state.Stills);
        state.Buffer = new byte[MovieState.BufferSize];
        state.Chunks = new ChunkTable();
        state.TimerHandle = _host.RegisterTimer();
        if (state.TimerHandle == MovieState.NoTimer)
        {
            return ReportError(0xD);
        }
        _host.SetTimerFrequency(state.TimerHandle, 0x46);
        if (state.ColorCycleWord == 1)
        {
            _host.StartTimer(state.TimerHandle);
        }
        state.LastTick = 0;
        state.LateTicks = 0;
        state.FrameNumber = 0;
        state.PlayFlag = false;
        state.LoadedChunk = 0;
        state.CurrentChunk = 0;
        state.ChunkCount = 0;
        state.FirstFrame = 0;
        state.LastFrame = 0;
        state.StillLateTicks = 0;
        state.ScriptPointer = 0;
        state.ScriptLength = 0;
        state.StreamOffset = 0;
        state.Remaining = 0;
        state.ChunkBytes = 0;
        state.EndOfChunk = false;
        state.Initialised = true;
        return 1;
    }
}
