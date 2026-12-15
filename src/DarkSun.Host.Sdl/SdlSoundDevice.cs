using System.Diagnostics;
using DarkSun.Core.Audio;
using DarkSun.Core.Audio.Fm;

namespace DarkSun.Host.Sdl;

/// <summary>Where the sound device reads the game's sound resources from.</summary>
internal interface ISoundResources
{
    /// <summary>The bytes of a chunk (the four-character type, the id), or null when no archive has it.</summary>
    byte[]? Read(string type, int id);
}

/// <summary>The digital player: one sample at a time, as the original's single digital voice.</summary>
internal interface IPcmOutput : IDisposable
{
    /// <summary>Starts a clip, replacing the one playing.</summary>
    /// <param name="clip">the 8-bit mono samples</param>
    /// <param name="volume">0..127</param>
    /// <param name="pan">0..127, 64 the middle</param>
    void Play(PcmClip clip, int volume, int pan);

    /// <summary>Stops the clip.</summary>
    void Stop();

    /// <summary>Whether a clip is still sounding.</summary>
    bool Playing { get; }
}

/// <summary>
/// The sound hardware the sound rules (<see cref="SoundEngine"/>) call, over the host's outputs: the game's digital samples (BVOC chunks of RESOURCE.GFF, played by an
/// <see cref="IPcmOutput"/>) and its music (the GSEQ chunks, or the LSEQ chunks for the MT-32: XMIDI sequences played by <see cref="XmidiPlayer"/> on an <see cref="IMidiPort"/>).
/// </summary>
/// <remarks>
/// What the original drives: the Miles Design audio interface library (AIL), loaded as the .ADV driver files SOUND.CFG names (MT-32 on an MPU-401 for the music, a Sound Blaster
/// Pro for the digital samples). The installed SOUND.CFG pairs the MT-32 driver with sequence type 4, so the original plays the GSEQ chunks on it; this device plays those (type 4) or,
/// on the emulated MT-32, the LSEQ chunks (type 3), with the
/// device state "digital voice independent of the sequences": sequence mode 0, so a sample plays while music plays. Sequences advance when <see cref="Tick"/> is called (the host's
/// audio thread does; tests call it by hand).
/// </remarks>
// orig: the stubs sub_446C6.. exe 0x39AC6.. (ISoundDevice documents each); the sample loader sub_43752 exe 0x38B52 (BVOC with the record's word +7 as the chunk id when the sequence
// mode is 0), the music loader sub_43644 exe 0x38A44 (the sequence chunk GSEQ for device type 4, id = the first byte of the music row DS:1674 + 3 * slot), the default sequence
// sub_464BF exe 0x3B8BF (CSEQ 1000)
// The fade-out the engine waits for (sub_45F75 polls the millisecond counter for the fade time, 5 seconds for the music opcode and the region arrival, with the game stopped) is waited for
// in a real session (<see cref="WaitsForFades"/>); tests answer "time is up" at once, and a sequence stopped in mid-fade then goes on fading in the background until silent.
// C: the General MIDI port is a device the player chooses: with it the timbres are the synthesizer's; the original loads the game's timbre file (STDPATCH.AD, sub_42E2A) into the card. With the FM port
// (<see cref="DarkSun.Core.Audio.Fm.FmMidiPort"/>) they are the game's. The original's FM cards play these same GSEQ sequences: the loader sub_43644 asks for an FSEQ chunk only for device
// types 1 and 2 and RESOURCE.GFF holds none (its sequence types are CSEQ, GSEQ, LSEQ and PSEQ), while for type 4 the timbre install loop of sub_42C2D (every type but 0 and 3) fetches
// each (bank, patch) of the sequence's timbre list from STDPATCH.AD.
// orig: the sequence status numbers of AIL_sequence_status (sub_44756, AIL id 0xAE): 1 playing, 2 done (ran to its end), 0 stopped. The native sound witness of music 12
// (sweeps/music/music12-o3, the AX after each status call): 1 for the playing sequence, 0 for the one AIL_stop_sequence had just stopped (the loader's release, sub_45A12).
// C: a sequence registered and not started is a stopped one (0); no recording asks its status before its start.
internal sealed class SdlSoundDevice(ISoundResources resources, IPcmOutput pcm, IMidiPort midi, SoundData data) : ISoundDevice, IMusicSlot
{
    private const int DigitalCapable = 1;
    private const int DigitalPlaying = 2;
    private const int DigitalDone = 3;
    private const int FirstVoiceChannel = 16;
    private const int LastVoiceChannel = 11;
    private const string SamplesType = "BVOC";
    private const string FmSamplesType = "FVOC";

