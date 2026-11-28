using DarkSun.Core.Audio.Fm;

namespace DarkSun.Core.Tests;

/// <summary>
/// The FM driver part: the timbre file reader on a synthetic file in the documented layout, and the register writes a note makes, computed from the YM3812 formulas (frequency number and
/// block of a pitch, the key-on bit, the total level). No game bytes: the timbres here are invented.
/// </summary>
public sealed class FmMidiPortTests
{
    // a timbre: transpose, modulator (0x20, 0x40, 0x60, 0x80, 0xE0), feedback-connection, carrier (the same five)
    private static byte[] Timbre(int transpose, byte feedback = 0x08, byte carrierLevel = 0x10) =>
        [14, 0, (byte)transpose, 0x21, 0x8F, 0xF2, 0x45, 0x00, feedback, 0x21, carrierLevel, 0xF2, 0x76, 0x00];

    private static byte[] File((int Bank, int Patch, byte[] Timbre)[] entries)
    {
        var table = (entries.Length + 1) * 6;
        var bytes = new List<byte>();
        var offset = table;
        foreach (var (bank, patch, timbre) in entries)
        {
            bytes.Add((byte)patch);
            bytes.Add((byte)bank);
            bytes.AddRange(BitConverter.GetBytes((uint)offset));
            offset += timbre.Length;
        }
        bytes.AddRange([0xFF, 0xFF, 0, 0, 0, 0]);
        foreach (var entry in entries)
        {
            bytes.AddRange(entry.Timbre);
        }
        return [.. bytes];
    }

    private static FmMidiPort Port(params (int Bank, int Patch, byte[] Timbre)[] entries) => new(AilTimbreBank.Parse(File(entries))) { Recording = true };

    private static bool Wrote(FmMidiPort port, int register, int value) => port.Writes.Contains((register, value));

    [Fact]
    public void TheTimbreFileIsReadByPatchAndBank()
    {
        var bank = AilTimbreBank.Parse(File([(0, 5, Timbre(0)), (1, 5, Timbre(7)), (127, 38, Timbre(35))]));
        Assert.Equal(3, bank.Count);
        var timbre = bank.Find(0, 5)!;
        Assert.Equal(0, timbre.Transpose);
        Assert.Equal([0x21, 0x8F, 0xF2, 0x45, 0x00], timbre.Modulator);
        Assert.Equal(0x08, timbre.Feedback);
        Assert.Equal([0x21, 0x10, 0xF2, 0x76, 0x00], timbre.Carrier);
        Assert.Equal(7, bank.Find(1, 5)!.Transpose);
        Assert.Equal(35, bank.Find(127, 38)!.Transpose);
        Assert.Null(bank.Find(2, 5));
    }

    [Fact]
    public void ANoteProgramsAVoiceAndKeysItAtTheFrequencyNumberOfItsPitch()
    {
        var port = Port((0, 3, Timbre(0)));
        port.Send(0xC0, 3, 0);
        port.Send(0x90, 69, 127);
        // voice 0: modulator offset 0, carrier offset 3; the timbre's registers, then the pitch: A4 = 440 Hz is fnum 580 in block 4 (580 * 16 * 49716 / 2^20 = 440.0), the key bit 0x20
        Assert.True(Wrote(port, 0x20, 0x21));
        Assert.True(Wrote(port, 0x40, 0x8F));
        Assert.True(Wrote(port, 0x60, 0xF2));
        Assert.True(Wrote(port, 0x80, 0x45));
        Assert.True(Wrote(port, 0x23, 0x21));
        Assert.True(Wrote(port, 0x63, 0xF2));
        Assert.True(Wrote(port, 0xC0, 0x08));
        Assert.True(Wrote(port, 0xA0, 580 & 0xFF));
        Assert.True(Wrote(port, 0xB0, 0x20 | 4 << 2 | 580 >> 8));
        Assert.True(port.Chip.KeyDown(0));
        Assert.InRange(port.Chip.ChannelFrequency(0), 439.9, 440.1);
    }

    [Fact]
    public void ANoteOffClearsTheKeyBitAndKeepsThePitch()
    {
        var port = Port((0, 0, Timbre(0)));
        port.Send(0x90, 69, 100);
        port.Send(0x80, 69, 0);
        Assert.Equal((0xB0, 4 << 2 | 580 >> 8), port.Writes[^1]);
        Assert.False(port.Chip.KeyDown(0));
        // a note on with velocity 0 is a note off too
        port.Send(0x90, 69, 100);
        port.Send(0x90, 69, 0);
        Assert.False(port.Chip.KeyDown(0));
    }

    [Fact]
    public void TheTimbresTransposeIsAddedToAMelodicNote()
    {
        var port = Port((0, 0, Timbre(12)));
        port.Send(0x90, 57, 100);
        // note 57 + 12 sounds as 69
        Assert.True(Wrote(port, 0xA0, 580 & 0xFF));
    }

