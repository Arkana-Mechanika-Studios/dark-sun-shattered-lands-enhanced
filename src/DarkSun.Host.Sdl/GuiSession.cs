using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The GUI of one running game in the SDL host: the GUI stack over the game's RESOURCE.GFF (<see cref="GuiStack"/>: one 320 x 200 page, the window manager, the poll and dispatcher,
/// the input queue, the window opener), one VGA palette (<see cref="VgaDac"/>) shared by the stack and the screen, the SDL keyboard and mouse feeding the stack's input queue
/// (<see cref="SdlInput"/>), and the page presented after each display exchange (<see cref="SdlScreen"/>). The ported party screens open through <see cref="Stack"/>
/// (<c>GameWorld.PartyGui</c> is the stack's window manager and <see cref="Screens"/> the services their openers take).
/// </summary>
// orig: the start-up the original does once (the video mode, the palette registers, the keyboard and mouse drivers installed on the input queue, sub_3FD78) and the main loop's message
// poll and display exchange (gui_run sub_3595C: sub_35C75 then sub_35A17, whose exchange sub_3F3B7 shows the drawn page); the stack composes the GUI, this class is its SDL host
// DIVERGENCE: the session owns an SDL window of its own while the old windows (WorldWindow, ...) still draw theirs, until the screens move one by one; the title (StackTitle) and game over
// (StackGameOver) already run through it
internal sealed class GuiSession : IDisposable, IReplaySeam<Func<GuiMessage>>
{
    private const int StackWidth = GuiStack.ScreenWidth;
    private const int StackHeight = GuiStack.ScreenHeight;
    private const int BlinkRate = 24; // the highlight blink counts 24 ticks a second
    private const int RetracesPerSecond = 70;

    private readonly SdlDisplay _display;
    private readonly bool _ownsDisplay;
    private Palette? _shown;
    private int _shownVersion;

    /// <summary>The session over an SDL window it makes.</summary>
    /// <param name="folder">the game folder (RESOURCE.GFF is read)</param>
    /// <param name="visible">whether the window shows (a hidden window renders offscreen)</param>
    /// <param name="fatal">the fatal-error exit of the GUI</param>
    public GuiSession(string folder, bool visible, Action<int>? fatal = null)
        : this(GuiGameResources.Open(folder), new SdlDisplay(StackWidth, StackHeight, visible), true, fatal)
    {
    }

    /// <summary>The session over a window another part of the host owns.</summary>
    public GuiSession(GuiGameResources resources, SdlDisplay display, bool ownsDisplay = false, Action<int>? fatal = null)
    {
        _display = display;
        _ownsDisplay = ownsDisplay;
        Dac = new VgaDac();
        Stack = GuiStack.Create(resources, new GuiStackOptions(Dac: Dac, Fatal: fatal, Clock: () => (uint)(Environment.TickCount64 * BlinkRate / 1000)));
        Screen = new SdlScreen(display, Dac);
        Input = new SdlInput(Stack.Input, SdlInput.CurrentShift());
        // orig: sub_70F38 waits n vertical retraces of the 70 Hz mode; a hidden run does not wait
        // DIVERGENCE: the timer's ticks that fall into the wait are not made (the world stands still behind the GUI's pause)
        Stack.WaitRetraces = retraces =>
        {
            if (_display.IsVisible)
            {
                TickPacer.WaitUntil(System.Diagnostics.Stopwatch.GetTimestamp() + retraces * System.Diagnostics.Stopwatch.Frequency / RetracesPerSecond);
            }
        };
        // orig: the title's first gui_run reads the mouse driver's position (INT 33h function 3, sub_411AE exe 0x365AE) and puts the cursor under it; the original never sets the position itself (the
        // function 4 wrapper exe 0x36665 has no caller), so DOS shows the driver's own: the screen's centre after its reset, where the mouse hardware is not. The system's mouse is the host's driver
        // DIVERGENCE: the pointer starts at the system mouse when it is over the window (the centre otherwise: hidden windows, the mouse elsewhere)
        if (display.TryMousePicture(out var mouseX, out var mouseY))
        {
            Input.Place(mouseX, mouseY);
        }
    }

    /// <summary>The GUI stack.</summary>
    public GuiStack Stack { get; }

    /// <summary>
    /// The message a hidden session's modal waits (the message window, the popup menus) receive instead of Escape: a replay's recorded acknowledgement. Null: Escape.
    /// </summary>
    internal Func<GuiMessage>? HiddenModalAnswer { get; private set; }

