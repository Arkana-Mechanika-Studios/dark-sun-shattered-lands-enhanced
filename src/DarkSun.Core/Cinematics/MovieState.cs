namespace DarkSun.Core.Cinematics;

/// <summary>
/// The cinematic player's data: the stream of bitmap containers it plays, the script it runs and the counters that pace it. All of it lives in the
/// original's data segment (DS:37AA..37B2 and DS:9CF8..9D64) and in the player overlay's own data (40E2:0000..0008), with the tick counter (3931:02C5)
/// that the timer callback advances.
/// </summary>
// orig: DS:37AA, DS:37AC, DS:37B0, DS:9CF8, DS:9D2C..9D64 and the words 40E2:0000..0008, 3931:02C5, read and written by the routines of the
// player overlays 201 and 204; tests: CinematicsTests
public sealed class MovieState
{
    /// <summary>The number of still-picture slots.</summary>
    public const int StillSlots = 5;

    /// <summary>The size of the stream buffer.</summary>
    public const int BufferSize = 0x10000;

    /// <summary>Whether the input claim is held (the movie polls the keyboard through it).</summary>
    // orig: word DS:37AA, set by the claim routine sub_9925E and cleared by the release routine sub_99289
    // DIVERGENCE: the bool view of InputClaimWord (non-zero is claimed, as the claim routine tests it); only the release routine tests the word for exactly 1
    public bool InputClaimed
    {
        get => InputClaimWord != 0;
        set => InputClaimWord = (short)(value ? 1 : 0);
    }

    /// <summary>The input-claim flag as the original keeps it: a signed 16-bit word, of which only 1 releases the driver (2 and -1 are claimed but never released).</summary>
    // orig: word DS:37AA; sub_9925E tests it for non-zero, sub_99289 for exactly 1 (verification-followup.json keyboard-flag-one-real-call, answer 10)
    public short InputClaimWord { get; set; }

    /// <summary>The stream buffer: the bitmap container of the chunk being played, filled piece by piece (null until the player is initialised).</summary>
    // orig: far pointer DS:37AC, 64 KB from sub_3FBA4 in the initialiser sub_98D33
    public byte[]? Buffer { get; set; }

    /// <summary>The cinematic script, as the 16-bit words of an ACF chunk (null until loaded).</summary>
    // orig: far pointer DS:37B0 (the chunk read by sub_34A33 in sub_98640)
    public ushort[]? Script { get; set; }

    /// <summary>The script's length: the limit of the word positions the script reader accepts.</summary>
    // C: the loader (sub_34A33) reports the chunk's size; whether that is in bytes or in words matters only for a script without its terminating opcode 0, and the
    // original bounds word positions by it either way
    // orig: dword DS:9D48
    public uint ScriptLength { get; set; }

    /// <summary>The script position, in words.</summary>
    // orig: word DS:9D4C
    public ushort ScriptPointer { get; set; }

    /// <summary>The still pictures loaded by the script, by slot.</summary>
    // orig: five far pointers DS:9CF8..9D0B, cleared by sub_98D33
    public byte[]?[] Stills { get; } = new byte[]?[StillSlots];

    /// <summary>The registered stream segments.</summary>
    // orig: far pointer DS:9D3C
    public ChunkTable? Chunks { get; set; }

    /// <summary>The id of the BMA resource the stream is read from.</summary>
    // orig: dword DS:9D64
    public uint StreamResource { get; set; }

    /// <summary>The offset in that resource of the next byte to read.</summary>
    // orig: dword DS:9D44
    public uint StreamOffset { get; set; }

    /// <summary>The number of bytes of the current chunk already in the buffer.</summary>
    // orig: dword DS:9D2C
    public uint Consumed { get; set; }

    /// <summary>The size of the current chunk, zeroed once it has been read whole.</summary>
    // UNCERTAIN: nothing ported so far reads it back; the name follows how it is written (the chunk's size when the chunk is entered, 0 when the
    // last piece is taken)
    // orig: dword DS:9D30
    public uint ChunkBytes { get; set; }

    /// <summary>The bytes of the current chunk not yet read.</summary>
    // orig: dword DS:9D34
    public uint Remaining { get; set; }

    /// <summary>Whether the current chunk has been read whole.</summary>
    // orig: word 40E2:0002
    public bool EndOfChunk { get; set; }

    /// <summary>The number of registered chunks.</summary>
    // orig: word DS:9D54
    public short ChunkCount { get; set; }

    /// <summary>The chunk being played.</summary>
    // orig: word DS:9D56
    public short CurrentChunk { get; set; }

