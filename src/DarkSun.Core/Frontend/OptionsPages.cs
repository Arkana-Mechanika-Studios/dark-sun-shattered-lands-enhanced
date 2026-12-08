using DarkSun.Core.Audio;
using DarkSun.Core.World.Inventory;
using static DarkSun.Core.Frontend.OptionsLayout;

namespace DarkSun.Core.Frontend;

/// <summary>
/// The options window's two pages: the controls (the music, sound-effects and animations toggles, the music and effects volume sliders and the difficulty
/// slider with its name) and the credits page behind the ABOUT button, with the callbacks that change from one page to the other.
/// </summary>
/// <param name="options">the options window, whose window pointer (3FA9:0000) the pages draw into and whose host takes the callbacks</param>
/// <param name="hud">the main window's holder: its window pointer (DS:11A4) is the options window while the window is open, and the description line is its</param>
/// <param name="audio">the audio options: the toggles, the volumes and the slider's position</param>
/// <param name="sliders">the horizontal bar the sliders are drawn with</param>
/// <param name="pieces">the interface pictures, one of which is the window's frame</param>
// orig: overlay 188 sub_876FD exe 0x7F9DD (redraw), sub_87960 exe 0x7FC40 (credits page) and sub_87A94 exe 0x7FD74 (key callback), matched C; tests: OptionsPagesTests
public sealed class OptionsPages(OptionsWindow options, HudText hud, AudioSettings audio, SliderBar sliders, PieceBitmaps pieces)
{
    /// <summary>The music toggle's button.</summary>
    public const int MusicToggle = 0x3FAC;

    /// <summary>The sound-effects toggle's button.</summary>
    public const int SoundToggle = 0x3FAD;

    /// <summary>The animations toggle's button.</summary>
    public const int AnimationsToggle = 0x3FAF;

    /// <summary>The first of the ten controls the credits page hides (and the controls page shows again).</summary>
    public const int FirstControl = 0x3FAC;

    /// <summary>The last of the ten controls.</summary>
    public const int LastControl = 0x3FB5;

    /// <summary>The control that holds the window's key callback in its user field.</summary>
    // the id sub_3B1F6 is given in sub_87960 and sub_87A94
    // UNCERTAIN: what the control is; the two routines use it only as the holder of the handler
    public const int KeyControl = 0x27D9;

    /// <summary>The user field of <see cref="KeyControl"/> on the credits page: the key callback sub_87A94 exe 0x7FD74.</summary>
    // DIVERGENCE: the user field of an AFPM control is a far pointer in the original; the rewrite stores the file offset of the routine it points at (as ContainerPanels does)
    public const uint KeyCallback = 0x7FD74;

    /// <summary>The user field of <see cref="KeyControl"/> on the controls page: the help callback sub_877F8 exe 0x7FAD8 (<see cref="OptionsHelp.Hover"/>).</summary>
    public const uint HoverCallback = 0x7FAD8;

    /// <summary>The first control after the ten that the credits page hides and the controls page shows.</summary>
    // the id the loops of sub_87960 and sub_87A94 end with
    public const int FirstExtraControl = 0x2844;

    /// <summary>The second control after the ten.</summary>
    public const int SecondExtraControl = 0x2C2C;

    // the data-segment offsets: the nine credits lines (far pointers) and the version text
    private const int CreditLines = 0x2349;
    private const int CreditCount = 9;
    private const int VersionText = 0x2517;
    private const int CreditsX = 0x2A;
    private const int CreditsY = 0x13;
    private const int CreditsStep = 8;
    private const int VersionControl = 0x2843;
    private const int CreditsColourFirst = 0xFF;
    private const int CreditsColourSecond = 0xFE;
    private const int CreditsColourThird = 0x14;

    private readonly OptionsWindow _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly HudText _hud = hud ?? throw new ArgumentNullException(nameof(hud));
    private readonly AudioSettings _audio = audio ?? throw new ArgumentNullException(nameof(audio));
    private readonly SliderBar _sliders = sliders ?? throw new ArgumentNullException(nameof(sliders));
    private readonly PieceBitmaps _pieces = pieces ?? throw new ArgumentNullException(nameof(pieces));