    Func<GuiMessage>? IReplaySeam<Func<GuiMessage>>.Answer { get => HiddenModalAnswer; set => HiddenModalAnswer = value; }

    /// <summary>The VGA palette registers the stack writes and the screen reads.</summary>
    public VgaDac Dac { get; }

    /// <summary>The presenter of the stack's page.</summary>
    public SdlScreen Screen { get; }

    /// <summary>The SDL events as the original's driver records on the stack's input queue.</summary>
    public SdlInput Input { get; }

    /// <summary>The SDL window (for its title).</summary>
    public IntPtr Window => _display.Window;

    /// <summary>The display's SDL renderer (the trace asks it for vsync).</summary>
    internal IntPtr Renderer => _display.Renderer;

    /// <summary>Whether the display's present waits for the vertical blank (see <see cref="SdlDisplay.Vsync"/>).</summary>
    internal bool Vsync => _display.Vsync;

    /// <summary>The refresh rate SDL reports for the display, in Hz.</summary>
    internal int RefreshRate => _display.RefreshRate;

    /// <summary>
    /// Loads a palette into the VGA registers, as the palette code of the original writes the DAC; a palette already shown (and not overwritten since) is not written again.
    /// </summary>
    // The original's palette load (sub_1C28C, replaced.csv) writes the 256 DAC entries (PAL of the region, GPLDATA.GFF, for the world)
    public void UsePalette(Palette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);
        if (ReferenceEquals(_shown, palette) && _shownVersion == Dac.Version)
        {
            return;
        }
        for (var index = 0; index < Palette.Colors; index++)
        {
            Dac.Write(index, palette[index].Red, palette[index].Green, palette[index].Blue);
        }
        (_shown, _shownVersion) = (palette, Dac.Version);
    }

    /// <summary>Writes a palette to all 256 registers whether or not it is already shown, undoing the colour cycles' steps (the cycles' counters are not touched).</summary>
    // orig: sub_31ADB exe 0x26EDB: vga_write_palette_range 0x28894 at exe 0x26F8B, first 0, count 256 (recorded-session trace)
    public void ReloadPalette(Palette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);
        _shown = null;
        UsePalette(palette);
    }

    /// <summary>The colour-cycle tick on the palette registers: the cycled entries rotate, and the palette counts as still shown.</summary>
    // orig: sub_333FC writes the DAC directly; the palette shown stays the one that was loaded (the cycle's changes are not a palette load)
    public void StepCycles(PaletteCycles cycles)
    {
        ArgumentNullException.ThrowIfNull(cycles);
        var current = _shownVersion == Dac.Version;
        cycles.Tick(Dac);
        if (current)
        {
            _shownVersion = Dac.Version;
        }
    }

    /// <summary>Whether the window shows.</summary>
    public bool Visible => _display.IsVisible;

    /// <summary>The services the party screens' openers take (<see cref="GuiStack.Screens"/>).</summary>
    public ScreenOpenServices Screens => Stack.Screens;

    /// <summary>Connects a game's world to this session's GUI so the ported party screens can open (<c>GameWorld.PartyGui</c>).</summary>
    public void Attach(GameWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);
        world.PartyGui = Stack.Manager;
    }

    /// <summary>Takes the pending SDL events into the input queue.</summary>
    /// <returns>false when the player closed the window</returns>
    public bool Pump()
    {
        while (SDL_PollEvent(out var e))
        {
            if (e.Type == EventQuit)
            {
                return false;
            }
            if (ProblemReport.Take(e))
            {
                continue;
            }
            Input.Handle(e);
        }
        return true;
    }

    /// <summary>The times the page was shown (a sanity count for the replays).</summary>
    public int Presented { get; private set; }

    /// <summary>Shows the stack's page through the palette registers.</summary>
    public void Present()
    {
        Presented++;
        Screen.Present(Stack.Screen);
    }

    /// <summary>Polls and dispatches one message, then shows the page: one pass of the original's GUI loop.</summary>
    public int Step()
    {
        var answer = Stack.Step();
        Present();
        return answer;
    }

    /// <summary>The last presented screen as 0xAARRGGBB words.</summary>
    public uint[] Capture() => Screen.Argb;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_ownsDisplay)
        {
            _display.Dispose();
        }
    }
}
