using DarkSun.Core.World;

namespace DarkSun.Core.Frontend;

/// <summary>What the title window needs from the host: the window with its art and its controls, its closing, and the redraw-and-wait.</summary>
public interface ITitleHost
{
    /// <summary>Draws the title (WIND3000 with BMP 20028 and 20029) and returns its controls; with <paramref name="fresh"/> the screen was prepared first.</summary>
    // orig: sub_80388 exe 0x77E68 (flag)
    GuiControls OpenWindow(bool fresh);

    /// <summary>Takes the title window away; with <paramref name="toWorld"/> the screen is restored for the world.</summary>
    // orig: sub_804FC exe 0x77FDC (flag)
    void CloseWindow(bool toWorld);

    /// <summary>The redraw that also waits a moment (the flash's pace).</summary>
    // orig: sub_284FD(1) exe 0x1D6FD
    void Present();

    /// <summary>The refresh the callback ends with.</summary>
    // orig: sub_29325 exe 0x1D725
    void Refresh();
}

/// <summary>The default title host: nothing is drawn.</summary>
public sealed class NullTitleHost : ITitleHost
{
    /// <summary>The one instance.</summary>
    public static NullTitleHost Instance { get; } = new();

    /// <inheritdoc />
    public GuiControls OpenWindow(bool fresh) => new(
        new[] { 2048, 2049, 2050, 2051 }.Select(id => new GuiControlRecord(GuiControlTag.Button, id, 0, 0, 1, 1)));

    /// <inheritdoc />
    public void CloseWindow(bool toWorld)
    {
    }

    /// <inheritdoc />
    public void Present()
    {
    }

    /// <inheritdoc />
    public void Refresh()
    {
    }
}

/// <summary>
/// The title window and its four actions: Start (the preset party, into the world), Create (the statistics screen, then creation), Load (the load menu), Exit.
/// </summary>
// orig: callback sub_80180 exe 0x77C60, open sub_80388 exe 0x77E68, close sub_804FC exe 0x77FDC; matched C the unpublished byte-exact C reconstruction; tests: FrontTitleTests,
// FrontTitleReplayTests
public sealed class TitleScreen(GameWorld world)
{
    /// <summary>The sound the title asks for.</summary>
    private const int TitleMusic = 0x11;

    /// <summary>The Start button.</summary>
    public const int StartButton = 2048;

    /// <summary>The Create button.</summary>
    public const int CreateButton = 2049;

    /// <summary>The Load button.</summary>
    public const int LoadButton = 2050;

    /// <summary>The Exit button.</summary>
    public const int ExitButton = 2051;

    private const int FlashPasses = 3;

    /// <summary>The host's window.</summary>
    public ITitleHost Host { get; set; } = NullTitleHost.Instance;

    /// <summary>Opens the load selector (fsave's window) after the title has closed; null: nothing happens.</summary>
    // orig: sub_7CBF0 exe 0x74300
    public Action? LoadRequested { get; set; }

    /// <summary>Begins the new game's scene: the preset party in the start region; default: the world's own scene opening.</summary>
    // orig: sub_277F3(0) exe 0x1CBF3
    public Action StartRequested { get; set; } = () => world.Regions.OpenScene(false);

    /// <summary>Whether the title window is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>The title window's controls while it is open.</summary>
    public GuiControls? Controls { get; private set; }

    /// <summary>The main loop runs (DS:11DA); Exit clears it.</summary>
    // orig: DS:11DA, 1 from the start of the program; the title's Exit and the statistics callback's close clear it
    public bool Running { get => world.Screens.Dialog; set => world.Screens.Dialog = value; }

    /// <summary>Opens the title window.</summary>
    // orig: sub_80388 exe 0x77E68 (flag): with a flag the screen is prepared first (sub_2849C, the two sub_1DF23 / sub_1E7EB calls); the window comes up
    // with the music/palette calls; DS:039C = 0 (UNCERTAIN: a word of segment 377E whose meaning is not known)
    public void Open(int flag)
    {
        // orig: sub_80388 exe 0x77E68: sub_2A712(0x11) (the Music opcode's service, matched C the unpublished byte-exact C reconstruction) after the input mode and before the fill:
        // the title music, and the word DS:1671 it leaves at 17 (a later Music(17) returns without loading). DIVERGENCE: asked before the host draws the screen, not between its steps
        world.Music(TitleMusic);
        Controls = Host.OpenWindow(flag != 0);
        IsOpen = true;
    }

    /// <summary>Closes the title window; the flag-1 path restores the screen for the world, the other leaves it for the next screen.</summary>
    // orig: sub_804FC exe 0x77FDC (flag), then sub_29325 and the window freed (sub_6BC8F)
    public void Close(int flag)
    {
        Host.CloseWindow(flag == 1);
        Host.Refresh();
        IsOpen = false;
        Controls = null;
    }

    /// <summary>The window's callback: a control activation runs its action; a close request exits; anything else refreshes. The answer is 0.</summary>
    // orig: sub_80180 exe 0x77C60 (the twelve words by value; event word 0, control word 1): event 2 with 2048 / 8100 / 8101 Start, 2049 / 8102 / 8103 Create,
    // 2050 / 8104 / 8105 Load, 2051 / 8106 / 8107 Exit; event 1 exits; each action flashes its button (2048..2051) three times first
    public int Callback(GuiMessage message)
    {
        switch (message.Event)
        {
            case GuiEvent.Close:
                Exit();
                return 0;
            case GuiEvent.Control:
                switch (message.ControlId)
                {
                    case 2048 or 8100 or 8101:
                        Flash(StartButton);
                        Close(1);
                        StartRequested();
                        Host.Refresh();
                        break;
                    case 2049 or 8102 or 8103:
                        Flash(CreateButton);
                        Close(0);
                        world.Screens.OpenStatistics(0);
                        Host.Refresh();
                        break;
                    case 2050 or 8104 or 8105:
                        Flash(LoadButton);
                        Close(0);
                        LoadRequested?.Invoke();
                        Host.Refresh();
                        break;
                    case 2051 or 8106 or 8107:
                        Flash(ExitButton);
                        Exit();
                        break;
                    default:
                        Host.Refresh();
                        break;
                }
                return 0;
            default:
                Host.Refresh();
                return 0;
        }
    }

    private void Flash(int button)
    {
        if (Controls is { } controls)
        {
            GuiFlash.Press(controls, button, FlashPasses, Host.Present);
        }
    }

    private void Exit()
    {
        Close(1);
        Running = false;
    }
}
