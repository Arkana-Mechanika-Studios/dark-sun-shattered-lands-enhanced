namespace DarkSun.Core.Audio;

/// <summary>Where a sequencer sends MIDI messages (a General MIDI synthesizer, the FM synthesizer, an MT-32).</summary>
public interface IMidiPort
{
    /// <summary>Sends one channel voice message: the status byte (command and channel) and its data bytes.</summary>
    void Send(int status, int data1, int data2);

    /// <summary>Sends a whole system exclusive message (0xF0 .. 0xF7); a port that has no use for one drops it.</summary>
    void SendSystemExclusive(ReadOnlySpan<byte> message)
    {
    }
}

/// <summary>
/// Plays an XMIDI sequence on a MIDI port, advanced by the caller: the loops (FOR / NEXT), the immediate branch to a marker, the note durations, the sequence volume
/// and its timed ramps. It sends only channel messages; it never reads a clock.
/// </summary>
/// <remarks>
/// The sequence volume scales controller 7 (channel volume) by volume / 100, rounded down and at most 127: a controller 7 the file sends is kept and sent scaled, and a volume change
/// (a ramp steps once per tick, its volume the whole part of the way from the start) sends the scaled volume of every channel the file has given a volume, in channel order. A
/// channel the file never gave a volume is sent none.
/// </remarks>
// orig: the AIL sequencer behind AIL_start_sequence / AIL_stop_sequence / AIL_set_sequence_volume / AIL_branch_index (ISoundDevice; stubs sub_44744, sub_4474A, sub_44768 exe 0x39B44,
// 0x39B4A, 0x39B68); the AIL source was not consulted
// orig: the native sound witness of music 12 (sweeps/music/music12-o3, the recorder (not published): the MPU-401 messages after AIL_start_sequence): the start sends
// no volume of its own (the file's controller 7 events, scaled by the volume 0 the transition set, are the only ones), the fade-in to 100 over 5000 ms (600 ticks) changes the
// volume every 6 ticks (100 * t / 600 rounded down), each change sends controller 7 to the eight channels that had one in the file (not to channel 9, which had controller 91
// only), and the volumes at 100 are the file's (127 stays 127), at 4 they are the file's * 4 / 100 rounded down (127 -> 5, 90 -> 3)
// the controller 114 (patch bank) is dropped unless PassPatchBank (the FM device); a loop that has run its count is left, a BREAK (value below 64) leaves the loop at once
// C: the indirect prefix 115 applies to the next callback only (the probe showed it on 119); without a registered indirect array it has no effect (AIL code, outside DSUN.EXE)
public sealed class XmidiPlayer(XmidiSequence sequence, IMidiPort port)
{
    /// <summary>The XMIDI tick rate.</summary>
    public const int TicksPerSecond = 120;

    private const int MaximumVolume = 127;
    private const int FullScale = 100;
    private const long RampServiceMicroseconds = 8300;
    private const int DefaultVolume = 90;
    private const int VolumeController = 7;
    private const int AllNotesOff = 123;

    private readonly int[] _channelVolume = new int[16];
    private readonly bool[] _used = new bool[16];
    // the sounding notes in slots: a new note takes the first free slot, and the notes that end together end in slot order
    // orig: music 12's native witness: two notes of channel 10 ending at one service went out the later-started first, the slot the earlier note had freed (every other
    // service with several note ends sent them in start order)
    private readonly List<(long Time, int Channel, int Note)?> _held = [];
    private readonly Stack<Loop> _loops = new();
    private long _now;
    private long _nextEvent;
    private int _index;
    private int _indirect = -1;
    private bool _jumped;
    private bool _serving;
    private int _sent = MaximumVolume;
    // orig: a registered sequence's volume is 90 until one is set: sweeps/music/music12-o3 has the new sequence's first services before the transition's volume call
    // (AIL_start_sequence returned at music service 604, AIL_set_sequence_volume(0, 0) came after service 606), and the first sends the file's controller 7 values scaled by
    // 90 (100 -> 90, 110 -> 99; the replay's volume chain equals the original's); in a capture where the volume call came before the first service they went out scaled by 0
    private int _volume = DefaultVolume;
    private int _rampFrom;
    private int _rampTo;
    private long _rampLength;
    private long _rampServices;

