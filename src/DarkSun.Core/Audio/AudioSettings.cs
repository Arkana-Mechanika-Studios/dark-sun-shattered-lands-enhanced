using DarkSun.Core.World;

namespace DarkSun.Core.Audio;

/// <summary>
/// The music and sound-effect options of the settings window and what applying them does to the sound rules: the two toggles, the music volume and the slider position.
/// The window that edits them is not ported.
/// </summary>
// orig: the options cells DS:11AA, DS:4B5FFA, DS:232E and DS:2330 and sub_87674 exe 0x7F954 (overlay 188); the other options cells (DS:11AC animations, DS:11AE
// difficulty) are not touched by it; DS:232F is EffectsVolume
// C: which toggle is which is read from the mode each pair selects in SoundEngine.SetSoundMode (mode 3 retires the music, mode 2 stops the effects) and from the
// toggle that starts the music transition; the HUD's 0x411 (HudCallbacks.Main) flips DS:11AA with the music notice, and the options window is ported
public sealed class AudioSettings(SoundEngine sound, MusicState music)
{
    /// <summary>The music toggle as last applied (a change of it restarts the music).</summary>
    // orig: word DS:11AA (the window's first toggle, control 0x3FAC)
    public short MusicSetting { get; set; }

    /// <summary>The sound-effects toggle as last applied.</summary>
    // orig: word at the file-offset name mechanic_item_N_4b5ffa (the window's second toggle, control 0x3FAD)
    public short SoundSetting { get; set; }

    /// <summary>The music volume the window sets; applying a changed music toggle gives it to the sound rules.</summary>
    // orig: byte DS:232E
    // UNCERTAIN: the name; it is the value passed to the music volume setter and the upper end of the window's first slider.
    public byte Volume { get; set; }

    /// <summary>The position of the window's first slider; a changed music toggle raises it to <see cref="Volume"/> when the sound rules end up with less.</summary>
    // orig: byte DS:2330
    public byte SliderPosition { get; set; }

    /// <summary>The sound-effects volume the window's second slider shows (0..0x7F); the window gives it to the sound rules when it changes.</summary>
    // orig: byte DS:232F (initially 63), the value of the options window's second slider (sub_876FD draws it; sub_871DF changes it)
    // UNCERTAIN: the name; that it is the effects volume is read from sub_871DF, which hands it to sub_414B5 when the effects toggle is on
    public byte EffectsVolume { get; set; }

    /// <summary>
    /// Applies the music and sound-effect toggles. With the sound gate (DS:1162) off both are taken as off. When it is on, the device mode is set from the pair (both 4,
    /// music only 2, effects only 3, neither 5); a changed music toggle also starts the music transition of the driver's music slot and gives the volume to the music, and
    /// when the music then holds less than the volume the slider position is set to the volume. Both toggles are stored.
    /// </summary>
    /// <param name="musicOn">the music toggle asked for (a word)</param>
    /// <param name="soundOn">the sound-effects toggle asked for (a word)</param>
    // orig: sub_87674 exe 0x7F954 matched (the mode setter sub_4141B = SoundEngine.SetSoundMode, the transition sub_4592E = BeginMusicTransition, the volume setter sub_45D1A =
    // SetMusicVolume); tests: AudioSettingsTests
    // UNVERIFIED: no original case; ported from the matched C.
    // C: the music toggle is compared with the stored word as a whole, so 2 against 1 counts as a change; the volume the setter answers is compared with the byte as signed ints.
    public void Apply(int musicOn, int soundOn)
    {
        ApplyToggles(musicOn, soundOn);
    }

    /// <summary>
    /// Restores the settings a loaded game saved (the preferences record): the volumes, the slider and both toggles are stored, the toggles are applied (the music toggle is
    /// already the stored one, so no music transition starts), and with the sound gate on the slider is raised to the volume when the music holds less, and with the effects
    /// on track 1 is played at the effects volume.
    /// </summary>
    // orig: the tail of sub_7D09B (overlay 178, matched): DS:232E, DS:232F, DS:2330, 4B5F:FA and DS:11AA from the record, then sub_87674 (DS:11AA, 4B5F:FA); with DS:1162: unless
    // DS:11AA is 0 or sub_45D1A (DS:232E) answers at least DS:232E, DS:2330 = DS:232E; with 4B5F:FA sub_414B5 (1, DS:232F)
    public void Restore(byte volume, byte effectsVolume, byte sliderPosition, short soundOn, short musicOn)
    {
        (Volume, EffectsVolume, SliderPosition, SoundSetting, MusicSetting) = (volume, effectsVolume, sliderPosition, soundOn, musicOn);
        ApplyToggles(musicOn, soundOn);
        if (!music.Enabled)
        {
            return;
        }
        if (MusicSetting != 0 && sound.SetMusicVolume(Volume) < Volume)
        {
            SliderPosition = Volume;
        }
        if (SoundSetting != 0)
        {
            sound.PlayTrack(RestoredTrack, EffectsVolume);
        }
    }

    // orig: the first argument of sub_414B5 in sub_7D09B
    private const int RestoredTrack = 1;

    private void ApplyToggles(int musicOn, int soundOn)
    {
        var (musicWord, soundWord) = ((short)musicOn, (short)soundOn);
        if (music.Enabled)
        {
            sound.SetSoundMode(musicWord != 0 ? (soundWord != 0 ? SoundMode.Full : SoundMode.RefusingSounds) : (soundWord != 0 ? SoundMode.MusicStopped : SoundMode.Disabled));
            if (MusicSetting != musicWord)
            {
                sound.BeginMusicTransition(sound.MusicSlot);
                if (sound.SetMusicVolume(Volume) < Volume)
                {
                    SliderPosition = Volume;
                }
            }
        }
        else
        {
            // without a music device both toggles are stored as off
            (musicWord, soundWord) = (0, 0);
        }
        MusicSetting = musicWord;
        SoundSetting = soundWord;
    }
}
