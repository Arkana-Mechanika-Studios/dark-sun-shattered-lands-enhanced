using DarkSun.Core.Audio;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using static DarkSun.Core.Frontend.OptionsLayout;

namespace DarkSun.Core.Frontend;

/// <summary>What the options window's message callback works through.</summary>
/// <param name="Hud">the interface's common callbacks, which take the keys the window does not</param>
/// <param name="RefreshDisplay">refreshes the display (<c>GuiManager.RefreshDisplay</c>)</param>
/// <param name="OpenCommandBar">opens the command bar (<c>CommandBarWindow.Open</c>)</param>
/// <param name="Present">shows what was drawn (the display exchange)</param>
/// <param name="Flush">empties the input queue (<c>InputQueue.FlushInput</c>)</param>
/// <param name="PlayTrack">plays a sound track at a volume (<c>SoundEngine.PlayTrack</c>)</param>
// orig: the calls sub_871DF exe 0x7F4BF makes: the stubs 4272:0020 (sub_79E43) and 420D:0020 (sub_6B757), sub_39A8E, sub_284FD, sub_29325 and sub_414B5
public sealed record OptionsMessageServices(IHudCallbacks Hud, Action RefreshDisplay, Action OpenCommandBar, Action Present, Action Flush, Action<int, int> PlayTrack);