    private readonly object _lock = new();
    private readonly Dictionary<int, XmidiPlayer> _sequences = [];
    private readonly HashSet<int> _stopped = [];
    private readonly List<XmidiPlayer> _retiring = [];
    private readonly HashSet<int> _lockedChannels = [];
    private readonly Stopwatch _wait = new();
    private SoundEngine? _engine;
    private int _nextHandle;
    private int _lastMusic = -1;
    private byte[]? _loadedSound;
    private PcmClip? _prepared;
    private int _volume = 127;
    private int _pan = 64;
    private double _carry;
    private long _ticksRun;

    /// <summary>Whether the engine's wait for a fade is real (the counter runs in milliseconds, as the original's timer interrupt makes it) or answered at once (the default, for tests).</summary>
    public bool WaitsForFades { get; set; }

    /// <summary>Run each time the engine polls the counter during a real wait (the host keeps its window answering).</summary>
    public Action? WhileWaiting { get; set; }

    /// <summary>The tick rate rounding the sequences are advanced at, per millisecond.</summary>
    private const double TicksPerMillisecond = XmidiPlayer.TicksPerSecond / 1000.0;

    /// <summary>A sequence's callback-trigger controller fired (the sequence handle and the value the game's callback receives); raised on the thread that advances the sequences.</summary>
    public event Action<int, int>? SequenceCallback;

    private XmidiPlayer NewPlayer(int handle, XmidiSequence sequence, IMidiPort midi)
    {
        var player = new XmidiPlayer(sequence, midi) { PassPatchBank = midi is FmMidiPort };
        player.Callback += value => SequenceCallback?.Invoke(handle, value);
        return player;
    }

    /// <summary>Sets an entry of the driver's control table in every sequence (what controller 115 reads).</summary>
    public void SetControl(int index, int value)
    {
        lock (_lock)
        {
            foreach (var player in _sequences.Values)
            {
                player.ControlTable[index] = value;
            }
        }
    }

    /// <summary>Gives the device the sound rules it reads the table and the device descriptor from.</summary>
    public void Bind(SoundEngine engine) => _engine = engine;

    /// <summary>The sequence handles that exist (for tests).</summary>
    public IReadOnlyCollection<int> Handles
    {
        get
        {
            lock (_lock)
            {
                return _sequences.Keys.ToArray();
            }
        }
    }

    /// <summary>The player of a sequence handle, or null.</summary>
    public XmidiPlayer? Player(int handle)
    {
        lock (_lock)
        {
            return _sequences.GetValueOrDefault(handle);
        }
    }

    /// <summary>Lets time pass for the sequences and the fades running in the background.</summary>
    public void Tick(double milliseconds)
    {
        lock (_lock)
        {
            _carry += milliseconds * TicksPerMillisecond;
            var ticks = (int)_carry;
            if (ticks <= 0)
            {
                return;
            }
            _carry -= ticks;
            Step(ticks);
        }
    }

    /// <summary>The driver's service ticks run so far (each one advances every sequence by one XMIDI tick).</summary>
    public long TicksRun
    {
        get
        {
            lock (_lock)
            {
                return _ticksRun;
            }
        }
    }

