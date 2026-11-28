namespace DarkSun.Core.Audio.Fm;

/// <summary>
/// A two-operator FM synthesizer of the Yamaha YM3812 (OPL2) family, written for this project from the chip's documented behaviour (the YM3812 application manual's register
/// map, frequency formula, envelope rates, key scaling, tremolo and vibrato depths and the four waveforms). Not derived from any other emulator's source; GPL-3.0-or-later like the
/// rest of the project.
/// </summary>
/// <remarks>
/// Nine two-operator channels (additive or frequency-modulated, with the first operator's feedback), the four waveforms (register 0x01 bit 5 enables them), the amplitude (tremolo) and
/// pitch (vibrato) low-frequency oscillators, key scaling of level and of rate, and the attack, decay, sustain and release envelope. The rhythm mode (register 0xBD bit 5) is not
/// modelled: the game's FM music plays its percussion on ordinary voices (the Miles drivers' timbre bank 127).
/// DIVERGENCE (the opt-in FM port only): the envelope and the oscillators follow the manual's rates and depths, not the chip's cycle-exact 36-slot pipeline; the output is mono, one
/// sample per 1/49716 s.
/// </remarks>
// orig: the AIL FM drivers the game's SOUND.CFG family names (an AdLib / OPL2 chip behind ADLIB.ADV); the chip behaviour is the Yamaha YM3812's, from its documentation
public sealed class OplChip
{
    /// <summary>The chip's sample rate: its 3.579545 MHz clock divided by 72.</summary>
    public const int SampleRate = 49716;

    private const int Operators = 18;
    private const int Channels = 9;

    // the registers (a chip register is addressed by one byte)
    private const int WaveformSelectRegister = 0x01;
    private const int NoteSelectRegister = 0x08;
    private const int DepthRegister = 0xBD;
    private const int TremoloVibratoGroup = 0x20;
    private const int LevelGroup = 0x40;
    private const int AttackDecayGroup = 0x60;
    private const int SustainReleaseGroup = 0x80;
    private const int WaveformGroup = 0xE0;
    private const int LastOperatorOffset = 0x15;
    private const int FrequencyLowGroup = 0xA0;
    private const int FrequencyHighGroup = 0xB0;
    private const int FeedbackGroup = 0xC0;

    // the multiplier register (0..15) in half units
    private static readonly int[] MultiplierTimes2 = [1, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 20, 24, 24, 30, 30];

    // key scale level by the top four bits of the frequency number (the manual's table), and the shift the two KSL bits select (0 dB, 3 dB, 1.5 dB and 6 dB per octave)
    private static readonly int[] KslRom = [0, 32, 40, 45, 48, 51, 53, 55, 56, 58, 59, 60, 61, 62, 63, 64];
    private static readonly int[] KslShift = [8, 1, 2, 0];

    // the pattern of increments within a group of eight envelope ticks for the four sub-rates
    private static readonly int[][] StepPattern =
    [
        [0, 1, 0, 1, 0, 1, 0, 1],
        [0, 1, 0, 1, 1, 1, 0, 1],
        [0, 1, 1, 1, 0, 1, 1, 1],
        [0, 1, 1, 1, 1, 1, 1, 1],
    ];

    private static readonly int[] LogSineTable = BuildLogSin();
    private static readonly int[] ExpTable = BuildExp();

    private enum Phase
    {
        Off,
        Attack,
        Decay,
        Sustain,
        Release,
    }

    private sealed class Operator
    {
        public int Multiplier;
        public bool Tremolo;
        public bool Vibrato;
        public bool Sustained;
        public bool KeyScaleRate;
        public int KeyScaleLevel;
        public int TotalLevel;
        public int AttackRate;
        public int DecayRate;
        public int SustainLevel;
        public int ReleaseRate;
        public int Waveform;
        public int PhaseCounter;
        public int Envelope = 511;
        public Phase State = Phase.Off;
        public int Output;
        public int PreviousOutput;
    }

