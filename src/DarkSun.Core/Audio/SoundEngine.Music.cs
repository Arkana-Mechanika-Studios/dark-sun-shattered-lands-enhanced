using DarkSun.Core.World;

namespace DarkSun.Core.Audio;

public sealed partial class SoundEngine
{
    private const int FadeOutMode = 0x33;
    private const int FadeInMode = 0x32;

    /// <summary>
    /// The volume of the music that is playing: the device's volume of the active sequence, a fade part-way; 0xFF with the refusing device, the device states 3 and 5, no
    /// active sequence, or a sequence that is free or done. A device that does not know the volume answers <see cref="MusicVolume"/>.
    /// </summary>
    // orig: sub_45DD5 exe 0x3B1D5 matched (the unpublished byte-exact C reconstruction), the options opener's query 35D1:00C5: the sequence's status (sub_44756) and its
    // relative volume (sub_4475C). Until 0.9.7.3 the options screen asked it only while a digital sample played, so the music slider opened at 0xFF, drawn as empty
    // (GitHub issue #12)
    public byte PlayingVolume()
    {
        if (Music.DeviceDescriptor == MusicDriver.RefusingDevice || Music.DeviceState is SoundMode.MusicStopped or SoundMode.Disabled || ActiveSequence == NoSequence
            || Device.SequenceStatus(ActiveSequence) is SequenceFree or SequenceDone)
        {
            return 0xFF;
        }
        return Device.SequenceVolume(ActiveSequence) is var volume and >= 0 ? (byte)volume : MusicVolume;
    }

    /// <summary>
    /// Changes the music: when a sequence is playing it is faded to silence over the given time and retired, then the music of the sound is loaded, started silent
    /// and faded in over the same time; the transition slot (<see cref="MusicDriver.Transition"/>) becomes the sound. Does nothing for descriptor id 0x71, device states
    /// 3 and 5, and when the music cannot be loaded.
    /// </summary>
    /// <param name="milliseconds">the fade time; the callers pass 5000 (the music opcode) and 2500</param>
    /// <param name="sound">the sound id of the music (a word)</param>
    // orig: sub_45F75 exe 0x3B375 asm (the callees: the loader sub_43644 exe 0x38A44, the start sub_45C61 exe 0x3B061 and the fade sub_45E3D exe 0x3B23D are replaced.csv
    // rows; the pump is Pump, sub_45ADE)
    // C: the sequence slot is a word and -1 means none; a sequence that is free or done is not faded, the new music is loaded and set to volume 0 at once; the
    // transition slot is set on every path that gets as far as starting the music, not only after a fade.
    // C: the counter is milliseconds (sub_42BD8 registers a 100 Hz handler that adds 10); the loader reports its failure in the word 3931:0290 (the transition clears it
    // before each load and tests it after).
    // DIVERGENCE: the original loader keeps the new sequence's handle in the word DS:3D2B and its failure in 3931:0290; here the device answers the handle (or -1 when
    // the music cannot be loaded) and the engine keeps it. The wait for the fade is the original's poll of a millisecond counter; the host decides what the counter is.
    public void PlayMusic(int milliseconds, int sound)
    {
        if (Exercise.Observer is { } observe)
        {
            observe("music", ((byte)sound).ToString());
        }
        milliseconds = (short)milliseconds;
        if (Music.DeviceDescriptor == MusicDriver.RefusingDevice || Music.DeviceState is SoundMode.MusicStopped or SoundMode.Disabled)
        {
            return;
        }
        if (ActiveSequence == NoSequence || Device.SequenceStatus(ActiveSequence) is SequenceFree or SequenceDone)
        {
            if (!LoadMusic((short)sound))
            {
                return;
            }
            Device.SetSequenceVolume(ActiveHandle, 0, 0);
        }
        else
        {
            Device.ResetCounter();
            FadeMusic(milliseconds, FadeOutMode);
            while ((ushort)Device.Counter < (ushort)milliseconds)
            {
            }
            Pump();
            if (!LoadMusic((short)sound))
            {
                return;
            }
        }
        StartLoadedMusic();
        FadeMusic(milliseconds, FadeInMode);
        Music.Transition = (byte)sound;
    }

    // the loader call and its failure test: the handle of the loaded sequence becomes the one the transition works on
    // a missing sequence chunk (ISoundDevice.MissingMusic: the loader reports it with sub_4541F, which returns) sets no failure (3931:0290 stays 0) and leaves the handle DS:3D2B as it
    // was, so the transition starts the handle it already had; the native music 24, 25 and 30 stages (sweeps/music/music24-m2 and the others: the rows name GSEQ 24, 25 and 30, which RESOURCE.GFF
    // and CINE.GFF do not hold) end with the transition slot set to the sound
    private bool LoadMusic(int sound)
    {
        var handle = Device.LoadMusic(sound);
        if (handle == ISoundDevice.MissingMusic)
        {
            return true;
        }
        if (handle < 0)
        {
            return false;
        }
        ActiveHandle = (short)handle;
        return true;
    }

    // starts the sequence just loaded and makes it the active one (sub_45C61 exe 0x3B061: replaced.csv "the 3D71 handle is driver bookkeeping"; it is the engine's cell)
    private void StartLoadedMusic()
    {
        if (Music.DeviceDescriptor == MusicDriver.RefusingDevice)
        {
            return;
        }
        Device.StartSequence(ActiveHandle);
        ActiveSequence = ActiveHandle;
    }

    /// <summary>
    /// The timed volume ramp of the active sequence: mode 0x33 ramps it to silence, mode 0x32 first drops it to silence at once and ramps up to the music volume. Does nothing
    /// for descriptor id 0x71, device states 3 and 5, and when no sequence is playing. The cinematic player's music fades call it.
    /// </summary>
    /// <param name="milliseconds">the ramp time</param>
    /// <param name="mode">0x32 (up from silence) or 0x33 (down to silence)</param>
    // orig: sub_45E3D exe 0x3B23D (replaced.csv "only the audible fade is plumbing"; the calls the ramp makes are the device's SetSequenceVolume, so the order of the volume
    // changes stays observable)
    public void FadeMusic(int milliseconds, int mode)
    {
        if (Music.DeviceDescriptor == MusicDriver.RefusingDevice || Music.DeviceState is SoundMode.MusicStopped or SoundMode.Disabled || ActiveSequence == NoSequence)
        {
            return;
        }
        if (Device.SequenceStatus(ActiveSequence) is SequenceFree or SequenceDone)
        {
            return;
        }
        var volume = mode == FadeOutMode ? 0 : MusicVolume;
        if (mode == FadeInMode)
        {
            Device.SetSequenceVolume(ActiveSequence, 0, 0);
        }
        Device.SetSequenceVolume(ActiveSequence, volume, milliseconds);
    }
}
