using DarkSun.Core.World;

namespace DarkSun.Core.Audio;

public sealed partial class SoundEngine
{
    private const int DigitalPlaying = 2;
    private const int MinimumDigitalVolume = 0x0F;
    private const int MaximumDigitalVolume = 0x7F;
    private const int WholeSample = 0xFFFF;
    /// <summary>The status of a sequence that is playing.</summary>
    public const int SequencePlaying = 1;

    /// <summary>
    /// Plays a digital sound whose data is already loaded: sets the volume (the descriptor's, or the level asked for, plus the master offset, kept within 15..127)
    /// and the balance, each only when it differs from the last one sent, then prepares the sample from its block and starts the player.
    /// </summary>
    /// <param name="sound">the sound id (a byte)</param>
    /// <param name="volume">0..16, or <see cref="DefaultVolume"/> for the descriptor's volume</param>
    /// <param name="pan">0..16, or <see cref="DefaultPan"/> for the descriptor's balance</param>
    // orig: sub_4577B exe 0x3AB7B asm
    // C: the volume level is a signed word (above 16 is taken as 16, a signed compare) shifted as a word, (level << 3) - 1, and floored at 15 with an unsigned
    // compare, so level 0 gives 0xFFFF and passes the floor; the master offset is then added in 16 bits and the sum clamped to 15..127 with signed compares. The
    // cached volume is compared and stored as a byte. The balance level is an unsigned word clamped to 16, sent as (level << 3) - 1 - 127 (-128 for level 0). Only
    // the default balance is cached; an explicit balance is sent every time.
    public void PlayDigital(int sound, int volume, int pan)
    {
        var descriptor = Table[(byte)sound].Descriptor;
        short level;
        if ((short)volume == DefaultVolume)
        {
            level = (short)(descriptor.SampleVolume + MasterVolume);
        }
        else
        {
            var asked = Math.Min((short)volume, (short)LevelLimit);
            var word = (ushort)((asked << 3) - 1);
            if (word < MinimumDigitalVolume)
            {
                word = MinimumDigitalVolume;
            }
            level = (short)(word + MasterVolume);
        }
        if (level < MinimumDigitalVolume)
        {
            level = MinimumDigitalVolume;
        }
        if (level > MaximumDigitalVolume)
        {
            level = MaximumDigitalVolume;
        }
        if (CachedVolume != level)
        {
            Device.SetDigitalVolume(level);
            CachedVolume = (byte)level;
        }
        if ((ushort)pan == DefaultPan)
        {
            if (descriptor.SamplePan != CachedPan)
            {
                Device.SetDigitalPan(descriptor.SamplePan);
                CachedPan = descriptor.SamplePan;
            }
        }
        else
        {
            var asked = Math.Min((ushort)pan, (ushort)LevelLimit);
            Device.SetDigitalPan((short)(((asked << 3) - 1) - MaximumDigitalVolume));
        }
        Device.FormatSample(descriptor.Block);
        Device.StartDigital();
    }

    /// <summary>
    /// Plays a sound track by id: refused for descriptor id 0x71 and device states 2 and 5; otherwise the current digital sound is stopped, the new one is loaded when
    /// it is not the one in the buffer (a failed load is fatal), and, by the sequence mode, it is volume-set and started. The master offset becomes the volume
    /// less the descriptor's own.
    /// </summary>
    /// <param name="track">the sound id (a byte)</param>
    /// <param name="volume">the volume (a byte, kept to at most 127)</param>
    // orig: sub_414B5 exe 0x368B5 asm
    // C: both arguments are used as bytes (the volume is clamped with a byte compare, and only its low byte is read afterwards).
    // A failed load is not fatal: sub_4541F(0xB, 0x4006A) returns without exiting (its exit needs the second argument 0x69), and the function ends.
    public void PlayTrack(int track, int volume)
    {
        if (Music.DeviceDescriptor == MusicDriver.RefusingDevice || Music.DeviceState is SoundMode.Disabled or SoundMode.RefusingSounds)
        {
            return;
        }
        var level = (byte)volume > MaximumDigitalVolume ? (byte)MaximumDigitalVolume : (byte)volume;
        var descriptor = Table[(byte)track].Descriptor;
        CurrentSound = (byte)track;
        if (Device.DigitalStatus() == DigitalPlaying)
        {
            Device.StopDigital();
        }
        if (CurrentSound != LoadedSound && !Device.LoadSound((byte)track))
        {
            // orig: sub_414B5 exe 0x368B5 asm: the failed load calls sub_4541F(0xB, 0x4006A), which exits only for its second argument 0x69 (here 0x6A): silent, the track is not played
            return;
        }
        if (CurrentSound != LoadedSound && descriptor.Block == WholeSample)
        {
            Device.RegisterSample(descriptor.Block);
        }
        if (Info.SequenceMode == 1)
        {
            if (Device.SequenceStatus(ActiveSequence) == SequencePlaying && SequenceFlag == 0)
            {
                StartPrepared(descriptor);
            }
            else
            {
                Device.SetDigitalVolume(level);
                StartPrepared(descriptor);
            }
        }
        else if (Info.SequenceMode == 0)
        {
            Device.SetDigitalVolume(level);
            StartPrepared(descriptor);
        }
        MasterVolume = (short)(level - descriptor.SampleVolume);
    }

    // prepares the loaded sample from its block, starts the player and records the sound as the one in the buffer
    private void StartPrepared(SoundDescriptor descriptor)
    {
        Device.FormatSample(descriptor.Block);
        Device.StartDigital();
        LoadedSound = CurrentSound;
    }
}