    private readonly Operator[] _operators = Enumerable.Range(0, Operators).Select(_ => new Operator()).ToArray();
    private readonly int[] _frequencyNumber = new int[Channels];
    private readonly int[] _block = new int[Channels];
    private readonly bool[] _keyOn = new bool[Channels];
    private readonly int[] _feedback = new int[Channels];
    private readonly bool[] _additive = new bool[Channels];
    private readonly int[] _stepFraction = new int[Operators];
    private bool _waveformSelect;
    private bool _noteSelect;
    private bool _deepTremolo;
    private bool _deepVibrato;
    private long _timer;
    private int _tremoloPosition;
    private int _tremoloSub;
    private int _vibratoPosition;
    private int _vibratoSub;

    /// <summary>Writes a register (0x01 .. 0xF5).</summary>
    public void Write(int register, int value)
    {
        register &= 0xFF;
        value &= 0xFF;
        switch (register)
        {
            case WaveformSelectRegister:
                _waveformSelect = (value & 0x20) != 0;
                if (!_waveformSelect)
                {
                    foreach (var op in _operators)
                    {
                        op.Waveform = 0;
                    }
                }
                return;
            case NoteSelectRegister:
                _noteSelect = (value & 0x40) != 0;
                return;
            case DepthRegister:
                _deepTremolo = (value & 0x80) != 0;
                _deepVibrato = (value & 0x40) != 0;
                return;
        }
        if (IsOperatorRegister(register))
        {
            WriteOperatorRegister(register, value);
        }
        else
        {
            WriteChannelRegister(register, value);
        }
    }

    // the five groups of per-operator registers each cover the offsets 0 to 0x15 (the 18 operators, with gaps)
    private static bool IsOperatorRegister(int register) =>
        register is >= TremoloVibratoGroup and <= TremoloVibratoGroup + LastOperatorOffset
            or >= LevelGroup and <= LevelGroup + LastOperatorOffset
            or >= AttackDecayGroup and <= AttackDecayGroup + LastOperatorOffset
            or >= SustainReleaseGroup and <= SustainReleaseGroup + LastOperatorOffset
            or >= WaveformGroup and <= WaveformGroup + LastOperatorOffset;

    // an operator's register: the high three bits name the group, the low five the operator
    private void WriteOperatorRegister(int register, int value)
    {
        var slot = SlotOf(register & 0x1F);
        if (slot < 0)
        {
            return;
        }
        var op = _operators[slot];
        switch (register & 0xE0)
        {
            case TremoloVibratoGroup:
                op.Tremolo = (value & 0x80) != 0;
                op.Vibrato = (value & 0x40) != 0;
                op.Sustained = (value & 0x20) != 0;
                op.KeyScaleRate = (value & 0x10) != 0;
                op.Multiplier = value & 0x0F;
                break;
            case LevelGroup:
                op.KeyScaleLevel = value >> 6;
                op.TotalLevel = value & 0x3F;
                break;
            case AttackDecayGroup:
                op.AttackRate = value >> 4;
                op.DecayRate = value & 0x0F;
                break;
            case SustainReleaseGroup:
                op.SustainLevel = value >> 4;
                op.ReleaseRate = value & 0x0F;
                break;
            case WaveformGroup:
                op.Waveform = _waveformSelect ? value & 3 : 0;
                break;
        }
    }

    // a channel's register: the high nibble names the group, the low nibble the channel (0..8)
    private void WriteChannelRegister(int register, int value)
    {
        var channel = register & 0x0F;
        if (channel >= Channels)
        {
            return;
        }
        switch (register & 0xF0)
        {
            case FrequencyLowGroup:
                _frequencyNumber[channel] = _frequencyNumber[channel] & 0x300 | value;
                break;
            case FrequencyHighGroup:
                _frequencyNumber[channel] = _frequencyNumber[channel] & 0xFF | (value & 3) << 8;
                _block[channel] = value >> 2 & 7;
                SetKey(channel, (value & 0x20) != 0);
                break;
            case FeedbackGroup:
                _feedback[channel] = value >> 1 & 7;
                _additive[channel] = (value & 1) != 0;
                break;
        }
    }

    /// <summary>Whether a channel's carrier is sounding (its envelope has not finished a release).</summary>
    public bool ChannelActive(int channel) => _operators[CarrierOf(channel)].State != Phase.Off;

    /// <summary>Whether a channel's key is down.</summary>
    public bool KeyDown(int channel) => _keyOn[channel];

    /// <summary>The frequency in hertz a channel's registers sound at for a multiplier of 1.</summary>
    public double ChannelFrequency(int channel) => _frequencyNumber[channel] * Math.Pow(2, _block[channel]) * SampleRate / (1 << 20);

