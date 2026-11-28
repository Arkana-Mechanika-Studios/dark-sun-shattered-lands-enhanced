using DarkSun.Core.Audio;
using DarkSun.Core.World;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Frontend;

/// <summary>
/// Opens the options window (window 0x4074): the scene is suspended, what the sound is doing is remembered, the window comes up with its message callback, draw hooks and the
/// callback of its first control, is shown and presented.
/// </summary>
/// <param name="world">the world whose scene the window suspends</param>
/// <param name="options">the window's lifetime, which holds the sound remembered for its closing</param>
/// <param name="music">the music state, whose enabled flag is the sound gate (DS:1162)</param>
/// <param name="audio">the music and sound toggles and the music volume</param>
/// <param name="sound">the sound rules, which hold the music slot that plays</param>
/// <param name="s">what the opener works through (the window opener, the GUI manager, the display, the cursor)</param>
/// <param name="handles">the window's handlers: its message callback (sub_871DF), the callback after its controls (sub_876FD), the draw hook (sub_7BE47) and the first control's callback (sub_877F8)</param>
/// <param name="musicPlaying">whether the sound driver is playing music (the host's status query)</param>
/// <param name="playingVolume">the volume of the playing stream (the host's query)</param>
// orig: sub_870F0 exe 0x7F3D0 (symbolic assembly read against the disassembly; far 42DB:0048); the queries are sub_455B4 exe 0x3A9B4 (replaced.csv: host audio playback status) and
// 35D1:00C5 = sub_45DD5 exe 0x3B1D5 (replaced.csv: the playing stream's volume and state); tests: OptionsOpenerTests
public sealed class OptionsOpener(GameWorld world, OptionsWindow options, MusicState music, AudioSettings audio, SoundEngine sound, ScreenOpenServices s, ScreenHandles handles, Func<bool> musicPlaying,
    Func<byte> playingVolume)
{
    /// <summary>The window template and its position.</summary>
    // orig: the operands of sub_6BCD2 in sub_870F0 (0x4074, the dword 0x2A0037)
    public const int Template = 0x4074;
    public const int WindowX = 0x37;
    public const int WindowY = 0x2A;

    /// <summary>The input mode the window is opened in.</summary>
    public const int InputMode = 2;

    /// <summary>The control that gets the first callback (the music toggle's button).</summary>
    public const int CallbackControl = 0x27D9;

    private const int WaitCursor = 1;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly OptionsWindow _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly MusicState _music = music ?? throw new ArgumentNullException(nameof(music));
    private readonly AudioSettings _audio = audio ?? throw new ArgumentNullException(nameof(audio));
    private readonly SoundEngine _sound = sound ?? throw new ArgumentNullException(nameof(sound));
    private readonly ScreenOpenServices _s = s ?? throw new ArgumentNullException(nameof(s));
    private readonly ScreenHandles _handles = handles ?? throw new ArgumentNullException(nameof(handles));
    private readonly Func<bool> _musicPlaying = musicPlaying ?? throw new ArgumentNullException(nameof(musicPlaying));
    private readonly Func<byte> _playingVolume = playingVolume ?? throw new ArgumentNullException(nameof(playingVolume));

    /// <summary>The window as a GUI window while it is open, or null.</summary>
    public GuiOpenWindow? GuiWindow { get; private set; }

    /// <summary>
    /// Opens the window. With sound on (DS:1162) the music that is playing is remembered (and the sound slot that plays it), and with the music toggle (DS:11AA) on the music volume
    /// becomes the playing stream's. The window takes the main window's place while it is open.
    /// </summary>
    // orig: sub_870F0 exe 0x7F3D0: sub_27B2A, sub_29D26(2); DS:1162 set: DS:9405 = sub_455B4(), and when it is set DS:9404 = the byte 3931:028C, and with DS:11AA set DS:232E = 35D1:00C5();
    // the hold counter; sub_6BCD2(0x4074, 0x37, 0x2A, 42DB:0043) into 3FA9:0000 and DS:11A4; sub_36C07 (4272:0098); sub_36BD7 (42DB:0034); sub_3B1F6 (the control 0x27D9, 42DB:002F);
    // sub_79C49(42DB:0043); sub_364D8; sub_284FD(1); the cursor sub_6C103(0x11771); sub_284BD(1)
    // C: the music volume is read only when both the sound and the music toggle are on, and the sound slot only when music plays
    // DIVERGENCE: the hold counter, the registration of the callback (sub_79C49) and the release are the host's (replaced.csv). After the window opener's fatal exit returned the window
    // is not set up
    public void Open()
    {
        _world.SuspendScene();
        _s.SetInputMode(InputMode);
        if (_music.Enabled)
        {
            _options.MusicWasPlaying = _musicPlaying();
            if (_options.MusicWasPlaying)
            {
                _options.MusicSound = _sound.MusicSlot;
            }
            if (_audio.MusicSetting != 0)
            {
                _audio.Volume = _playingVolume();
            }
        }
        var window = _s.OpenWindow(Template, WindowX, WindowY, _handles.Message);
        GuiWindow = window;
        if (window is null)
        {
            return;
        }
        var canvas = _s.Canvas(window);
        _options.Window = canvas;
        _world.HudText.Window = canvas;
        GuiWindowCallbacks.SetBeforeControlsCallback(window, _handles.BeforeControls);
        GuiWindowCallbacks.SetAfterControlsCallback(window, _handles.AfterControls);
        window.Controls.SetUserData(CallbackControl, _handles.ListButton);
        _s.Gui.ShowWindow(window);
        _s.Display.Present();
        _s.SelectCursor(ScreenOpening.DefaultCursor, WaitCursor);
    }
}
