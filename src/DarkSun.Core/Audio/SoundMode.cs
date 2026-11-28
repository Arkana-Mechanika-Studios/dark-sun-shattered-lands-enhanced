namespace DarkSun.Core.Audio;

/// <summary>
/// The sound mode word the settings give the sound engine (and the music driver keeps as its device state): which of the music and the sound
/// effects are on. Constants because the word is stored and compared as a number.
/// </summary>
// orig: the mode the options screen's apply picks from its two toggles (a music toggle and a sound toggle) and sub_4141B (SoundEngine.SetSoundMode) takes
public static class SoundMode
{
    /// <summary>The music is on and the sound effects are refused.</summary>
    public const int RefusingSounds = 2;

    /// <summary>The sound effects are on and the music is stopped.</summary>
    public const int MusicStopped = 3;

    /// <summary>The music and the sound effects are on.</summary>
    public const int Full = 4;

    /// <summary>Neither is on.</summary>
    public const int Disabled = 5;
}