    /// <summary>Renders mono samples at <see cref="SampleRate"/>.</summary>
    public void Generate(Span<short> buffer)
    {
        for (var i = 0; i < buffer.Length; i++)
        {
            buffer[i] = Sample();
        }
    }

    private static int ModulatorOf(int channel) => channel / 3 * 6 + channel % 3;

    private static int CarrierOf(int channel) => ModulatorOf(channel) + 3;

    // register offset 0..0x15 (within a group of 0x20) to the operator number, -1 for the gaps
    private static int SlotOf(int offset)
    {
        var group = offset / 8;
        var within = offset % 8;
        return group > 2 || within > 5 ? -1 : group * 6 + within;
    }

    private void SetKey(int channel, bool on)
    {
        if (on == _keyOn[channel])
        {
            return;
        }
        _keyOn[channel] = on;
        foreach (var index in new[] { ModulatorOf(channel), CarrierOf(channel) })
        {
            var op = _operators[index];
            if (on)
            {
                op.PhaseCounter = 0;
                op.State = Phase.Attack;
                if (RateOf(op, channel, op.AttackRate) >> 2 >= 15)
                {
                    op.Envelope = 0;
                    op.State = Phase.Decay;
                }
            }
            else if (op.State != Phase.Off)
            {
                op.State = Phase.Release;
            }
        }
    }

    private int NoteOf(int channel) => _block[channel] << 1 | (_frequencyNumber[channel] >> (_noteSelect ? 8 : 9) & 1);

    private int RateOf(Operator op, int channel, int rate)
    {
        if (rate == 0)
        {
            return 0;
        }
        var offset = op.KeyScaleRate ? NoteOf(channel) : NoteOf(channel) >> 2;
        return Math.Min(63, rate * 4 + offset);
    }

    // the key scale level in envelope units (0.1875 dB)
    private int LevelScale(Operator op, int channel)
    {
        if (op.KeyScaleLevel == 0)
        {
            return 0;
        }
        var level = (KslRom[_frequencyNumber[channel] >> 6] << 2) - (8 - _block[channel] << 5);
        return level <= 0 ? 0 : level >> KslShift[op.KeyScaleLevel];
    }

    private void Envelope(Operator op, int index, int channel)
    {
        switch (op.State)
        {
            case Phase.Off:
                return;
            case Phase.Attack:
            {
                var ticks = Ticks(RateOf(op, channel, op.AttackRate), index);
                if (ticks > 0 && op.Envelope > 0)
                {
                    op.Envelope += (~op.Envelope * ticks) >> 3;
                }
                if (op.Envelope <= 0)
                {
                    op.Envelope = 0;
                    op.State = Phase.Decay;
                }
                return;
            }
            case Phase.Decay:
            {
                var sustain = op.SustainLevel == 15 ? 31 << 4 : op.SustainLevel << 4;
                if (op.Envelope < sustain)
                {
                    op.Envelope = Math.Min(511, op.Envelope + Ticks(RateOf(op, channel, op.DecayRate), index));
                }
                if (op.Envelope >= sustain)
                {
                    op.State = Phase.Sustain;
                }
                return;
            }
            case Phase.Sustain:
                if (!op.Sustained)
                {
                    op.Envelope = Math.Min(511, op.Envelope + Ticks(RateOf(op, channel, op.ReleaseRate), index));
                }
                break;
            case Phase.Release:
                op.Envelope = Math.Min(511, op.Envelope + Ticks(RateOf(op, channel, op.ReleaseRate), index));
                if (op.Envelope >= 511)
                {
                    op.State = Phase.Off;
                }
                break;
        }
    }

    // the envelope units a rate steps this sample: a rate whose high part h is below 12 steps every 2^(12-h) samples by its sub-rate's pattern (a rate of 4 then takes about
    // 40 seconds to cross the whole range, the manual's slowest decay); h from 12 to 15 steps every sample by (4 + sub-rate) << (h - 12) quarters
    private int Ticks(int rate, int index)
    {
        if (rate == 0)
        {
            return 0;
        }
        var high = Math.Min(15, rate >> 2);
        var low = rate & 3;
        if (high >= 12)
        {
            _stepFraction[index] += (4 + low) << (high - 12);
            var whole = _stepFraction[index] >> 2;
            _stepFraction[index] &= 3;
            return whole;
        }
        var shift = 12 - high;
        if ((_timer & ((1L << shift) - 1)) != 0)
        {
            return 0;
        }
        return StepPattern[low][(int)(_timer >> shift & 7)];
    }