    private sealed class Loop(int start, int count)
    {
        public int Start { get; } = start;
        public int Count { get; } = count;
        public int Done { get; set; }
    }

    /// <summary>Whether the patch bank select (controller 114) is sent to the port; the FM driver chooses its timbre bank by it, a General MIDI port is not given it.</summary>
    public bool PassPatchBank { get; set; }

    /// <summary>The sequence this plays.</summary>
    public XmidiSequence Sequence { get; } = sequence;

    /// <summary>Whether the sequence is started and not finished.</summary>
    public bool Playing { get; private set; }

    /// <summary>Whether it has run to its end (stopping it does not set this).</summary>
    public bool Finished { get; private set; }

    /// <summary>The sequence volume now, 0..127 (a ramp is part-way).</summary>
    public int Volume => _volume;

    /// <summary>Whether a ramp to silence is running.</summary>
    public bool FadingOut => _rampLength > 0 && _rampTo <= 0;

    /// <summary>The index of the next event.</summary>
    public int Position => _index;

    /// <summary>Time in ticks since the start.</summary>
    public long Now => _now;

    /// <summary>
    /// Raised for every callback-trigger controller (119) with the value the game's callback receives: the controller's value, or, when controller 115 came just before, the entry of
    /// <see cref="ControlTable"/> that 115 named.
    /// </summary>
    // orig: Recorded-cinematic ail-driver.json: of the controllers 110..120 only 119 calls the game's trigger callback; 115 supplies an indirect value (prefix 115/127
    // then 119/85 called back with 0, the control-table entry 127)
    public event Action<int>? Callback;

    /// <summary>The driver's control table (entries 0..127) that controller 115 reads; every entry is 0 until the game sets one.</summary>
    public int[] ControlTable { get; } = new int[128];

    /// <summary>Starts the sequence from its first event.</summary>
    public void Start()
    {
        Reset();
        Playing = Sequence.Events.Count > 0;
        Finished = !Playing;
        if (Playing)
        {
            _nextEvent = Sequence.Events[0].Delay;
        }
    }

    /// <summary>Stops it: the held notes end, the volume stays.</summary>
    public void Stop()
    {
        if (Playing)
        {
            ReleaseAll();
        }
        Playing = false;
    }

    /// <summary>Sets the volume, reached over <paramref name="milliseconds"/> (0 at once).</summary>
    public void SetVolume(int volume, int milliseconds)
    {
        volume = Math.Clamp(volume, 0, MaximumVolume);
        if (milliseconds <= 0)
        {
            // a set at once ends any ramp (an earlier ramp's target must not come back at the next service)
            _volume = volume;
            _rampLength = 0;
            Apply();
            return;
        }
        _rampFrom = _volume;
        _rampTo = volume;
        _rampLength = milliseconds * 1000L;
        _rampServices = 0;
    }

    /// <summary>Jumps to the branch marker at once (at the driver's service time, not at a loop end); false when the sequence has no such marker.</summary>
    // orig: Recorded-cinematic ail-driver.json: a main-context AIL branch request four BIOS ticks into a sequence whose infinite FOR loop was about to emit marker 91 produced marker 92 in the same BIOS
    // tick as the request, and 91 never; "AIL takes this branch immediately at service time; it does not wait for NEXT or a generic loop end"
    public bool Branch(int marker)
    {
        var at = Sequence.MarkerAfter(marker);
        if (at < 0)
        {
            return false;
        }
        if (Playing)
        {
            _loops.Clear();
            ReleaseAll();
            Next(at);
            _jumped = true;
            // the marker's own events go out before the call returns (marker 92 in the request's tick; music12-o3: the target's notes come with the trigger
            // callback's branch call); during a service the service goes on with them itself
            if (!_serving)
            {
                SendDue();
            }
        }
        return true;
    }