    /// <summary>Runs whole service ticks (a replay that follows the original's emulated time does; the host's thread uses <see cref="Tick"/>).</summary>
    public void RunTicks(int ticks)
    {
        lock (_lock)
        {
            Step(ticks);
        }
    }

    // orig: the driver's service routine runs once per timer interrupt of its own rate (120 Hz: the native sound witness's MPU-401 bursts fall on whole 1/120 s steps,
    // the recorder (not published)), each time advancing every sequence by one tick; so the sequences are stepped a tick at a time
    private void Step(int ticks)
    {
        Serving = true;
        try
        {
            StepServices(ticks);
        }
        finally
        {
            Serving = false;
        }
    }

    /// <summary>Whether a service tick is running (what the MIDI port is sent now comes from the sequences, not from a call of the sound rules).</summary>
    public bool Serving { get; private set; }

    private void StepServices(int ticks)
    {
        for (var tick = 0; tick < ticks; tick++)
        {
            _ticksRun++;
            foreach (var player in _sequences.Values.ToList())
            {
                player.Advance(1);
            }
            for (var i = _retiring.Count - 1; i >= 0; i--)
            {
                _retiring[i].Advance(1);
                if (!_retiring[i].FadingOut)
                {
                    _retiring[i].Stop();
                    _retiring.RemoveAt(i);
                }
            }
        }
    }

    /// <summary>Asks the active sequence to branch to a marker (the driver's queued track).</summary>
    // orig: AIL id 0xB5 (sub_447AA), which the trigger callback sub_41675 calls with the queued track (the native sound witness of music 12: the call comes from exe 0x36AFB, inside
    // the callback, during a music service, and the branch target's first events go out before the call returns)
    public bool Branch(int handle, int marker)
    {
        lock (_lock)
        {
            if (!_sequences.TryGetValue(handle, out var player))
            {
                return false;
            }
            Branched?.Invoke(handle, marker);
            if (Serving)
            {
                BranchTick = _ticksRun;
            }
            return player.Branch(marker);
        }
    }

    /// <summary>A branch was asked for (the handle, the marker), before it is taken.</summary>
    public event Action<int, int>? Branched;

    /// <summary>The service tick in which the last branch was taken (what the sequences send in the rest of that service comes from the branch call).</summary>
    public long BranchTick { get; private set; } = -1;

    // ---- MIDI voices

    /// <inheritdoc />
    public bool TimbreLoaded(int bank, int patch) => true;

    /// <inheritdoc />
    public void LoadTimbre(int bank, int patch)
    {
    }

    /// <inheritdoc />
    public void SendChannelMessage(int status, int data1, int data2)
    {
        var message = status & 0xFF;
        if (message is < 0x80 or >= 0xF0)
        {
            return;
        }
        lock (_lock)
        {
            midi.Send(message, data1 & 0x7F, data2 & 0x7F);
        }
    }

    /// <inheritdoc />
    // the voice sounds take the channels the sequences do not use (the highest first); the original locks one from the driver
    public int LockChannel()
    {
        lock (_lock)
        {
            for (var channel = FirstVoiceChannel; channel >= LastVoiceChannel; channel--)
            {
                if (_lockedChannels.Add(channel))
                {
                    return channel;
                }
            }
            return 0;
        }
    }

    /// <inheritdoc />
    public void ReleaseChannel(int channel)
    {
        lock (_lock)
        {
            if (_lockedChannels.Remove(channel))
            {
                midi.Send(0xB0 | (channel - 1), 123, 0);
            }
        }
    }

    // ---- sequences

    /// <inheritdoc />
    public int SequenceStatus(int sequence)
    {
        lock (_lock)
        {
            if (!_sequences.TryGetValue(sequence, out var player))
            {
                return 0;
            }
            return player.Playing && !_stopped.Contains(sequence) ? 1 : player.Finished && !_stopped.Contains(sequence) ? 2 : 0;
        }
    }

    /// <inheritdoc />
    public void StartSequence(int sequence)
    {
        lock (_lock)
        {
            if (_sequences.TryGetValue(sequence, out var player))
            {
                _stopped.Remove(sequence);
                player.Start();
            }
        }
    }