    private short Sample()
    {
        _timer++;
        if (++_tremoloSub >= 64)
        {
            _tremoloSub = 0;
            _tremoloPosition = (_tremoloPosition + 1) % 210;
        }
        if (++_vibratoSub >= 1024)
        {
            _vibratoSub = 0;
            _vibratoPosition = (_vibratoPosition + 1) & 7;
        }
        var tremolo = (_tremoloPosition < 105 ? _tremoloPosition : 210 - _tremoloPosition) >> 2;
        if (!_deepTremolo)
        {
            tremolo >>= 2;
        }
        var mix = 0;
        for (var channel = 0; channel < Channels; channel++)
        {
            var m = ModulatorOf(channel);
            var c = m + 3;
            var modulator = _operators[m];
            var carrier = _operators[c];
            if (modulator.State == Phase.Off && carrier.State == Phase.Off)
            {
                modulator.Output = modulator.PreviousOutput = 0;
                continue;
            }
            Envelope(modulator, m, channel);
            Envelope(carrier, c, channel);
            var feedback = _feedback[channel] == 0 ? 0 : (modulator.Output + modulator.PreviousOutput) >> (9 - _feedback[channel]);
            modulator.PreviousOutput = modulator.Output;
            modulator.Output = Calculate(modulator, channel, feedback, tremolo);
            var level = _additive[channel]
                ? modulator.Output + Calculate(carrier, channel, 0, tremolo)
                : Calculate(carrier, channel, modulator.Output >> 1, tremolo);
            carrier.Output = level;
            mix += level;
        }
        return (short)Math.Clamp(mix * 2, short.MinValue, short.MaxValue);
    }

    private int Calculate(Operator op, int channel, int modulation, int tremolo)
    {
        var fnum = _frequencyNumber[channel];
        if (op.Vibrato)
        {
            var range = fnum >> 7 & 7;
            var step = (_vibratoPosition & 3) == 0 ? 0 : (_vibratoPosition & 1) != 0 ? range >> 1 : range;
            if (!_deepVibrato)
            {
                step >>= 1;
            }
            fnum += (_vibratoPosition & 4) != 0 ? -step : step;
        }
        var increment = (fnum << _block[channel]) * MultiplierTimes2[op.Multiplier] >> 1;
        op.PhaseCounter = (op.PhaseCounter + increment) & 0xFFFFF;
        var index = ((op.PhaseCounter >> 10) + modulation) & 1023;
        var attenuation = (op.Envelope + op.TotalLevel * 4 + LevelScale(op, channel) + (op.Tremolo ? tremolo : 0)) << 3;
        return Waveform(op.Waveform, index, attenuation);
    }

    private static int Waveform(int waveform, int index, int attenuation)
    {
        var negative = (index & 512) != 0;
        var quarter = index & 255;
        var mirrored = (index & 256) != 0 ? 255 - quarter : quarter;
        switch (waveform)
        {
            case 1 when negative:
                return 0;
            case 2:
                negative = false;
                break;
            case 3:
                if ((index & 256) != 0)
                {
                    return 0;
                }
                negative = false;
                break;
        }
        var total = LogSineTable[mirrored] + attenuation;
        if (total >= 0x1FFF)
        {
            return 0;
        }
        var value = (ExpTable[total & 255] + 1024) << 1 >> (total >> 8);
        return negative ? -value : value;
    }

    private static int[] BuildLogSin()
    {
        var table = new int[256];
        for (var i = 0; i < 256; i++)
        {
            table[i] = (int)Math.Round(-Math.Log2(Math.Sin((i + 0.5) * Math.PI / 512.0)) * 256.0);
        }
        return table;
    }

    private static int[] BuildExp()
    {
        var table = new int[256];
        for (var i = 0; i < 256; i++)
        {
            table[i] = (int)Math.Round((Math.Pow(2.0, (255 - i) / 256.0) - 1.0) * 1024.0);
        }
        return table;
    }
}
