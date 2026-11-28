using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Frontend;

/// <summary>What the options window needs from the host: taking its window away and starting a sound effect.</summary>
public interface IOptionsScreen
{
    /// <summary>Takes the options window away (the host's window object and its resources).</summary>
    // orig: sub_6BC8F(window, 1) exe 0x6213F (replaced.csv: typed host windows)
    void CloseWindow(IWindowCanvas window);

    /// <summary>Hands a sound effect to the sound trigger, with <see cref="SoundGate.TriggerArgument"/>.</summary>
    // orig: sub_41C11 exe 0x37011 (SoundEngine.Play), called by sub_29C5F once the gate (SoundGate.Play) let the effect through
    void PlayEffect(byte sound);

    /// <summary>Sets the callback the window calls after its controls are drawn (its redraw), or takes it away with null.</summary>
    // orig: sub_36BD7(window, callback) exe 0x2BFD7 (GuiWindowCallbacks.SetAfterControlsCallback); the host's windows are not GuiOpenWindow records, so the slot is the host's
    // DIVERGENCE: a host that keeps no callback slot ignores it (the default does nothing)
    void SetRedrawCallback(IWindowCanvas window, Func<IWindowCanvas?, int>? callback)
    {
    }
}

/// <summary>A host with no window and no sound: closing and playing do nothing.</summary>
public sealed class NullOptionsScreen : IOptionsScreen
{
    /// <summary>The one instance.</summary>
    public static NullOptionsScreen Instance { get; } = new();

    /// <inheritdoc />
    public void CloseWindow(IWindowCanvas window)
    {
    }

    /// <inheritdoc />
    public void PlayEffect(byte sound)
    {
    }
}

/// <summary>
/// The options window's lifetime: what is remembered about the sound when it opens and what closing it does. Closing hands back the sound that was playing when
/// the window opened, takes the window away and clears the two window pointers.
/// </summary>
/// <param name="hud">the main window's holder, whose window pointer (DS:11A4) the window takes over while it is open</param>
/// <param name="music">the music state, whose enabled flag is the sound gate (DS:1162)</param>
/// <param name="gate">the gate in front of the sound effects</param>
// orig: overlay 188 sub_87631 exe 0x7F911 (matched); tests: OptionsWindowTests
// Opening the window (sub_870F0 exe 0x7F3D0) is not ported: it needs the window creator sub_6BCD2 (exe 0x62182); the cursor selector sub_6C103 (exe 0x625B3) is
// CursorSelector and the window's callbacks sub_876FD (exe 0x7F9DD), sub_87960 (exe 0x7FC40) and sub_87A94 (exe 0x7FD74) are OptionsPages (the message callback sub_871DF is OptionsMessage); the window, DS:9404 and DS:9405 are set by whoever opens it.
public sealed class OptionsWindow(HudText hud, MusicState music, SoundGate gate)
{
    private readonly HudText _hud = hud ?? throw new ArgumentNullException(nameof(hud));
    private readonly MusicState _music = music ?? throw new ArgumentNullException(nameof(music));
    private readonly SoundGate _gate = gate ?? throw new ArgumentNullException(nameof(gate));

    /// <summary>The host's window and sound.</summary>
    public IOptionsScreen Host { get; set; } = NullOptionsScreen.Instance;

    /// <summary>The options window while it is open, or null (the far pointer 3FA9:0000, which the opener also stores in DS:11A4).</summary>
    public IWindowCanvas? Window { get; set; }

    /// <summary>Whether music was playing when the window opened (the word DS:9405, the host's status query answered by sub_455B4).</summary>
    // orig: DS:9405, written by sub_870F0 from sub_455B4
    public bool MusicWasPlaying { get; set; }

    /// <summary>The sound that was playing when the window opened (the byte DS:9404), set only when <see cref="MusicWasPlaying"/> is.</summary>
    // orig: DS:9404, written by sub_870F0 from the byte 3931:028C
    // UNCERTAIN: that the byte is the id of the playing sound is read from sub_87631, which hands it to the sound gate.
    public byte MusicSound { get; set; }

    /// <summary>
    /// Closes the window: with sound on and music playing when it opened, that sound is handed to the sound gate (and played when the gate lets it through); the
    /// window is taken away; the window pointer and the main-window pointer DS:11A4 are cleared.
    /// </summary>
    // orig: sub_87631 exe 0x7F911: if DS:1162 and DS:9405 are both nonzero, sub_29C5F(DS:9404) (SoundGate.Play); sub_6BC8F(3FA9:0000, 1) (IOptionsScreen.CloseWindow);
    // then 3FA9:0000 = DS:11A4 = 0
    // C: the sound gate tests DS:1162 again inside sub_29C5F; the pair of tests here and the gate's own are both kept.
    // DIVERGENCE: sub_6BC8F tests its window for null and does nothing for it; here the host is not called without a window.
    public void Close()
    {
        if (_music.Enabled && MusicWasPlaying && _gate.Play(MusicSound))
        {
            Host.PlayEffect(MusicSound);
        }
        if (Window is { } window)
        {
            Host.CloseWindow(window);
        }
        Window = null;
        _hud.Window = null;
    }
}