    /// <inheritdoc />
    public void StopSequence(int sequence)
    {
        lock (_lock)
        {
            if (!_sequences.TryGetValue(sequence, out var player))
            {
                return;
            }
            _stopped.Add(sequence);
            if (player.Playing && player.FadingOut)
            {
                // the fade the engine did not wait for finishes in the background; the handle itself reads as stopped
                _retiring.Add(player);
                _sequences[sequence] = NewPlayer(sequence, player.Sequence, midi);
                return;
            }
            player.Stop();
        }
    }

    /// <inheritdoc />
    public void ReleaseSequence(int sequence)
    {
        lock (_lock)
        {
            if (_sequences.Remove(sequence, out var player) && player.Playing && !_retiring.Contains(player))
            {
                player.Stop();
            }
            _stopped.Remove(sequence);
        }
    }

    /// <inheritdoc />
    public void SetSequenceVolume(int sequence, int volume, int milliseconds)
    {
        lock (_lock)
        {
            if (_sequences.TryGetValue(sequence, out var player))
            {
                player.SetVolume(volume, milliseconds);
            }
        }
    }

    /// <inheritdoc />
    public int SequenceVolume(int sequence)
    {
        lock (_lock)
        {
            return _sequences.TryGetValue(sequence, out var player) ? player.Volume : -1;
        }
    }

    /// <inheritdoc />
    // DORMANT: the sequence kinds of the sound table (SoundEngine.Start: never reached, the FM-path test cannot hold); no resource is known for the index
    public int PrepareSequence(int index) => -1;

    // ---- music

    /// <inheritdoc />
    // orig: sub_43644 begins "3931:0290 = 0; if (byte 3931:02B3) sub_45A12();": the sequence the device holds is stopped (AIL_stop_sequence when its status is 1, no fade) and
    // released (AIL_release_sequence_handle) before the new one is read, also when the chunk then turns out to be missing. The music start sub_46402 (the movie's music cue,
    // op 0x64) has no pump of its own, so this release is what silences the music playing before it (GitHub issue #12: the title's music 17 went on under the arena scene's
    // cue 27 and every music after it, on any synthesizer). A sequence the pump already stopped in mid-fade keeps fading in the background (StopSequence).
    public int LoadMusic(int sound)
    {
        lock (_lock)
        {
            if (_lastMusic >= 0)
            {
                ReleaseRetired(_lastMusic);
                _lastMusic = -1;
            }
        }
        var type = SequenceType();
        var bytes = resources.Read(type, data.SequenceResource(sound));
        // orig: sub_43644: a chunk the archive does not hold is reported and the loader returns with no new handle and no failure (ISoundDevice.MissingMusic)
        return bytes is null ? ISoundDevice.MissingMusic : Create(bytes);
    }

    /// <inheritdoc />
    // the original's order: the held sequence is released before the read (differential sound-v1)
    public int LoadDefaultMusic() => DefaultMusic.Load(this);

    bool IMusicSlot.HoldsMusic
    {
        get
        {
            lock (_lock)
            {
                return _lastMusic >= 0;
            }
        }
    }

    void IMusicSlot.ReleaseMusic()
    {
        lock (_lock)
        {
            ReleaseRetired(_lastMusic);
            _lastMusic = -1;
        }
    }

    byte[]? IMusicSlot.ReadMusic(string type, int id) => resources.Read(type, id);

    int IMusicSlot.CreateMusic(byte[] bytes) => Create(bytes);

    private int Create(byte[] bytes)
    {
        var sequences = Xmidi.Parse(bytes);
        if (sequences.Count == 0)
        {
            return -1;
        }
        lock (_lock)
        {
            var handle = _nextHandle++;
            _sequences[handle] = NewPlayer(handle, sequences[0], midi);
            _lastMusic = handle;
            return handle;
        }
    }

