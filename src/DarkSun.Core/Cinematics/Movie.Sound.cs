using DarkSun.Core.Audio;

namespace DarkSun.Core.Cinematics;

// The music operations of the script (opcodes 0x64..0x67). The fades go to the host's audio; the two operations that start a sound call the
// sound rules (SoundEngine.StartMusic and SoundEngine.Play).
public sealed partial class Movie
{
    private SoundEngine Sound => _sound ?? throw new InvalidOperationException("The cinematic player has no sound engine for its music and sound cues.");

    /// <summary>The start-music operation: reads the music id of its operand and starts it unless the pending sequence is already playing.</summary>
    /// <returns>1</returns>
    // orig: sub_993B0 exe 0x92BA0 matched (the status test is sub_44756 on the driver handle DS:3D29 and the pending sequence handle DS:3D2D, the start
    // sub_46402 = SoundEngine.StartMusic); tests: MovieSoundCueTests
    // C: the operand is the script word after this one, its position a 16-bit sum; the id is stored in the overlay's word before it is used
    public int StartMusicCue()
    {
        _state.MusicCue = Operand(1);
        var sound = Sound;
        if (sound.Device.SequenceStatus(sound.PendingHandle) != SoundEngine.SequencePlaying)
        {
            sound.StartMusic((short)_state.MusicCue);
        }
        return 1;
    }

    /// <summary>The sound-cue operation: reads the sound id of its operand and plays it at the default volume and balance.</summary>
    /// <returns>1</returns>
    // orig: sub_9944E exe 0x92C3E matched (the play request sub_41C11 = SoundEngine.Play, called with the long that holds the default volume 0x1770 and
    // the default balance 0x1771); tests: MovieSoundCueTests
    // C: only the low byte of the word read is the sound id
    public int PlaySoundCue()
    {
        _state.SoundCue = Operand(1);
        Sound.Play((byte)_state.SoundCue, SoundEngine.DefaultVolume, SoundEngine.DefaultPan);
        return 1;
    }

    /// <summary>The fade-out operation: ramps the music sequence down over the number of milliseconds of its operand.</summary>
    /// <returns>1</returns>
    // orig: sub_993F8 exe 0x92BE8 matched (sub_45E3D with mode 0x32, replaced.csv: the host's audio ramp); tests: MovieOperationsTests
    public int FadeMusicOut()
    {
        _host.FadeSequence((short)Operand(1), 0x32);
        return 1;
    }

    /// <summary>The fade-in operation: ramps the music sequence back up over the number of milliseconds of its operand.</summary>
    /// <returns>1</returns>
    // orig: sub_99423 exe 0x92C13 matched (sub_45E3D with mode 0x33, replaced.csv: the host's audio ramp); tests: MovieOperationsTests
    public int FadeMusicIn()
    {
        _host.FadeSequence((short)Operand(1), 0x33);
        return 1;
    }
}