/// <summary>
/// The options window's message callback: a close request closes the window, a key goes to the interface's main callback, and a control message does what the control is for: leaves the
/// window, opens the command bar, steps the music, effects or difficulty slider, toggles the music, the effects or the animations, or shows the credits.
/// </summary>
/// <param name="world">the world whose difficulty, animation option and scene the window changes</param>
/// <param name="options">the window's lifetime</param>
/// <param name="pages">the window's pages, whose credits page the ABOUT button shows</param>
/// <param name="audio">the audio options the controls change</param>
/// <param name="music">the music state, whose enabled flag is the sound gate (DS:1162)</param>
/// <param name="sound">the sound rules, which take the music volume</param>
/// <param name="sliders">the horizontal bar the sliders are drawn with</param>
/// <param name="services">what the callback works through</param>
// orig: overlay 188 sub_871DF exe 0x7F4BF (mechanical asm, checked against the disassembly and the jump table that follows the routine: twelve keys and twelve targets); the near callees are
// sub_87631 (OptionsWindow.Close), sub_87674 (AudioSettings.Apply), sub_87910 (GuiControls.CycleButton) and sub_87960 (OptionsPages.ShowCredits); tests: OptionsMessageTests
public sealed class OptionsMessage(GameWorld world, OptionsWindow options, OptionsPages pages, AudioSettings audio, MusicState music, SoundEngine sound, SliderBar sliders,
    OptionsMessageServices services)
{
    /// <summary>The exit button, which closes the window.</summary>
    public const int ExitButton = ScreenButton.Exit;

    /// <summary>The command bar button, which opens the command bar.</summary>
    public const int CommandsButton = 0x2C2C;

    /// <summary>The music toggle.</summary>
    public const int MusicToggle = OptionsPages.MusicToggle;

    /// <summary>The sound-effects toggle.</summary>
    public const int SoundToggle = OptionsPages.SoundToggle;

    /// <summary>The ABOUT button, which shows the credits page.</summary>
    public const int AboutButton = 0x3FAE;

    /// <summary>The animations toggle.</summary>
    public const int AnimationsToggle = OptionsPages.AnimationsToggle;

    /// <summary>The arrow that raises the music slider.</summary>
    public const int MusicUp = 0x3FB0;

    /// <summary>The arrow that lowers the music slider.</summary>
    public const int MusicDown = 0x3FB1;

    /// <summary>The arrow that raises the effects slider.</summary>
    public const int EffectsUp = 0x3FB2;

    /// <summary>The arrow that lowers the effects slider.</summary>
    public const int EffectsDown = 0x3FB3;

    /// <summary>The arrow that raises the difficulty.</summary>
    public const int DifficultyUp = 0x3FB4;

    /// <summary>The arrow that lowers the difficulty.</summary>
    public const int DifficultyDown = 0x3FB5;

    /// <summary>How far an arrow moves the music slider.</summary>
    public const int MusicStep = 6;

    /// <summary>How far an arrow moves the effects slider.</summary>
    public const int EffectsStep = 7;

    /// <summary>The most the effects slider holds.</summary>
    public const int EffectsMaximum = 0x7F;

    /// <summary>The sound track that is played to let the player hear the effects volume.</summary>
    public const int VolumeTrack = 0x47;

    // the data segment: the bytes (two to a difficulty) of the sound tracks the difficulty's arrows play
    private const int DifficultyTracks = 0x2341;

    // the camera's scroll steps with the animations on and off
    private const int AnimatedStep = 4;
    private const int PlainStep = 0x10;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly OptionsWindow _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly OptionsPages _pages = pages ?? throw new ArgumentNullException(nameof(pages));
    private readonly AudioSettings _audio = audio ?? throw new ArgumentNullException(nameof(audio));
    private readonly MusicState _music = music ?? throw new ArgumentNullException(nameof(music));
    private readonly SoundEngine _sound = sound ?? throw new ArgumentNullException(nameof(sound));
    private readonly SliderBar _sliders = sliders ?? throw new ArgumentNullException(nameof(sliders));
    private readonly OptionsMessageServices _services = services ?? throw new ArgumentNullException(nameof(services));

    private PartsData Data => _world.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    // DS:11A4: the main window's pointer, which is the options window while it is open
    private IWindowCanvas Main => _world.HudText.Window ?? throw new InvalidOperationException("The main window is not set (DS:11A4 is null).");

    /// <summary>The window's message callback.</summary>
    /// <param name="message">the GUI message: the event in word 0 and the control in word 1</param>
    /// <returns>-1 for a close request, else 0</returns>
    // orig: sub_871DF (the message by value): the steps 6 and 7 are the locals; event 1 runs sub_87631 and answers 0xFFFF; event 6 pushes the closer 42DB:003E (sub_87631) and the message
    // and calls the main callback 4272:0020; event 2 looks the control up in the twelve keys at overlay 0x511 and jumps through the targets 0x18 bytes after them (the controls 0x2844, 0x2C2C,
    // 0x3FAC to 0x3FB5 and 0x3FAE and 0x3FAF are the twelve); any other event, and every event but the close request, ends with sub_29325 and the answer 0
    public int Message(GuiMessage message)
    {
        switch (message.Event)
        {
            case GuiEvent.Close:
                _options.Close();
                return -1;
            case GuiEvent.Key:
                _services.Hud.Main(message, _options.Close);
                break;
            case GuiEvent.Control:
                Control(message.ControlId);
                break;
        }
        _services.Flush();
        return 0;
    }

    private void Control(int control)
    {
        switch (control)
        {
            case ExitButton:
                _options.Close();
                _world.ResumeScene();
                _services.RefreshDisplay();
                break;
            case CommandsButton:
                // DIVERGENCE: sub_7BA9D (the redraw of the screen left) is the host's (replaced.csv)
                _options.Close();
                _services.OpenCommandBar();
                break;
            case MusicUp:
            case MusicDown:
                MusicArrow(control);
                break;
            case MusicToggle:
                ToggleMusic();
                break;
            case SoundToggle:
                ToggleSound();
                break;
            case EffectsUp:
            case EffectsDown:
                EffectsArrow(control);
                break;
            case DifficultyUp:
            case DifficultyDown:
                DifficultyArrow(control);
                break;
            case AboutButton:
                _pages.ShowCredits();
                break;
            case AnimationsToggle:
                ToggleAnimations();
                break;
        }
    }

    /// <summary>
    /// An arrow of the music slider: the volume goes up or down by 6 (down, a volume of 6 or less goes to 0), the up arrow with the music off turns it on at the step, the volume is held
    /// to the slider's end, a volume of 0 turns the music off, with the sound on the sound rules take the volume (and when they keep less the slider's end becomes the volume), and the
    /// slider is drawn and shown.
    /// </summary>
    // orig: sub_871DF, the targets for 0x3FB1 (down) and 0x3FB0 (up, which enters at the shared part): the volume DS:232E is compared with the step; sub_87674 (AudioSettings.Apply) with the
    // music on and the sound toggle DS:11A8, sub_87910 (3FAC, DS:11AA); DS:232E becomes the step, grows by it as a byte and is held to DS:2330 (unsigned); at 0 sub_87674 (0, DS:11A8) and
    // sub_87910 again; with DS:1162 sub_45D1A (DS:232E) and when it answers less than the volume DS:2330 becomes the volume; sub_7B256 (DS:11A4, 0x4B, 0x1A, DS:2330, DS:232E or 0 with
    // DS:11AA clear); sub_284FD (1)
    // C: the step is added to the volume as a byte, so -6 wraps as the subtraction of 6; the compare of the volume with the step is a compare of words
    private void MusicArrow(int control)
    {
        var step = MusicStep;
        if (control == MusicDown)
        {
            if (_audio.Volume > step)
            {
                step = -step;
            }
            else
            {
                _audio.Volume = 0;
                step = 0;
            }
        }
        if (_audio.MusicSetting == 0 && control == MusicUp)
        {
            _audio.Apply(1, _audio.SoundSetting);
            Main.Controls.CycleButton(MusicToggle, _audio.MusicSetting);
            _audio.Volume = (byte)step;
        }
        _audio.Volume = (byte)(_audio.Volume + step);
        if (_audio.Volume > _audio.SliderPosition)
        {
            _audio.Volume = _audio.SliderPosition;
        }
        if (_audio.Volume == 0)
        {
            _audio.Apply(0, _audio.SoundSetting);
            Main.Controls.CycleButton(MusicToggle, _audio.MusicSetting);
        }
        if (_music.Enabled && _sound.SetMusicVolume(_audio.Volume) < _audio.Volume)
        {
            _audio.SliderPosition = _audio.Volume;
        }
        MusicSlider();
        _services.Present();
    }

    /// <summary>The music toggle: the music turns on or off, the button is cycled and the slider drawn (without showing it).</summary>
    // orig: sub_871DF, the target for 0x3FAC: sub_87674 (DS:11AA is 0, DS:11A8), sub_87910 (3FAC, DS:11AA), sub_7B256 (DS:11A4, 0x4B, 0x1A, DS:2330, DS:232E or 0 with DS:11AA clear)
    private void ToggleMusic()
    {
        _audio.Apply(_audio.MusicSetting == 0 ? 1 : 0, _audio.SoundSetting);
        Main.Controls.CycleButton(MusicToggle, _audio.MusicSetting);
        MusicSlider();
    }

    /// <summary>The sound-effects toggle: the effects turn on or off, with the sound on a track is played at the volume to hear it, the button is cycled and the slider drawn.</summary>
    // orig: sub_871DF, the target for 0x3FAD: sub_87674 (DS:11AA, DS:11A8 is 0); with DS:1162 and the effects on sub_414B5 (0x47, DS:232F); sub_87910 (3FAD, DS:11A8); sub_7B256
    // (DS:11A4, 0x4B, 0x2D, 0x7F, DS:232F or 0 with DS:11A8 clear)
    private void ToggleSound()
    {
        _audio.Apply(_audio.MusicSetting, _audio.SoundSetting == 0 ? 1 : 0);
        HearEffects();
        Main.Controls.CycleButton(SoundToggle, _audio.SoundSetting);
        EffectsSlider();
    }

    /// <summary>
    /// An arrow of the effects slider: the volume goes up or down by 7 (down, a volume of 7 or less goes to 0), the up arrow with the effects off turns them on at 1, the volume is held to
    /// 0x7F, a volume of 0 turns the effects off, the volume is heard and the slider is drawn and shown.
    /// </summary>
    // orig: sub_871DF, the targets for 0x3FB3 (down) and 0x3FB2 (up): DS:232F is compared with the step; with DS:11A8 clear and the up arrow sub_87674 (DS:11AA, 1), sub_87910 (3FAD, DS:11A8)
    // and DS:232F = 1; DS:232F grows by the step as a byte and is held to 0x7F (unsigned); at 0 sub_87674 (DS:11AA, 0) and sub_87910 again; with DS:1162 and the effects on sub_414B5 (0x47,
    // DS:232F); sub_7B256 (DS:11A4, 0x4B, 0x2D, 0x7F, DS:232F or 0 with DS:11A8 clear); sub_284FD (1)
    private void EffectsArrow(int control)
    {
        var step = EffectsStep;
        if (control == EffectsDown)
        {
            if (_audio.EffectsVolume > step)
            {
                step = -step;
            }
            else
            {
                _audio.EffectsVolume = 0;
                step = 0;
            }
        }
        if (_audio.SoundSetting == 0 && control == EffectsUp)
        {
            _audio.Apply(_audio.MusicSetting, 1);
            Main.Controls.CycleButton(SoundToggle, _audio.SoundSetting);
            _audio.EffectsVolume = 1;
        }
        _audio.EffectsVolume = (byte)(_audio.EffectsVolume + step);
        if (_audio.EffectsVolume > EffectsMaximum)
        {
            _audio.EffectsVolume = EffectsMaximum;
        }
        if (_audio.EffectsVolume == 0)
        {
            _audio.Apply(_audio.MusicSetting, 0);
            Main.Controls.CycleButton(SoundToggle, _audio.SoundSetting);
        }
        HearEffects();
        EffectsSlider();
        _services.Present();
    }

    /// <summary>
    /// An arrow of the difficulty slider: the difficulty goes up or down by one, held to 0..3; the slider is drawn, the difficulty's name written centred under it, the display shown and, with
    /// the sound and the effects on, the difficulty's track played at the effects volume.
    /// </summary>
    // orig: sub_871DF, the targets for 0x3FB4 (+2 then the shared -1) and 0x3FB5: DS:11AE grows (signed), 4 or more becomes 3, below 0 becomes 0; sub_7B256 (DS:11A4, 0x41, 0x40, 3, DS:11AE);
    // window_format_text at (0x6A - sub_295F1(name) / 2, 0x42) of the name at DS:2331 + 4 * DS:11AE with the format DS:2388 ("%C%C%C%s", 0 -> 0xFF, 0xFE -> 0x2F, 0x14 -> 0x11); sub_284FD (1);
    // with DS:1162 and DS:11A8 sub_414B5 (the byte at DS:2341 + 2 * DS:11AE, DS:232F)
    // C: the name's table is indexed by the difficulty word shifted left twice in 16 bits; the centring is a signed division by two
    private void DifficultyArrow(int control)
    {
        var difficulty = _world.Difficulty + (control == DifficultyUp ? 1 : -1);
        difficulty = difficulty >= DifficultyMaximum + 1 ? DifficultyMaximum : difficulty;
        difficulty = difficulty < 0 ? 0 : difficulty;
        _world.Difficulty = difficulty;
        var main = Main;
        _sliders.Draw(main, DifficultySliderX, DifficultySliderY, DifficultyMaximum, difficulty);
        var name = Data.Text(Data.Word((ushort)(DifficultyNames + (ushort)(difficulty << 2))));
        main.DrawText(name, (short)(DifficultyNameCentre - (short)main.TextWidth(name) / 2), DifficultyNameY, DifficultyNameForeground, DifficultyNameBackground);
        _services.Present();
        if (_music.Enabled && _audio.SoundSetting != 0)
        {
            _services.PlayTrack((byte)Data.Word(DifficultyTracks + difficulty * 2), _audio.EffectsVolume);
        }
    }

    /// <summary>The animations toggle: the option flips, the camera's scroll steps follow it (smaller with the animations on) and the button is cycled.</summary>
    // orig: sub_871DF, the target for 0x3FAF: DS:11AC becomes 1 when it was 0 and 0 when it was not; sub_6C0D6 (4, 4, 0x10, 0x10) with the animations on, (0x10, 0x10, 0x10, 0x10) off;
    // sub_87910 (3FAF, DS:11AC)
    private void ToggleAnimations()
    {
        var state = _world.CombatState;
        state.AnimationMode = (short)(state.AnimationMode == 0 ? 1 : 0);
        if (state.AnimationMode != 0)
        {
            _world.Camera.SetSteps(AnimatedStep, AnimatedStep, PlainStep, PlainStep);
        }
        else
        {
            _world.Camera.SetSteps(PlainStep, PlainStep, PlainStep, PlainStep);
        }
        Main.Controls.CycleButton(AnimationsToggle, state.AnimationMode);
    }

    // the music slider: its end and the volume, nothing with the music off
    private void MusicSlider() =>
        _sliders.Draw(Main, MusicSliderX, MusicSliderY, _audio.SliderPosition, _audio.MusicSetting != 0 ? _audio.Volume : 0);

    // the effects slider: the volume, nothing with the effects off
    private void EffectsSlider() =>
        _sliders.Draw(Main, EffectsSliderX, EffectsSliderY, EffectsMaximum, _audio.SoundSetting != 0 ? _audio.EffectsVolume : 0);

    // the track that lets the player hear the effects volume, with the sound on and the effects on
    private void HearEffects()
    {
        if (_music.Enabled && _audio.SoundSetting != 0)
        {
            _services.PlayTrack(VolumeTrack, _audio.EffectsVolume);
        }
    }
}