    // stops and forgets a sequence the engine replaced
    private void ReleaseRetired(int handle)
    {
        if (_sequences.Remove(handle, out var player))
        {
            player.Stop();
            _stopped.Remove(handle);
        }
    }

    // the sequence chunk of the device type: 0 PSEQ, 1 and 2 FSEQ, 3 LSEQ, 4 GSEQ
    private string SequenceType() => (_engine?.Info.Type ?? 4) switch
    {
        0 => "PSEQ",
        1 or 2 => "FSEQ",
        3 => "LSEQ",
        _ => "GSEQ",
    };

    /// <inheritdoc />
    public void ResetCounter()
    {
        lock (_lock)
        {
            _wait.Restart();
        }
    }

    /// <inheritdoc />
    // orig: the timer handler at exe 0x3750C (seg 3172) adds 0x0A to the word 3931:02AF on every tick, and sub_45F75 (exe 0x3B375) resets it to 0 and polls it in an empty loop until it reaches
    // the fade time (the wait the music change makes: 5000 for the Music opcode and the region arrival, 2500 elsewhere); the game does not run meanwhile
    // C: sub_42BD8 registers the handler with sub_4438D(h, 0x2710): 10000 microseconds, 100 Hz, so with 10 added per tick the counter is milliseconds.
    public int Counter
    {
        get
        {
            if (!WaitsForFades)
            {
                return 0xFFFF;
            }
            WhileWaiting?.Invoke();
            Thread.Sleep(1);
            return (int)_wait.ElapsedMilliseconds & 0xFFFF;
        }
    }

    // ---- digital samples

    /// <inheritdoc />
    // orig: AIL id 0x7C answers 2 while a sample plays and 3 when it is done: the native sound witness (sweeps/fights/gpl006-o2, the AX after each of the 6 call sites)
    // answers 3 at every one of its 42 status calls, before the first sample of the stage and between samples; the sound rules test only for 2
    public int DigitalStatus() => pcm.Playing ? DigitalPlaying : DigitalDone;

    /// <inheritdoc />
    public void StopDigital() => pcm.Stop();

    /// <inheritdoc />
    public void StartDigital()
    {
        if (_prepared is { } clip)
        {
            pcm.Play(clip, _volume, _pan);
        }
    }

    /// <inheritdoc />
    public void SetDigitalVolume(int volume) => _volume = Math.Clamp(volume, 0, 127);

    /// <inheritdoc />
    public void SetDigitalPan(int pan) => _pan = Math.Clamp(pan, 0, 127);

    /// <inheritdoc />
    public void FormatSample(int block) => _prepared = _loadedSound is { } file ? VocSample.Parse(file, block & 0xFFFF) : null;

    /// <inheritdoc />
    // AIL id 0x85 registers the buffer; FormatSample prepares the clip each time, so there is nothing more to do
    public void RegisterSample(int block)
    {
    }

    /// <inheritdoc />
    // orig: sub_43752 exe 0x38B52: with the device's digital flag, sequence mode 0 reads BVOC chunk = the record's word +7; otherwise the record's byte +5, when set, names another
    // entry whose word +7 is the BVOC id, and when not set the chunk is FVOC with the record's own id
    public bool LoadSound(int sound)
    {
        var engine = _engine ?? throw new InvalidOperationException("The device is not bound to a sound engine.");
        if ((engine.Info.Flags & DigitalCapable) == 0)
        {
            return false;
        }
        var record = engine.Table[(byte)sound].Descriptor;
        string type = SamplesType;
        int id = record.Resource;
        if (engine.Info.SequenceMode != 0)
        {
            if (record.Bytes[5] != 0)
            {
                id = engine.Table[record.Bytes[5]].Descriptor.Resource;
            }
            else
            {
                type = FmSamplesType;
            }
        }
        var bytes = resources.Read(type, id);
        if (bytes is null || VocSample.Parse(bytes) is null)
        {
            return false;
        }
        _loadedSound = bytes;
        return true;
    }
}