    /// <summary>Whether the credits page has seen its key 0x40; only then does key 0x20 bring the controls page back.</summary>
    // orig: word DS:9CDC, cleared when the credits page is built (sub_87960) and set by key 0x40 (sub_87A94)
    // UNCERTAIN: the name; the keys 0x20 and 0x40 are the callback's mask word, not characters (the events of the page's own button)
    // the word is also the last word of the spell list DS:9B86..DS:9CDD and the action menu's armed word (SpellScreenWindow.GroupPictureArmed): one cell, so the
    // credits press leaves the list word 171 at 1 (native sweeps/screens/cr16-screen-options-credits-click-c1)
    public bool KeySeen
    {
        get => _hud.World.SpellWindow.GroupPictureArmed;
        set => _hud.World.SpellWindow.GroupPictureArmed = value;
    }

    private PartsData Data => _hud.World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    // DS:11A4: the main window's pointer, which is the options window while it is open
    private IWindowCanvas Main => _hud.Window ?? throw new InvalidOperationException("The main window is not set (DS:11A4 is null).");

    // 3FA9:0000: the options window's own pointer
    private IWindowCanvas Own => _options.Window ?? throw new InvalidOperationException("The options window is not open (3FA9:0000 is null).");

    /// <summary>
    /// Draws the controls page: the three toggles are cycled through their states to show the options as they are, the music slider (showing the music volume
    /// against the slider's position, or nothing with the music off), the effects slider and the difficulty slider are drawn, and the difficulty's name is
    /// written centred under it. Nothing is drawn for a missing window.
    /// </summary>
    /// <param name="window">the window the redraw callback is called for, or null</param>
    /// <returns>0 always</returns>
    // orig: sub_876FD exe 0x7F9DD, called with the window
    // the body: a null window pointer answers 0; sub_87910 (GuiControls.CycleButton) on DS:11A4 for the controls 3FAC (DS:11AA), 3FAD (DS:11A8) and 3FAF (DS:11AC);
    // sub_7B256 (SliderBar.Draw) at (0x4B, 0x1A) with the maximum DS:2330 and the value DS:232E (0 with DS:11AA clear), at (0x4B, 0x2D) with the maximum 0x7F and the
    // value DS:232F, at (0x41, 0x40) with the maximum 3 and the value DS:11AE; the name from the far pointer table at DS:2331 + 4 * DS:11AE, window_format_text with
    // the format DS:2388 ("%C%C%C%s", the pairs 0 -> 0xFF, 0xFE -> 0x2F, 0x14 -> 0x11) at x = 0x6A - sub_295F1(name) / 2, y = 0x42 (IWindowCanvas.DrawText)
    // C: the name's table is indexed by the difficulty word shifted left twice in 16 bits (a difficulty beyond the four names reads the data that follows the table);
    // the centring is a signed division by two. The effects slider shows DS:232F whatever the sound toggle says (the key callback shows 0 with the toggle off).
    // DIVERGENCE: the original dereferences DS:11A4 without a check; a missing main window throws InvalidOperationException.
    public int Redraw(IWindowCanvas? window)
    {
        if (window is null)
        {
            return 0;
        }
        var main = Main;
        main.Controls.CycleButton(MusicToggle, _audio.MusicSetting);
        main.Controls.CycleButton(SoundToggle, _audio.SoundSetting);
        main.Controls.CycleButton(AnimationsToggle, _hud.World.CombatState.AnimationMode);
        _sliders.Draw(main, MusicSliderX, MusicSliderY, _audio.SliderPosition, _audio.MusicSetting != 0 ? _audio.Volume : 0);
        _sliders.Draw(main, EffectsSliderX, EffectsSliderY, OptionsMessage.EffectsMaximum, _audio.EffectsVolume);
        var difficulty = _hud.World.Difficulty;
        _sliders.Draw(main, DifficultySliderX, DifficultySliderY, DifficultyMaximum, difficulty);
        var name = Data.Text(Data.Word((ushort)(DifficultyNames + (ushort)(difficulty << 2))));
        main.DrawText(name, (short)(DifficultyNameCentre - (short)main.TextWidth(name) / 2), DifficultyNameY, DifficultyNameForeground, DifficultyNameBackground);
        return 0;
    }

