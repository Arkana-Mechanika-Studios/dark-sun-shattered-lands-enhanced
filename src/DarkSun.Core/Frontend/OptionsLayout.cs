namespace DarkSun.Core.Frontend;

/// <summary>Where the options window draws its sliders and the difficulty's name, shared by its pages (drawing) and its message handler (redrawing on a change).</summary>
// orig: the immediates of the options page's drawing (OptionsPages) and of the message handler's redraws (OptionsMessage), the same in both
internal static class OptionsLayout
{
    // the sliders, in the window: the music slider, the effects slider and the difficulty slider (x, y), and the difficulty slider's maximum
    public const int MusicSliderX = 0x4B;
    public const int MusicSliderY = 0x1A;
    public const int EffectsSliderX = 0x4B;
    public const int EffectsSliderY = 0x2D;
    public const int DifficultySliderX = 0x41;
    public const int DifficultySliderY = 0x40;
    public const int DifficultyMaximum = 3;

    // the difficulty's name under its slider: the centre it is centred on, its row and its colours
    public const int DifficultyNameCentre = 0x6A;
    public const int DifficultyNameY = 0x42;
    public const int DifficultyNameForeground = 0x2F;
    public const int DifficultyNameBackground = 0x11;

    /// <summary>The data-segment offset of the table of the four difficulty names' far pointers.</summary>
    public const int DifficultyNames = 0x2331;
}
