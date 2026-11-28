namespace DarkSun.Core.Audio;

/// <summary>
/// What the sound rules ask of the sound hardware: the calls the original makes into its audio interface library (AIL, the 33A5 driver segment behind a table of
/// register-ABI stubs) and into its timbre and sample loaders. The host implements it (SDL2 audio and a software synthesizer); the rules in <see cref="SoundEngine"/>
/// never see a driver or sample handle, because the host has one device.
/// </summary>
// orig: the stubs sub_446C6.. exe 0x39AC6.. (AIL function ids from 0x7B up, each "mov ax,id; jmp dispatcher"), 33A5:0CEE/0D48/0D66 and the loaders sub_42C2D, sub_42E2A and
// sub_43752 (docs: source-map/replaced.csv); the names are the AIL 2.x names the ids and the argument lists fit
// orig: the sequence calls behave as their names: the native sound witness (the recorder (not published): every call through the dispatcher exe 0x39244 with its caller,
// arguments and status answers; sweeps/music/*-o3 and music13-o6) shows 0xAA start (the sequence's first events at the next music service, its status 1), 0xAB stop (its status 0
// after), 0xB1 volume and time (the ramp's controller 7 steps), 0x98 release, 0x97 register (in the loaders), 0xB5 branch (the target's events at once) and 0xAE status
// UNCERTAIN: the names of the digital calls (0x7B..0x85) and of 0x9B (called by the timbre preparation sub_42C2D after the register); no AIL source or documentation was
// consulted; the comments give the stub offsets so a host author can check each against the driver.
// DIVERGENCE: the driver handle (DS:3D29), the sample handle (DS:3D21), the sequence handles' owner and the far buffers DS:3D1D (sample data) and DS:3D31 are not
// passed; the host keeps its own.
public interface ISoundDevice
{
    // MIDI voices

    /// <summary>Whether a timbre (bank, patch) is resident in the synthesizer.</summary>
    // orig: 33A5:0CEE = sub_4473E exe 0x39B3E (AIL id 0x9F, AIL_timbre_status)
    bool TimbreLoaded(int bank, int patch);

    /// <summary>Loads a timbre (the game's timbre files, then the install call).</summary>
    // orig: sub_42E2A exe 0x3822A (replaced.csv: "opens the timbre file, loads via sub_42CB6, installs via AIL sub_4472C")
    void LoadTimbre(int bank, int patch);

    /// <summary>Sends one MIDI channel voice message (status byte with the channel nibble, then two data bytes).</summary>
    /// <param name="status">the status word as the game builds it (0x80, 0x90, 0xB0, 0xC0 or 0xE0 ORed with the channel less one, as a 16-bit word)</param>
    // orig: 33A5:0D48 = sub_44798 exe 0x39B98 (AIL id 0xBA, AIL_send_channel_voice_message)
    void SendChannelMessage(int status, int data1, int data2);

    /// <summary>Locks a MIDI channel and answers its number.</summary>
    // orig: 33A5:0D66 = sub_447B6 exe 0x39BB6 (AIL id 0xBF, AIL_lock_channel)
    int LockChannel();

    /// <summary>Releases a locked MIDI channel.</summary>
    // orig: 33A5:0D72 = sub_447C2 exe 0x39BC2 (AIL id 0xC1, AIL_release_channel)
    void ReleaseChannel(int channel);

    // sequences

    /// <summary>The status of a sequence: 0 free, 1 playing, 2 done.</summary>
    // orig: sub_44756 exe 0x39B56 (AIL id 0xAE, AIL_sequence_status)
    int SequenceStatus(int sequence);

    /// <summary>Starts a sequence.</summary>
    // orig: sub_44744 exe 0x39B44 (AIL id 0xAA, AIL_start_sequence)
    void StartSequence(int sequence);

    /// <summary>Stops a sequence.</summary>
    // orig: sub_4474A exe 0x39B4A (AIL id 0xAB, AIL_stop_sequence)
    void StopSequence(int sequence);

    /// <summary>Releases a sequence's handle.</summary>
    // orig: sub_44714 exe 0x39B14 (AIL id 0x98, AIL_release_sequence_handle)
    void ReleaseSequence(int sequence);

    /// <summary>Sets a sequence's volume, reached over a number of milliseconds.</summary>
    // orig: sub_44768 exe 0x39B68 (AIL id 0xB1, AIL_set_sequence_volume)
    void SetSequenceVolume(int sequence, int volume, int milliseconds);

    /// <summary>A sequence's volume now, a ramp part-way; -1 when the device does not know it.</summary>
    // orig: sub_4475C exe 0x39B5C (AIL id 0xAF, AIL_relative_volume), which sub_45DD5 (the options opener's playing volume) answers for an active sequence
    int SequenceVolume(int sequence) => -1;

