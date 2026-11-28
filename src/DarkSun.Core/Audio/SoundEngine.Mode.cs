using DarkSun.Core.World;

namespace DarkSun.Core.Audio;

public sealed partial class SoundEngine
{
    private const int HighestMusicVolume = 0x64;
    private const int HighestRolandMusicVolume = 0x5A;
    private const byte StartsWithTrack = 4;
    private const byte HandledByCallback = 2;
    private const int FirstTrack = 1;

    /// <summary>
    /// The music callback: a routine the game installs to start a music slot itself. The transition start calls it with the slot instead of loading the music when the
    /// device asks for a service callback or the slot's table row says the callback handles it.
    /// </summary>
    // orig: far pointer DS:3D8F (called with the slot as its one argument, the result ignored)
    // UNCERTAIN: the name and what the callback is; only the three tests of sub_4592E that reach it were traced, and nothing in the ported code installs one.
    public Action<int>? MusicCallback { get; set; }

    /// <summary>Whether the sound driver has been started (the music transition then queues track 1 before it loads the music).</summary>
    // orig: byte 3931:02C2 (set to 1 by sub_41642, cleared by sub_42590)
    // UNCERTAIN: the name; only those two writes and the test in sub_4592E were traced.
    public bool DriverStarted { get; set; }

    /// <summary>The music slot the settings change restarts: the transition start is given it when the sound toggle changes.</summary>
    // orig: byte 3931:028C (read by sub_87674 and sub_6BE8E); it is byte 0x2F of the region's RDAT block (3931:025D, filled by sub_6C5C1), so the region setup writes it
    // (MusicDriver.RegionMusic, the cell the driver shares with the world)
    // UNCERTAIN: the name; the cell's content per region is the resource's.
    public byte MusicSlot
    {
        get => Music.RegionMusic;
        set => Music.RegionMusic = value;
    }

    /// <summary>
    /// Sets the music volume: ignored for descriptor id 0x71; otherwise clamped to 0..100 (at most 90 for device type 3), stored, and applied to the active sequence at
    /// once.
    /// </summary>
    /// <param name="volume">the volume asked for (a word)</param>
    /// <returns>the music volume now stored (the old one when the descriptor refuses)</returns>
    // orig: sub_45D1A exe 0x3B11A matched; tests: SoundEngineModeTests
    // UNVERIFIED: no original case; ported from the matched C.
    // C: the volume is a signed word, so a negative one becomes 0; the upper bound is applied before the device-type bound, and the stored cell is a byte.
    // The device is told the volume of the active sequence slot even when that is -1 (no sequence): the host ignores a slot it does not know.
    public int SetMusicVolume(int volume)
    {
        if (Music.DeviceDescriptor == MusicDriver.RefusingDevice)
        {
            return MusicVolume;
        }
        volume = (short)volume;
        if (volume > HighestMusicVolume)
        {
            volume = HighestMusicVolume;
        }
        if (volume < 0)
        {
            volume = 0;
        }
        if (Info.Type == RolandDeviceType && volume > HighestRolandMusicVolume)
        {
            volume = HighestRolandMusicVolume;
        }
        MusicVolume = (byte)volume;
        Device.SetSequenceVolume(ActiveSequence, MusicVolume, 0);
        return MusicVolume;
    }

    /// <summary>Runs the pump once when the active music sequence is still playing, so that it is retired before the mode changes.</summary>
    private void RetireMusicIfPlaying()
    {
        if (Device.SequenceStatus(ActiveSequence) == SequencePlaying)
        {
            Pump();
        }
    }

    /// <summary>
    /// Sets the sound mode, the device state word: modes 5 and 3 first retire a music sequence that is still playing, and modes 5 and 2 stop every effect. Mode 3 also sets the sequence flag and mode 4 clears it. The mode is stored in all cases except descriptor id 0x71, which answers 5 and changes
    /// nothing.
    /// </summary>
    /// <param name="mode">the mode (a word); the callers pass 2, 3, 4 and 5</param>
    /// <returns>the mode stored, or 5 for descriptor id 0x71</returns>
    // orig: sub_4141B exe 0x3681B matched (the status test is sub_44756, the pump sub_45ADE = Pump, the effect stop sub_41ADC = StopEffects); tests: SoundEngineModeTests, AudioStateReplayTests
    // Original cases: audio_state/control.json replays modes 0, 1 and 4 and the refusing descriptor (state assigned, the sequence flag cleared by 4, 5 answered unassigned).
    // UNVERIFIED: modes 2, 3 and 5 (the active sequence and effect stops) have no original case; ported from the matched C.
    // UNCERTAIN: what the modes are called; 2 is the state the effect requests refuse, 3 and 5 the ones the music code refuses (the three constants of the sound rules).
    // C: the tests run in order on the old state: the pump and the effect stop see the previous mode, not the one being set; the pump refuses itself when that was 3 or 5.
    public int SetSoundMode(int mode)
    {
        if (Music.DeviceDescriptor == MusicDriver.RefusingDevice)
        {
            return SoundMode.Disabled;
        }
        mode = (short)mode;
        if (mode == SoundMode.Disabled)
        {
            RetireMusicIfPlaying();
            StopEffects(AllEffects);
        }
        if (mode == SoundMode.MusicStopped)
        {
            RetireMusicIfPlaying();
            SequenceFlag = 1;
        }
        if (mode == SoundMode.RefusingSounds)
        {
            StopEffects(AllEffects);
        }
        if (mode == SoundMode.Full)
        {
            SequenceFlag = 0;
        }
        Music.DeviceState = (short)mode;
        return mode;
    }