    /// <summary>Lets time pass, one service at a time: at each, the held notes that are due end and the events that are due are sent (in time order, a note end first at the same
    /// time), then the volume ramp steps; then the sequence's time moves on by one tick.</summary>
    // orig: the native sound witness of music 12 (sweeps/music/music12-o3, messages grouped by the AIL timer's music service): the file's time-0 events go out at the first
    // service after the start, and at a service where they meet the note events go out before the ramp's controller 7 messages
    // C: a stopped or finished sequence is not served: its ramp does not step (music 12's fade-out stopped one step short of 0 and sent nothing more)
    public void Advance(int ticks)
    {
        _serving = true;
        try
        {
            for (var step = 0; step < ticks && Playing; step++)
            {
                SendDue();
                if (Playing)
                {
                    StepRamp();
                }
                _now++;
            }
        }
        finally
        {
            _serving = false;
        }
    }

    // the note ends and the events due now, in time order (a note end first at the same time)
    private void SendDue()
    {
        while (Playing)
        {
            var off = _held.Where(h => h is not null).Select(h => h!.Value.Time).DefaultIfEmpty(long.MaxValue).Min();
            var due = _index < Sequence.Events.Count ? _nextEvent : long.MaxValue;
            var time = Math.Min(off, due);
            if (time == long.MaxValue)
            {
                Finish();
                break;
            }
            if (time > _now)
            {
                break;
            }
            if (off <= due)
            {
                EndNotes(off);
            }
            else
            {
                Play();
            }
        }
    }

    private void Play()
    {
        var e = Sequence.Events[_index];
        var channel = e.Status & 0x0F;
        switch (e.Status & 0xF0)
        {
            case 0x90:
                port.Send(e.Status, e.Data1, e.Data2);
                if (e.Data2 != 0)
                {
                    var slot = _held.IndexOf(null);
                    (long, int, int)? note = (_now + Math.Max(e.Duration, 1), channel, e.Data1);
                    if (slot < 0)
                    {
                        _held.Add(note);
                    }
                    else
                    {
                        _held[slot] = note;
                    }
                }
                break;
            case 0xB0:
                if (Controller(e, channel))
                {
                    return;
                }
                break;
            case 0xC0 or 0xD0:
                port.Send(e.Status, e.Data1, 0);
                break;
            case 0xF0:
                // a system exclusive event goes out whole, in its place in the sequence (none of the game's sequences has one)
                if (e.Message is { } message)
                {
                    port.SendSystemExclusive(message);
                }
                break;
            default:
                port.Send(e.Status, e.Data1, e.Data2);
                break;
        }
        Next(_index + 1);
    }

    // a controller event; true when it moved the event pointer itself
    private bool Controller(XmidiEvent e, int channel)
    {
        switch (e.Data1)
        {
            case XmidiEvent.ForLoop:
                _loops.Push(new Loop(_index + 1, e.Data2));
                return false;
            case XmidiEvent.NextLoop:
                return EndLoop(e);
            case XmidiEvent.Callback:
                var value = _indirect >= 0 ? ControlTable[_indirect] : e.Data2;
                _indirect = -1;
                // a branch the callback asks for moves the event pointer: the event after the trigger is not the next one
                _jumped = false;
                Callback?.Invoke(value);
                return _jumped;
            case XmidiEvent.IndirectControl:
                _indirect = e.Data2;
                return false;
            case XmidiEvent.BranchMarker:
                return false;
            case XmidiEvent.PatchBankSelect:
                // the patch bank select is for the timbre loader of an FM device (FmMidiPort); a General MIDI synthesizer is not sent it
                if (PassPatchBank)
                {
                    port.Send(e.Status, e.Data1, e.Data2);
                }
                return false;
            case VolumeController:
                _channelVolume[channel] = e.Data2;
                _used[channel] = true;
                port.Send(e.Status, VolumeController, Scaled(e.Data2));
                return false;
            default:
                port.Send(e.Status, e.Data1, e.Data2);
                return false;
        }
    }