    /// <summary>Prepares the sequence an index names (its timbres installed) and answers its handle.</summary>
    // orig: sub_42C2D exe 0x3802D (replaced.csv: "AIL timbre preparation, delegating to the timbre fetch sub_42E2A")
    int PrepareSequence(int index);

    // music

    /// <summary>The answer of <see cref="LoadMusic"/> when the archive holds no sequence chunk for the sound: no new handle and no failure reported.</summary>
    // the loader sub_43644 (LoadMusic below): a sequence chunk the lookup (near 4348:0526) does not find sends it to sub_4541F(0x17, 0x6A, 0xB) and its return (4348:0213 -> 02CF): that
    // report returns without exiting (its exit needs the second argument 0x69), DS:3D2B keeps the previous handle and the failure word 3931:0290 stays 0, so the caller goes on
    public const int MissingMusic = -2;

    /// <summary>
    /// Loads the music of a sound id for the device (its timbres and its sequence data) and answers the new sequence's handle; -1 when it cannot be loaded; <see cref="MissingMusic"/> when
    /// the archive has no sequence for it.
    /// </summary>
    // orig: sub_43644 exe 0x38A44 (replaced.csv: "per device type loads the timbre bank, opens the AIL driver"); the original keeps the handle in DS:3D2B and reports a
    // failure in the word 3931:0290, which the caller clears first and tests after
    int LoadMusic(int sound);

    /// <summary>
    /// Loads the game's default music sequence (the fixed resource the original reads when it cannot play the track asked for), retiring the sequence it replaces,
    /// and answers the new sequence's handle.
    /// </summary>
    /// <exception cref="SoundFatalException">code 0x1E when the resource is missing (the original prints the message and exits)</exception>
    // orig: sub_464BF exe 0x3B8BF (replaced.csv: "releases old sequence, reads fixed resource QESC id 0x3E8, registers it via sub_42C2D, reports error 0x1E on failure"); the original
    // keeps the handle in DS:3D2B
    int LoadDefaultMusic();

    /// <summary>Sets the millisecond counter back to 0.</summary>
    // orig: word 3931:02AF = 0 (the data name mechanic_item_b815cc), written by sub_45F75
    // C: the counter runs in milliseconds: sub_42BD8 registers its handler at 100 Hz (sub_4438D(h, 0x2710)) and the handler adds 10.
    void ResetCounter();

    /// <summary>The millisecond counter: the time since <see cref="ResetCounter"/>, as a word.</summary>
    // orig: word 3931:02AF, advanced by the timer interrupt (not ported)
    int Counter { get; }

    // digital samples

    /// <summary>The status of the digital player; 2 is "playing".</summary>
    // orig: sub_446D2 exe 0x39AD2 (AIL id 0x7C, the digital playback status)
    int DigitalStatus();

    /// <summary>Stops the digital player.</summary>
    // orig: sub_446DE exe 0x39ADE (AIL id 0x7E)
    void StopDigital();

    /// <summary>Starts the digital player on the prepared sample.</summary>
    // orig: 33A5:0C88 = sub_446D8 exe 0x39AD8 (AIL id 0x7D)
    void StartDigital();

    /// <summary>Sets the digital volume.</summary>
    // orig: 33A5:0CA0 = sub_446F0 exe 0x39AF0 (AIL id 0x81)
    void SetDigitalVolume(int volume);

    /// <summary>Sets the digital balance.</summary>
    // orig: 33A5:0CAC = sub_446FC exe 0x39AFC (AIL id 0x83)
    void SetDigitalPan(int pan);

    /// <summary>Prepares the loaded sample for playback from a block (0xFFFF for the start).</summary>
    // orig: 33A5:0C76 = sub_446C6 exe 0x39AC6 (AIL id 0x7B, the VOC file formatter)
    void FormatSample(int block);

    /// <summary>Registers the loaded sample with block 0xFFFF; the original makes this call only when the sound changed and its block is 0xFFFF.</summary>
    // orig: 33A5:0C7C = sub_446CC exe 0x39ACC (AIL id 0x85)
    // UNCERTAIN: what it does that FormatSample does not; both take the sample buffer and a block.
    void RegisterSample(int block);

    /// <summary>Loads a sound's sample data into the sound buffer; false when it cannot be loaded.</summary>
    // orig: 3348:02D2 = sub_43752 exe 0x38B52 (replaced.csv: "loads the BVOC/FVOC sample bank by device flags into the sound buffer and returns success")
    bool LoadSound(int sound);
}

/// <summary>The fatal sound error the original prints and exits on (sub_4541F with a code and a message).</summary>
// orig: sub_4541F exe 0x3A81F (replaced.csv: ".NET exception handling / process exit")
public sealed class SoundFatalException(int code, string message) : Exception(message)
{
    /// <summary>The error code the original passes (11 for a sound that cannot be loaded).</summary>
    public int Code { get; } = code;
}
