using DarkSun.Core.Audio;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Presentation.Gui.Inventory;

namespace DarkSun.Presentation.Gui.Interface.Screens;

/// <summary>
/// The options window on the GUI stack (window 0x4074 at (0x37, 0x2A)): the Core's opener, pages, help line and message callback composed over the stack's window opener, the interface pictures
/// and the sound engine, with the window's own lifetime (<see cref="OptionsWindow"/>) closing it through the window manager.
/// </summary>
/// <param name="stack">the GUI stack the window is on</param>
/// <param name="world">the world whose scene the window suspends and whose difficulty and animations it changes</param>
/// <param name="services">the party screens' opener services (the interface's: its cursor selection ends the display hold)</param>
/// <param name="audio">the audio toggles and volumes the window changes</param>
/// <param name="sound">the sound engine whose tracks the volume arrows play</param>
/// <param name="hud">the interface's common callbacks, which take the keys the window does not (read when the window's message arrives, so the interface can make them after this)</param>
/// <param name="openCommandBar">opens the command bar (the COMMANDS button)</param>
// orig: the options window of the command bar and the P key: the opener sub_870F0 (OptionsOpener), the message callback sub_871DF (OptionsMessage), the controls
// page sub_876FD exe 0x7F9DD, the credits page sub_87960 / sub_87A94 (OptionsPages), the help line sub_877F8 exe 0x7FAD8 (OptionsHelp) and the closer sub_87631 exe 0x7F911 (OptionsWindow.Close);
// the draw hook of the window is sub_7BE47 exe 0x73157 (PieceBitmaps.DrawWindowFrame); tests: GuiOptionsScreenTests
// DIVERGENCE: the playing-music queries sub_455B4 / sub_45DD5 (replaced.csv: host audio status) answer from the sound engine's device (digital status 2 is playing) and the active sequence's volume now; the
// window and the sound effect of the closer are the stack's window manager and the sound engine
public sealed class GuiOptionsScreen
{
    private const int PlayingStatus = 2;
    private const byte NoVolume = 0xFF;

    private readonly GuiStack _stack;
    private readonly GameWorld _world;
    private readonly SoundEngine _sound;
    private readonly OptionsWindow _window;
    private readonly OptionsOpener _opener;
    private readonly OptionsPages _pages;
    private readonly OptionsMessage _message;
    private readonly OptionsHelp _help;

    /// <summary>The options window over a stack, a world and the interface's services.</summary>
    public GuiOptionsScreen(GuiStack stack, GameWorld world, ScreenOpenServices services, AudioSettings audio, SoundEngine sound, Func<IHudCallbacks> hud, Action openCommandBar)
    {
        _stack = stack ?? throw new ArgumentNullException(nameof(stack));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _sound = sound ?? throw new ArgumentNullException(nameof(sound));
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentNullException.ThrowIfNull(hud);
        var kit = stack.Inventory;
        var music = world.Engine.Music;
        var sliders = new SliderBar(kit.Resources, kit.Bars);
        _window = new OptionsWindow(world.HudText, music, new SoundGate(music)) { Host = new Host(this) };
        _pages = new OptionsPages(_window, world.HudText, audio, sliders, kit.Pieces);
        _help = new OptionsHelp(world.HudText);
        _message = new OptionsMessage(world, _window, _pages, audio, music, sound, sliders,
            new OptionsMessageServices(new LazyHud(hud), () => stack.Manager.RefreshDisplay(), openCommandBar, () => stack.Display.Present(), () => stack.Input.FlushInput(),
                (track, volume) => sound.PlayTrack(track, volume)));
        kit.Handles.Register(OptionsPages.HoverCallback, message => _help.Hover(Words(message)));
        kit.Handles.Register(OptionsPages.KeyCallback, message => _pages.Key(Words(message)));
        _opener = new OptionsOpener(world, _window, music, audio, sound, services,
            new ScreenHandles(_message.Message, shown => _pages.Redraw(kit.Canvas(shown)), shown => kit.Pieces.DrawWindowFrame(shown.X, shown.Y), OptionsPages.HoverCallback),
            () => sound.Device.DigitalStatus() == PlayingStatus, () => music.Enabled && sound.Device.DigitalStatus() == PlayingStatus ? PlayingVolume(sound) : NoVolume);
    }

    // orig: sub_45DD5 exe 0x3B1D5: for the active sequence (DS:3D71) the AIL's relative volume now (sub_4475C, AIL id 0xAF), a fade-in part-way: the published stage
    // oracle/contracts/playthrough/cr14-stage01-bout1 opens the options right after the load, while the region music fades in, and reads 48; a device that does not
    // know the volume answers the stored music volume
    private static byte PlayingVolume(SoundEngine sound) =>
        sound.Device.SequenceVolume(sound.ActiveSequence) is var volume and >= 0 ? (byte)volume : sound.MusicVolume;

    /// <summary>The window as a GUI window while it is open, or null.</summary>
    public GuiOpenWindow? GuiWindow => _window.Window is GuiWindowCanvas canvas ? canvas.Window : null;

    /// <summary>The window's lifetime and pages.</summary>
    public OptionsWindow Window => _window;

    /// <summary>The window's pages.</summary>
    public OptionsPages Pages => _pages;

    /// <summary>The window's message callback.</summary>
    public OptionsMessage Message => _message;

    /// <summary>Opens the window over the scene (the scene is suspended until the window's EXIT button resumes it).</summary>
    // orig: sub_870F0
    public void Open() => _opener.Open();

    private static short[] Words(GuiMessage message) => [.. message.ToArray().Select(word => (short)word)];

    // the closer and the effect of the window's lifetime, and the redraw callback slot, over the stack
    private sealed class Host(GuiOptionsScreen screen) : IOptionsScreen
    {
        // orig: sub_6BC8F (window, 1)
        public void CloseWindow(IWindowCanvas window)
        {
            if (window is GuiWindowCanvas canvas)
            {
                screen._stack.Manager.CloseWindow(canvas.Window);
            }
        }

        // orig: sub_41C11 (SoundEngine.Play) with SoundGate.TriggerArgument = the default volume and pan
        public void PlayEffect(byte sound) => screen._sound.Play(sound, SoundEngine.DefaultVolume, SoundEngine.DefaultPan);

        // orig: sub_36BD7 (window, callback)
        public void SetRedrawCallback(IWindowCanvas window, Func<IWindowCanvas?, int>? callback)
        {
            if (window is not GuiWindowCanvas canvas)
            {
                return;
            }
            var kit = screen._stack.Inventory;
            GuiWindowCallbacks.SetAfterControlsCallback(canvas.Window, callback is null ? null : shown => callback(kit.Canvas(shown)));
        }
    }

    // the interface's callbacks are made after the screens, so the window asks for them when a message arrives
    private sealed class LazyHud(Func<IHudCallbacks> hud) : IHudCallbacks
    {
        public int Main(GuiMessage message, Action? close) => hud().Main(message, close);

        public int Portrait(GuiMessage message, Action? close) => hud().Portrait(message, close);

        public int Strip(GuiMessage message, Action? close) => hud().Strip(message, close);
    }
}