    /// <summary>The chunk whose size and buffer are set up (-1 when none).</summary>
    // orig: word DS:9D58
    public short LoadedChunk { get; set; }

    /// <summary>The frame number, counted over the whole stream, that the next draw shows.</summary>
    // orig: word DS:9D5C
    public short FrameNumber { get; set; }

    /// <summary>The frame number of the first frame of the current chunk.</summary>
    // orig: word DS:9D52
    public short FirstFrame { get; set; }

    /// <summary>The frame number of the last frame of the current chunk.</summary>
    // orig: word DS:9D50
    public short LastFrame { get; set; }

    /// <summary>How many ticks the player has fallen behind, summed over the frames drawn late.</summary>
    // UNCERTAIN: the name follows the addition (the ticks beyond the first that passed before a frame was drawn)
    // orig: word DS:9D5E
    public ushort LateTicks { get; set; }

    /// <summary>How many ticks the still-picture loaders have fallen behind.</summary>
    // UNCERTAIN: the name follows the addition in those loaders (the ticks beyond two that passed before they finished)
    // orig: word DS:9D4E
    public ushort StillLateTicks { get; set; }

    /// <summary>A flag the stream rewind sets, the script start and the initialiser clear.</summary>
    // UNCERTAIN: no routine ported so far reads it
    // orig: word DS:9D5A
    public bool PlayFlag { get; set; }

    /// <summary>Whether some wait ran late: set when a still, effect or scene finished after its tick budget.</summary>
    // UNCERTAIN: the name follows how it is written (1 on the late path of every timed routine); nothing ported so far reads it back
    // orig: word DS:9D60, cleared by the script start sub_98640
    public bool Late { get; set; }

    /// <summary>
    /// The 256 colours the script stages for the palette upload, three six-bit values each (red, green, blue). The set-colour operation writes one
    /// entry and the commit operation uploads all 256.
    /// </summary>
    // orig: 768 bytes at 40EB:0000 (the labels mechanic_item_00ca1e, _ef3037 and _d5a4f0 are its red, green and blue bytes of entry 0), written by
    // sub_9B6A0 and read by sub_9B740
    public byte[] StagedPalette { get; } = new byte[768];

    /// <summary>The tick counter value the player last caught up with.</summary>
    // orig: word 40E2:0008
    public ushort LastTick { get; set; }

    /// <summary>The tick counter. The timer callback adds one at the timer's rate; the player's wait loops watch it change.</summary>
    // orig: word 3931:02C5
    public ushort Ticks { get; set; }

    /// <summary>The value of <see cref="TimerHandle"/> when there is no timer (the host could not register one, or it is released).</summary>
    public const ushort NoTimer = 0xFFFF;

    /// <summary>The timer the counter runs on (<see cref="NoTimer"/> when none).</summary>
    // orig: word DS:9D62, the handle sub_441CF returns
    public ushort TimerHandle { get; set; }

    /// <summary>Whether the script has registered a stream (the draw and fill routines refuse to run otherwise).</summary>
    // orig: word 40E2:0000, set by the register-stream operation in sub_98640
    public bool StreamRegistered { get; set; }

    /// <summary>Whether palette colour cycling is running.</summary>
    // orig: word 40E2:0004, set by the cycle-start operation sub_9B81B and cleared by the stop operations
    // DIVERGENCE: the bool view of ColorCycleWord (non-zero is cycling, as the start operation tests it); the pump and the initialiser test the word for exactly 1
    public bool ColorCycling
    {
        get => ColorCycleWord != 0;
        set => ColorCycleWord = (short)(value ? 1 : 0);
    }

    /// <summary>The colour-cycling flag as the original keeps it: a signed 16-bit word, of which only 1 pumps the cycles or starts the timer in the initialiser.</summary>
    // orig: word 40E2:0004; sub_992A0 and sub_98D33 test it for exactly 1, sub_9B81B for non-zero (verification-followup.json palette-flag-one-real-call, answer 10)
    public short ColorCycleWord { get; set; }

    /// <summary>The music id the start-music operation last read from the script.</summary>
    // orig: word 40E1:0002, written by sub_993B0 (the player overlay 205's own data)
    public ushort MusicCue { get; set; }

    /// <summary>The sound id the sound-cue operation last read from the script.</summary>
    // orig: word mechanic_item_6b8c5e, written by sub_9944E (of which only the low byte is used)
    public ushort SoundCue { get; set; }

    /// <summary>Whether the player has been initialised.</summary>
    // orig: word 40E2:0006, set at the end of the initialiser sub_98D33 and cleared by the shutdown routine sub_98C52
    public bool Initialised { get; set; }
}