    /// <summary>
    /// Starts the music of a track: with descriptor id 0x71, device state 3 or 5, or a table row without the start bit, the default sequence is loaded and started
    /// instead; otherwise the music of the track is loaded and started at the stored music volume and queued as track 1.
    /// </summary>
    /// <param name="sound">the music id, the index of the three-byte track table (a word)</param>
    /// <returns>true when a sequence was started; false when the music could not be loaded</returns>
    // orig: sub_46402 exe 0x3B802 matched (the default sequence is sub_464BF exe 0x3B8BF and the loader sub_43644 exe 0x38A44, replaced.csv rows; the start is sub_44744); tests: SoundEngineModeTests
    // UNVERIFIED: no original case; ported from the matched C.
    // C: the table row is read at 16-bit offset 3 * sound; the volume is set before the active slot is replaced, so it reaches the previous sequence (usually none), not
    // the one just started; the loader reports failure in the word 3931:0290, which the device's -1 stands for here.
    // DIVERGENCE: the default sequence is the device's (ISoundDevice.LoadDefaultMusic, which also retires the one it replaces); it may throw SoundFatalException
    // (code 0x1E) as the original exits when the resource is missing.
    public bool StartMusic(int sound)
    {
        // instrumentation only (the exercise observer, as PlayMusic reports): the scene packets that play music 26 to 29 start it here
        if (Exercise.Observer is { } observe)
        {
            observe("music", ((byte)sound).ToString());
        }
        sound = (short)sound;
        if (Music.DeviceDescriptor == MusicDriver.RefusingDevice || Music.DeviceState is SoundMode.MusicStopped or SoundMode.Disabled
            || (MusicRowFlags(sound) & StartsWithTrack) == 0)
        {
            ActiveHandle = (short)Device.LoadDefaultMusic();
            Device.StartSequence(ActiveHandle);
            ActiveSequence = ActiveHandle;
            return true;
        }
        if (!LoadMusic(sound))
        {
            return false;
        }
        Device.StartSequence(ActiveHandle);
        SetMusicVolume(MusicVolume);
        ActiveSequence = ActiveHandle;
        Music.QueueMirror = 1;
        SequenceBufferOwned = false;
        return true;
    }

    /// <summary>
    /// Starts the music transition of a slot. Refused for descriptor id 0x71 and device states 3 and 5. When the device asks for a service callback and one is installed,
    /// the callback is given the slot and nothing else happens. Otherwise a slot whose table row lacks the start bit does nothing; one that has it clears the sequence
    /// flag, queues track 1 when the driver is started, and then either hands the slot to the callback (row bit 1, doing nothing without one) or loads the music, starts it,
    /// applies the music volume and records the slot as the transition.
    /// </summary>
    /// <param name="sound">the slot (a word)</param>
    // orig: sub_4592E exe 0x3AD2E asm (the start is the near routine sub_45C61 exe 0x3B061, a replaced.csv row = StartLoadedMusic; the queueing is sub_46217 = MusicDriver.QueueTrack);
    // tests: SoundEngineModeTests
    // UNVERIFIED: no original case.
    // C: the row is read at 16-bit offset 3 * slot, twice; the loader's failure word is tested against 1, the only value it stores; the transition cell is a byte.
    // The callback test comes before the table row is read, so a service callback overrides a row without the start bit.
    public void BeginMusicTransition(int sound)
    {
        sound = (short)sound;
        if (Music.DeviceDescriptor == MusicDriver.RefusingDevice || Music.DeviceState is SoundMode.MusicStopped or SoundMode.Disabled)
        {
            return;
        }
        if ((Info.Flags & 2) != 0 && MusicCallback is not null)
        {
            MusicCallback(sound);
            return;
        }
        if ((MusicRowFlags(sound) & StartsWithTrack) == 0)
        {
            return;
        }
        SequenceFlag = 0;
        if (DriverStarted)
        {
            Music.QueueTrack(FirstTrack);
        }
        if ((MusicRowFlags(sound) & HandledByCallback) != 0)
        {
            MusicCallback?.Invoke(sound);
            return;
        }
        if (!LoadMusic(sound))
        {
            return;
        }
        StartLoadedMusic();
        SetMusicVolume(MusicVolume);
        Music.Transition = (byte)sound;
        Music.QueueMirror = 1;
    }

    // the flag byte of a slot's row in the three-byte table at DS:1675 (the byte at DS:1676 + 3 * slot, the offset a 16-bit word)
    // DIVERGENCE: a row beyond the supplied table (MusicDriver.TrackLimits holds the table from DS:1675) has no flags; the original reads what follows the table.
    private byte MusicRowFlags(int slot)
    {
        var at = (ushort)(slot * 3) + 1;
        return at < Music.TrackLimits.Length ? Music.TrackLimits[at] : (byte)0;
    }
}
