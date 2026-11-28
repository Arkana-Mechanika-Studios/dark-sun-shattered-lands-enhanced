namespace DarkSun.Core.Audio.Fm;

/// <summary>
/// A MIDI port that plays on an OPL2 chip with the game's own FM timbres: the part of the Miles AdLib driver that turns a sequence's channel messages into chip registers. Nine
/// voices; a note takes a free voice (or the oldest sounding one), programs it from the timbre of the channel's patch bank (controller 114) and program, and keys it on; the channel
/// volume (controller 7), expression (controller 11), the note's velocity and the pitch bend set the level and the frequency. MIDI channel 10 plays percussion: bank 127, the note
/// names the timbre and the timbre's transpose byte is the note it sounds at.
/// </summary>
/// <remarks>
/// The sequences' own pace comes from <see cref="XmidiPlayer"/>; <see cref="Render"/> turns what they have sent into stereo samples, from any thread (the port locks).
/// DIVERGENCE: the level curve (velocity and volume to carrier attenuation, 0.75 dB steps in the chip), the voice stealing and the bend range (two semitones) are this project's choices;
/// the original's driver code was not read. The timbre bytes themselves are the original's.
/// </remarks>
// orig: the AIL FM driver the game loads for an AdLib-class device (SOUND.CFG names the .ADV files; timbres from STDPATCH.AD, AilTimbreBank); the chip rules are the YM3812's (OplChip)
public sealed class FmMidiPort : IMidiPort
{
    private const int Voices = 9;
    private const int PercussionChannel = 9;
    private const int PercussionBank = 127;
    private const int BankController = 114;
    private const int VolumeController = 7;
    private const int ExpressionController = 11;
    private const int AllSoundOff = 120;
    private const int AllNotesOff = 123;
    private const int BendRangeSemitones = 2;

    private static readonly int[] OperatorOffset = [0, 1, 2, 8, 9, 10, 16, 17, 18];

    private sealed class Voice
    {
        public int Channel = -1;
        public int Note = -1;
        public int Velocity;
        public int Sounded;
        public long Age;
        public FmTimbre? Timbre;
        public bool Keyed;
    }

    private sealed class ChannelState
    {
        public int Program;
        public int Bank;
        public int Volume = 127;
        public int Expression = 127;
        public int Bend = 8192;
    }

    private readonly object _lock = new();
    private readonly OplChip _chip = new();
    private readonly AilTimbreBank _timbres;
    private readonly Voice[] _voice = Enumerable.Range(0, Voices).Select(_ => new Voice()).ToArray();
    private readonly ChannelState[] _channel = Enumerable.Range(0, 16).Select(_ => new ChannelState()).ToArray();
    private readonly List<(int Register, int Value)> _writes = [];
    private long _clock;
    private double _fraction = 2;
    private short _last;
    private short _next;

    /// <summary>Makes the port over a timbre file.</summary>
    public FmMidiPort(AilTimbreBank timbres)
    {
        _timbres = timbres;
        // the chip's waveform select enabled, as the Miles drivers set it
        Write(0x01, 0x20);
        Write(0x08, 0x00);
        Write(0xBD, 0x00);
    }

    /// <summary>The chip behind the port.</summary>
    public OplChip Chip => _chip;

    /// <summary>Every register write made so far, in order, when <see cref="Recording"/> is on.</summary>
    public IReadOnlyList<(int Register, int Value)> Writes
    {
        get
        {
            lock (_lock)
            {
                return [.. _writes];
            }
        }
    }

    /// <summary>Whether register writes are recorded in <see cref="Writes"/> (tests; off by default).</summary>
    public bool Recording { get; set; }

    /// <inheritdoc />
    public void Send(int status, int data1, int data2)
    {
        lock (_lock)
        {
            var channel = status & 0x0F;
            switch (status & 0xF0)
            {
                case 0x80:
                    NoteOff(channel, data1);
                    break;
                case 0x90:
                    if (data2 == 0)
                    {
                        NoteOff(channel, data1);
                    }
                    else
                    {
                        NoteOn(channel, data1, data2);
                    }
                    break;
                case 0xB0:
                    Controller(channel, data1, data2);
                    break;
                case 0xC0:
                    _channel[channel].Program = data1 & 0x7F;
                    break;
                case 0xE0:
                    _channel[channel].Bend = (data1 & 0x7F) | (data2 & 0x7F) << 7;
                    for (var i = 0; i < Voices; i++)
                    {
                        if (_voice[i].Keyed && _voice[i].Channel == channel)
                        {
                            Frequency(i, _voice[i]);
                        }
                    }
                    break;
            }
        }
    }

    /// <summary>Renders stereo (the mono chip twice) 16-bit frames at an output rate, resampling the chip's 49716 Hz by linear interpolation.</summary>
    /// <param name="frames">interleaved left and right samples, two per frame</param>
    /// <param name="rate">the output sample rate</param>
    public void Render(Span<short> frames, int rate)
    {
        lock (_lock)
        {
            var step = (double)OplChip.SampleRate / rate;
            Span<short> one = stackalloc short[1];
            for (var i = 0; i + 1 < frames.Length; i += 2)
            {
                while (_fraction >= 1.0)
                {
                    _fraction -= 1.0;
                    _last = _next;
                    _chip.Generate(one);
                    _next = one[0];
                }
                var value = (short)(_last + (_next - _last) * _fraction);
                frames[i] = frames[i + 1] = value;
                _fraction += step;
            }
        }
    }

