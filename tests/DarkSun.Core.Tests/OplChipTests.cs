using DarkSun.Core.Audio.Fm;

namespace DarkSun.Core.Tests;

/// <summary>
/// The OPL2 emulation against what the YM3812's documentation says a register sequence produces: the frequency formula f = fnum * 2^block * 49716 / 2^20, the 0.75 dB step of the total
/// level, the multiplier, the waveforms, the sustain level in 3 dB steps, the key release and the tremolo depth. No original capture of the chip exists; the expectations are computed
/// from the documented formulas, with a tolerance for the measurement (zero crossings, peak amplitude).
/// </summary>
public sealed class OplChipTests
{
    // a pure carrier tone on channel 0: the modulator is turned down to its lowest level (so the FM connection adds nothing audible), the carrier sustains at full attack
    private static OplChip Tone(int fnum, int block, int multiplier = 1, int totalLevel = 0, int waveform = 0, int decayRate = 0, int sustainRelease = 0x0F)
    {
        var chip = new OplChip();
        chip.Write(0x01, 0x20);
        chip.Write(0x20, 0x21);
        chip.Write(0x40, 0x3F);
        chip.Write(0x60, 0xF0);
        chip.Write(0x80, 0x0F);
        chip.Write(0x23, 0x20 | multiplier);
        chip.Write(0x43, totalLevel);
        chip.Write(0x63, 0xF0 | decayRate);
        chip.Write(0x83, sustainRelease);
        chip.Write(0xE3, waveform);
        chip.Write(0xC0, 0x00);
        chip.Write(0xA0, fnum & 0xFF);
        chip.Write(0xB0, 0x20 | block << 2 | fnum >> 8);
        return chip;
    }

    private static short[] Render(OplChip chip, int samples)
    {
        var buffer = new short[samples];
        chip.Generate(buffer);
        return buffer;
    }

    private static int Peak(short[] samples, int from, int count) => samples.Skip(from).Take(count).Max(s => Math.Abs((int)s));

    private static int RisingCrossings(short[] samples) => Enumerable.Range(1, samples.Length - 1).Count(i => samples[i - 1] < 0 && samples[i] >= 0);

    [Fact]
    public void AKeyedChannelSoundsAtTheDocumentedFrequency()
    {
        // block 4, fnum 580: 580 * 16 * 49716 / 2^20 = 439.99 Hz
        var chip = Tone(580, 4);
        Assert.InRange(chip.ChannelFrequency(0), 439.9, 440.1);
        var samples = Render(chip, OplChip.SampleRate);
        Assert.InRange(RisingCrossings(samples), 438, 442);
    }

    [Fact]
    public void AMultiplierOfTwoDoublesTheFrequencyAndTheBlockRaisesItAnOctave()
    {
        Assert.InRange(RisingCrossings(Render(Tone(580, 4, multiplier: 2), OplChip.SampleRate)), 876, 884);
        Assert.InRange(RisingCrossings(Render(Tone(580, 5), OplChip.SampleRate)), 876, 884);
        // the multiplier 0 is one half
        Assert.InRange(RisingCrossings(Render(Tone(580, 4, multiplier: 0), OplChip.SampleRate)), 218, 222);
    }

    [Fact]
    public void ASilentChipAndAReleasedKeyGiveSilence()
    {
        Assert.All(Render(new OplChip(), 2000), s => Assert.Equal(0, s));
        var chip = Tone(580, 4);
        Assert.True(Peak(Render(chip, 2000), 0, 2000) > 1000);
        chip.Write(0xB0, 4 << 2 | 580 >> 8);
        var after = Render(chip, 10000);
        Assert.Equal(0, Peak(after, 5000, 5000));
        Assert.False(chip.ChannelActive(0));
    }

    [Fact]
    public void TheTotalLevelStepsInThreeQuartersOfADecibel()
    {
        var full = Peak(Render(Tone(580, 4, totalLevel: 0), 4000), 0, 4000);
        var sixDb = Peak(Render(Tone(580, 4, totalLevel: 8), 4000), 0, 4000);
        var twelveDb = Peak(Render(Tone(580, 4, totalLevel: 16), 4000), 0, 4000);
        Assert.InRange((double)sixDb / full, 0.47, 0.53);
        Assert.InRange((double)twelveDb / full, 0.24, 0.27);
        // the lowest level (63 = 47.25 dB) is about 1/230
        var lowest = Peak(Render(Tone(580, 4, totalLevel: 63), 4000), 0, 4000);
        Assert.InRange((double)lowest / full, 0.003, 0.006);
    }

    [Fact]
    public void TheWaveformsFollowTheDocumentedShapes()
    {
        var sine = Render(Tone(580, 4, waveform: 0), 4000);
        var half = Render(Tone(580, 4, waveform: 1), 4000);
        var absolute = Render(Tone(580, 4, waveform: 2), 4000);
        var pulse = Render(Tone(580, 4, waveform: 3), 4000);
        Assert.True(sine.Min() < -3000);
        // the half sine drops its negative half, the absolute sine mirrors it, the pulse sine keeps the rising quarter of each half and is zero for the other quarters
        Assert.True(half.Min() >= 0);
        Assert.True(absolute.Min() >= 0);
        Assert.True(pulse.Min() >= 0);
        var zeros = (double)half.Count(s => s == 0) / half.Length;
        Assert.InRange(zeros, 0.45, 0.55);
        Assert.InRange((double)pulse.Count(s => s == 0) / pulse.Length, 0.45, 0.55);
        Assert.InRange((double)absolute.Count(s => s == 0) / absolute.Length, 0.0, 0.03);
    }