    private bool EndLoop(XmidiEvent e)
    {
        if (_loops.Count == 0)
        {
            return false;
        }
        var loop = _loops.Peek();
        if (e.Data2 < XmidiEvent.RepeatThreshold)
        {
            _loops.Pop();
            return false;
        }
        loop.Done++;
        if (loop.Count == 0 || loop.Done < loop.Count)
        {
            Next(loop.Start);
            return true;
        }
        _loops.Pop();
        return false;
    }

    // the event at an index is next, its delay counted from now
    private void Next(int index)
    {
        _index = index;
        if (index < Sequence.Events.Count)
        {
            _nextEvent = _now + Sequence.Events[index].Delay;
        }
    }

    private void EndNotes(long time)
    {
        for (var slot = 0; slot < _held.Count; slot++)
        {
            if (_held[slot] is { } held && held.Time <= time)
            {
                port.Send(0x80 | held.Channel, held.Note, 0);
                _held[slot] = null;
            }
        }
    }

    private void Finish()
    {
        Playing = false;
        Finished = true;
        ReleaseAll();
    }

    private void ReleaseAll()
    {
        foreach (var held in _held)
        {
            if (held is { } note)
            {
                port.Send(0x80 | note.Channel, note.Note, 0);
            }
        }
        _held.Clear();
    }

    private void Reset()
    {
        ReleaseAll();
        _loops.Clear();
        _index = 0;
        _now = 0;
        _nextEvent = 0;
        _indirect = -1;
        Array.Clear(_channelVolume);
        Array.Clear(_used);
        _rampLength = 0;
        // the volume now is what the channels will be sent: a volume call that does not change it sends nothing (music 12: the transition's volume 0 after the start)
        _sent = _volume;
    }

    // the ramp's time: one more service than have run since the call, this one included, of RampServiceMicroseconds each; the volume is the whole part of the way (integer
    // arithmetic, the quotient truncated) and the target once the time reaches the ramp's length
    // orig: music 12's native sound witness (a capture with its raw trace kept; the MPU-401 messages grouped by the AIL timer's music service): the ramp to 100 over 5000 ms
    // sends volume n at the 6n-th service after the call for n <= 41, the (6n+1)-th for 42..83 and the (6n+2)-th for 84..99, and 100 at the 602nd: volume = 100 * (services + 1)
    // * p / 5000000 rounded down fits every step for p in 8292..8300 us and for no p of 8333 (1/120 s); 8300 is taken, and the volume chains of the published music packets
    // (sweeps/music/*-o3, music13-o6) replay equal under it
    private void StepRamp()
    {
        if (_rampLength > 0)
        {
            _rampServices++;
            var elapsed = (_rampServices + 1) * RampServiceMicroseconds;
            if (elapsed >= _rampLength)
            {
                _volume = _rampTo;
                _rampLength = 0;
            }
            else
            {
                _volume = _rampFrom + (int)((_rampTo - _rampFrom) * elapsed / _rampLength);
            }
        }
        Apply();
    }

    // resends the channel volumes when the integer volume changed
    private void Apply()
    {
        if (Volume == _sent)
        {
            return;
        }
        _sent = Volume;
        for (var channel = 0; channel < 16; channel++)
        {
            if (_used[channel])
            {
                port.Send(0xB0 | channel, VolumeController, Scaled(_channelVolume[channel]));
            }
        }
    }

    private int Scaled(int channelVolume) => Math.Min(MaximumVolume, channelVolume * _volume / FullScale);
}