    [Fact]
    public void TheVolumeControllersAndTheVelocityRaiseTheCarriersTotalLevel()
    {
        var port = Port((0, 0, Timbre(0, carrierLevel: 0x10)));
        port.Send(0x90, 60, 127);
        // full velocity and volume: the timbre's own level (0x10 at the carrier, offset 0x43)
        Assert.Equal((0x43, 0x10), port.Writes.Last(w => w.Register == 0x43));
        port.Send(0xB0, 7, 0);
        Assert.Equal((0x43, 63), port.Writes.Last(w => w.Register == 0x43));
        port.Send(0xB0, 7, 127);
        // a velocity of 64 is 6.0 dB down = 8 steps of 0.75 dB
        port.Send(0xB0, 11, 64);
        Assert.Equal((0x43, 0x10 + 8), port.Writes.Last(w => w.Register == 0x43));
        // the modulator level stays (the connection is frequency modulation, bit 0 clear)
        Assert.Equal(0x8F, port.Writes.Last(w => w.Register == 0x40).Value);
    }

    [Fact]
    public void AnAdditiveTimbreAttenuatesBothOperators()
    {
        var port = Port((0, 0, Timbre(0, feedback: 0x09, carrierLevel: 0x00)));
        port.Send(0x90, 60, 127);
        port.Send(0xB0, 11, 64);
        Assert.Equal((0x43, 8), port.Writes.Last(w => w.Register == 0x43));
        Assert.Equal((0x40, 0x8F & 0xC0 | Math.Min(63, (0x8F & 0x3F) + 8)), port.Writes.Last(w => w.Register == 0x40));
    }

    [Fact]
    public void ThePatchBankControllerChoosesTheTimbreBank()
    {
        var port = Port((0, 2, Timbre(0)), (1, 2, Timbre(24)));
        port.Send(0xC0, 2, 0);
        port.Send(0x90, 45, 100);
        port.Send(0x80, 45, 0);
        // bank 0: note 45 sounds as 45
        // 110 Hz is the same frequency number in block 2
        var plain = port.Writes.Last(w => w.Register == 0xB0);
        Assert.Equal((0xB0, 2 << 2 | 580 >> 8), plain);
        port.Send(0xB0, 114, 1);
        port.Send(0x90, 45, 100);
        // bank 1 transposes up two octaves: block 4 (that of note 69), not block 2
        // (the first voice is still releasing, so the note takes the second)
        Assert.Equal((0xB1, 0x20 | 4 << 2 | 580 >> 8), port.Writes.Last(w => w.Register == 0xB1));
    }

    [Fact]
    public void ChannelTenPlaysPercussionFromBankOneHundredTwentySevenAtTheTimbresNote()
    {
        var port = Port((127, 38, Timbre(69)), (0, 38, Timbre(0)));
        port.Send(0x99, 38, 100);
        // the note names the timbre of bank 127 and the timbre's transpose byte is the pitch it sounds at
        Assert.True(Wrote(port, 0xA0, 580 & 0xFF));
        // a note with no percussion timbre is not played
        var before = port.Writes.Count;
        port.Send(0x99, 90, 100);
        Assert.Equal(before, port.Writes.Count);
    }

    [Fact]
    public void ATenthNoteTakesTheOldestOfTheNineVoices()
    {
        var port = Port((0, 0, Timbre(0)));
        for (var note = 40; note < 49; note++)
        {
            port.Send(0x90, note, 100);
        }
        Assert.All(Enumerable.Range(0, 9), v => Assert.True(port.Chip.KeyDown(v)));
        port.Send(0x90, 70, 100);
        // voice 0 (the first note, 40) is taken: the new pitch is written to its frequency registers last
        var last = port.Writes.Last(w => w.Register == 0xA0);
        Assert.True(Wrote(port, 0xA0, last.Value));
        port.Send(0x80, 41, 0);
        Assert.False(port.Chip.KeyDown(1));
        Assert.True(port.Chip.KeyDown(0));
    }

    [Fact]
    public void ThePitchBendMovesTheFrequencyByUpToTwoSemitones()
    {
        var port = Port((0, 0, Timbre(0)));
        port.Send(0x90, 69, 100);
        port.Send(0xE0, 0x7F, 0x7F);
        // a full bend up is two semitones: 440 * 2^(2/12) = 493.9 Hz
        Assert.InRange(port.Chip.ChannelFrequency(0), 493.0, 494.8);
        port.Send(0xE0, 0, 0x40);
        Assert.InRange(port.Chip.ChannelFrequency(0), 439.9, 440.1);
    }

    [Fact]
    public void RenderingProducesSoundAtTheRequestedRateAndSilenceAfterTheRelease()
    {
        var port = Port((0, 0, Timbre(0)));
        port.Send(0x90, 69, 127);
        var frames = new short[44100 * 2 / 4];
        port.Render(frames, 44100);
        Assert.True(frames.Max(s => Math.Abs((int)s)) > 500);
        // left and right alike
        Assert.All(Enumerable.Range(0, frames.Length / 2), i => Assert.Equal(frames[2 * i], frames[2 * i + 1]));
        port.Send(0x80, 69, 0);
        var tail = new short[44100 * 2 * 3];
        port.Render(tail, 44100);
        Assert.Equal(0, tail.Skip(tail.Length - 4000).Max(s => Math.Abs((int)s)));
    }
}