    /// <summary>
    /// Builds the credits page: the key flag is cleared, the redraw callback is taken off the window, the ten controls and the two extra ones are set to state 1
    /// (hidden), the window's frame is drawn, the key callback is put on the control 0x27D9, the nine credits lines are written down the window and the version is
    /// written on the description line of the main window.
    /// </summary>
    // orig: sub_87960 exe 0x7FC40, called with nothing
    // the body: DS:9CDC = 0; sub_36BD7(3FA9:0000, 0) (IOptionsScreen.SetRedrawCallback); sub_3A8EA (GuiControls.SetState) with state 1 for the ids 3FAC to 3FB5, 2844 and
    // 2C2C; sub_7BE47 (PieceBitmaps.DrawWindowFrame); sub_3B1F6 (GuiControls.SetUserData) for 27D9 with sub_87A94; for the nine far pointers at DS:2349
    // window_format_text(3FA9:0000, 0x2A, 0x13 + 8 * line, the text as the format, 0, 0xFF, 0xFE, DS:326E, 0x14, DS:3270); sub_6BB1A (CommandBarWindow.ShowHelp) on
    // DS:11A4 with the id 2843 and the text at DS:2517 ("1.10"); sub_284FD (1)
    // C: each line is a format of its own ("%C%C%C" and the text), taking the six colour words of the call; the two colours DS:326E and DS:3270 are read for each line.
    // DIVERGENCE: the original dereferences both window pointers without a check; a missing one throws InvalidOperationException.
    public void ShowCredits()
    {
        var window = Own;
        KeySeen = false;
        _options.Host.SetRedrawCallback(window, null);
        SetControlStates(window, 1);
        _pieces.DrawWindowFrame(window.Left, window.Top);
        window.Controls.SetUserData(KeyControl, KeyCallback);
        var lines = Data.Texts(CreditLines, CreditCount);
        for (var line = 0; line < CreditCount; line++)
        {
            window.FormatText(CreditsX, CreditsY + line * CreditsStep, lines[line], 0, CreditsColourFirst, CreditsColourSecond, window.TextColor, CreditsColourThird, window.ShadeColor);
        }
        _hud.World.CommandBar.ShowHelp(Main, VersionControl, Data.Text(VersionText));
        window.Refresh();
    }

    /// <summary>
    /// The credits page's key callback: the mask 0x40 sets the key flag; the mask 0x20 with the flag set brings the controls page back (the redraw and help callbacks
    /// are put back, the controls are set to state 0 and the window is drawn again). Any other mask, or 0x20 before 0x40, does nothing.
    /// </summary>
    /// <param name="message">the callback's message: the mask in word 2</param>
    /// <returns>0 always</returns>
    // orig: sub_87A94 exe 0x7FD74 (a0 the event, a2 the control, a4 the mask)
    // the body: the mask 0x40 sets DS:9CDC; the mask 0x20 with DS:9CDC set: sub_36BD7(3FA9:0000, sub_876FD) (IOptionsScreen.SetRedrawCallback),
    // sub_3B1F6(3FA9:0000, 27D9, sub_877F8), sub_3A8EA with state 0 for the ids 3FAC to 3FB5, 2844 and 2C2C, sub_364D8(DS:11A4) (IWindowCanvas.Redraw), sub_284FD (1)
    // C: the flag is not cleared by the return, so a second 0x20 repeats the whole switch.
    // DIVERGENCE: the original dereferences both window pointers without a check; a missing one throws InvalidOperationException.
    public int Key(ReadOnlySpan<short> message)
    {
        switch (message[2])
        {
            case 0x40:
                KeySeen = true;
                break;
            case 0x20 when KeySeen:
                var window = Own;
                _options.Host.SetRedrawCallback(window, Redraw);
                window.Controls.SetUserData(KeyControl, HoverCallback);
                SetControlStates(window, 0);
                Main.Redraw();
                window.Refresh();
                break;
        }
        return 0;
    }

    // the ten controls 0x3FAC to 0x3FB5, then 0x2844 and 0x2C2C, each set to the state (1 hides them for the credits, 0 shows them again)
    private static void SetControlStates(IWindowCanvas window, int state)
    {
        for (var id = FirstControl; id <= LastControl; id++)
        {
            window.Controls.SetState(id, state);
        }
        window.Controls.SetState(FirstExtraControl, state);
        window.Controls.SetState(SecondExtraControl, state);
    }
}