    [Fact]
    public void TheSustainLevelHoldsTheEnvelopeInThreeDecibelSteps()
    {
        // attack 15, decay 10, sustain level 4 (12 dB below the peak), the sustained envelope bit set: the tone settles at 10^(-12/20) = 0.251 of its peak
        var chip = Tone(580, 4, decayRate: 10, sustainRelease: 0x40);
        var samples = Render(chip, OplChip.SampleRate * 2);
        var start = Peak(samples, 0, 400);
        var settled = Peak(samples, OplChip.SampleRate, 4000);
        Assert.InRange((double)settled / start, 0.22, 0.28);
        // and it stays there
        Assert.InRange((double)Peak(samples, OplChip.SampleRate * 2 - 4000, 4000) / settled, 0.97, 1.03);
    }

    [Fact]
    public void WithoutTheSustainedBitTheEnvelopeFallsOnAtTheReleaseRate()
    {
        // the same, but percussive: after the decay it releases at the release rate 12, so it is gone within a second
        var chip = Tone(580, 4, decayRate: 10, sustainRelease: 0x4C);
        chip.Write(0x23, 0x01);
        var samples = Render(chip, OplChip.SampleRate);
        Assert.True(Peak(samples, 0, 400) > 1000);
        Assert.Equal(0, Peak(samples, OplChip.SampleRate - 2000, 2000));
    }

    [Fact]
    public void TheSlowestDecayRatesTakeTensOfSeconds()
    {
        // a decay rate of 1 with the key-scale offset of this pitch (note 9 >> 2 = 2) is the rate 6: one envelope step (0.1875 dB) every 2048 samples at three quarters of the ticks,
        // 18.2 steps a second, so one second is 3.4 dB (0.675); the rate 4 alone would take about 40 seconds to cross the whole 96 dB range
        var chip = Tone(580, 4, decayRate: 1, sustainRelease: 0xF0);
        var samples = Render(chip, OplChip.SampleRate);
        Assert.InRange((double)Peak(samples, OplChip.SampleRate - 400, 400) / Peak(samples, 0, 400), 0.64, 0.72);
    }

    [Fact]
    public void TheTremoloDepthIsAboutFourPointEightDecibelsAndOneDecibelWhenShallow()
    {
        double Swing(bool deep)
        {
            var chip = Tone(580, 4);
            chip.Write(0x23, 0xA1);
            chip.Write(0xBD, deep ? 0x80 : 0x00);
            var samples = Render(chip, OplChip.SampleRate / 2);
            var windows = Enumerable.Range(0, 100).Select(w => Peak(samples, w * 240, 240)).ToArray();
            return (double)windows.Min() / windows.Max();
        }
        // 4.8 dB = 0.575, 1 dB = 0.891
        Assert.InRange(Swing(true), 0.52, 0.65);
        Assert.InRange(Swing(false), 0.84, 0.95);
    }

    [Fact]
    public void TheVibratoMovesThePitchByCentsButNotByNotes()
    {
        var plain = Tone(580, 4);
        var vibrato = Tone(580, 4);
        vibrato.Write(0x23, 0x61);
        vibrato.Write(0xBD, 0x40);
        var a = RisingCrossings(Render(plain, OplChip.SampleRate));
        var b = RisingCrossings(Render(vibrato, OplChip.SampleRate));
        Assert.InRange(Math.Abs(a - b), 0, 6);
    }

    [Fact]
    public void TheChannelsTakeTheirOperatorsFromTheDocumentedRegisterOffsets()
    {
        // channel 5: modulator at offset 0x0A, carrier at 0x0D (the manual's slot table); frequency registers 0xA5 / 0xB5
        var chip = new OplChip();
        chip.Write(0x01, 0x20);
        chip.Write(0x2D, 0x21);
        chip.Write(0x4D, 0x00);
        chip.Write(0x6D, 0xF0);
        chip.Write(0x8D, 0x0F);
        chip.Write(0x2A, 0x21);
        chip.Write(0x4A, 0x3F);
        chip.Write(0xC5, 0x00);
        chip.Write(0xA5, 580 & 0xFF);
        chip.Write(0xB5, 0x20 | 4 << 2 | 580 >> 8);
        Assert.True(chip.KeyDown(5));
        Assert.False(chip.KeyDown(0));
        Assert.InRange(RisingCrossings(Render(chip, OplChip.SampleRate)), 438, 442);
    }

    [Fact]
    public void TheKeyScaleLevelWeakensHighNotesMoreThanLowOnes()
    {
        double Level(int block, int scale)
        {
            var chip = Tone(580, block);
            chip.Write(0x43, scale << 6);
            return Peak(Render(chip, 2000), 0, 2000);
        }
        // no scaling: the same level at every pitch; 6 dB per octave (3): the highest octave is much quieter than the middle one
        Assert.Equal(Level(2, 0), Level(6, 0), 1);
        Assert.True(Level(6, 3) < Level(2, 3) * 0.4);
        Assert.True(Level(6, 1) > Level(6, 3));
    }
}