    private void Controller(int channel, int controller, int value)
    {
        var state = _channel[channel];
        switch (controller)
        {
            case BankController:
                state.Bank = value;
                break;
            case VolumeController:
                state.Volume = value;
                Refresh(channel);
                break;
            case ExpressionController:
                state.Expression = value;
                Refresh(channel);
                break;
            case AllSoundOff or AllNotesOff:
                for (var i = 0; i < Voices; i++)
                {
                    if (_voice[i].Keyed && _voice[i].Channel == channel)
                    {
                        Release(i);
                    }
                }
                break;
        }
    }

    private void Refresh(int channel)
    {
        for (var i = 0; i < Voices; i++)
        {
            if (_voice[i].Keyed && _voice[i].Channel == channel)
            {
                Levels(i, _voice[i]);
            }
        }
    }

    private FmTimbre? TimbreFor(int channel, int note)
    {
        if (channel == PercussionChannel)
        {
            return _timbres.Find(PercussionBank, note);
        }
        var state = _channel[channel];
        return _timbres.Find(state.Bank, state.Program) ?? _timbres.Find(0, state.Program);
    }

    private void NoteOn(int channel, int note, int velocity)
    {
        var timbre = TimbreFor(channel, note);
        if (timbre is null)
        {
            return;
        }
        // a repeated key of the same note on the channel retriggers its voice
        var index = Array.FindIndex(_voice, v => v.Keyed && v.Channel == channel && v.Note == note);
        if (index < 0)
        {
            index = Allocate();
        }
        var voice = _voice[index];
        if (voice.Keyed || _chip.KeyDown(index))
        {
            Write(0xB0 + index, 0);
        }
        voice.Channel = channel;
        voice.Note = note;
        voice.Velocity = velocity;
        voice.Timbre = timbre;
        voice.Age = ++_clock;
        voice.Sounded = channel == PercussionChannel ? timbre.Transpose : note + timbre.Transpose;
        Program(index, timbre);
        voice.Keyed = true;
        Levels(index, voice);
        Frequency(index, voice);
    }

    private void NoteOff(int channel, int note)
    {
        for (var i = 0; i < Voices; i++)
        {
            if (_voice[i].Keyed && _voice[i].Channel == channel && _voice[i].Note == note)
            {
                Release(i);
            }
        }
    }

    private void Release(int index)
    {
        var voice = _voice[index];
        voice.Keyed = false;
        var (fnum, block) = Split(voice, _channel[voice.Channel].Bend);
        Write(0xB0 + index, block << 2 | fnum >> 8);
    }

    private int Allocate()
    {
        for (var i = 0; i < Voices; i++)
        {
            if (!_voice[i].Keyed && !_chip.ChannelActive(i))
            {
                return i;
            }
        }
        var released = -1;
        for (var i = 0; i < Voices; i++)
        {
            if (!_voice[i].Keyed && (released < 0 || _voice[i].Age < _voice[released].Age))
            {
                released = i;
            }
        }
        if (released >= 0)
        {
            return released;
        }
        var oldest = 0;
        for (var i = 1; i < Voices; i++)
        {
            if (_voice[i].Age < _voice[oldest].Age)
            {
                oldest = i;
            }
        }
        return oldest;
    }

    private void Program(int index, FmTimbre timbre)
    {
        var m = OperatorOffset[index];
        WriteOperator(m, timbre.Modulator);
        WriteOperator(m + 3, timbre.Carrier);
        Write(0xC0 + index, timbre.Feedback);
    }

    private void WriteOperator(int offset, byte[] registers)
    {
        Write(0x20 + offset, registers[0]);
        Write(0x40 + offset, registers[1]);
        Write(0x60 + offset, registers[2]);
        Write(0x80 + offset, registers[3]);
        Write(0xE0 + offset, registers[4]);
    }

    // the carrier's (and, for an additive voice, the modulator's) total level raised by the attenuation the velocity and the channel volumes ask for
    private void Levels(int index, Voice voice)
    {
        if (voice.Timbre is not { } timbre)
        {
            return;
        }
        var state = _channel[voice.Channel];
        var level = voice.Velocity / 127.0 * (state.Volume / 127.0) * (state.Expression / 127.0);
        var attenuation = level <= 0 ? 63 : Math.Clamp((int)Math.Round(-20 * Math.Log10(level) / 0.75), 0, 63);
        var m = OperatorOffset[index];
        var carrier = timbre.Carrier[1];
        Write(0x40 + m + 3, (carrier & 0xC0) | Math.Min(63, (carrier & 0x3F) + attenuation));
        if ((timbre.Feedback & 1) != 0)
        {
            var modulator = timbre.Modulator[1];
            Write(0x40 + m, (modulator & 0xC0) | Math.Min(63, (modulator & 0x3F) + attenuation));
        }
    }

    private static (int Fnum, int Block) Split(Voice voice, int bend)
    {
        var semitone = voice.Sounded + (bend - 8192) * BendRangeSemitones / 8192.0;
        var frequency = 440.0 * Math.Pow(2, (semitone - 69) / 12.0);
        for (var block = 0; block < 8; block++)
        {
            var fnum = (int)Math.Round(frequency * (1 << (20 - block)) / OplChip.SampleRate);
            if (fnum < 1024)
            {
                return (Math.Max(fnum, 0), block);
            }
        }
        return (1023, 7);
    }

    private void Frequency(int index, Voice voice)
    {
        var (fnum, block) = Split(voice, _channel[voice.Channel].Bend);
        Write(0xA0 + index, fnum & 0xFF);
        Write(0xB0 + index, (voice.Keyed ? 0x20 : 0) | block << 2 | fnum >> 8);
    }

    private void Write(int register, int value)
    {
        if (Recording)
        {
            _writes.Add((register, value));
        }
        _chip.Write(register, value);
    }
}
