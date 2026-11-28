using DarkSun.Core.Frontend;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// Opens the effect screen of a party member (window 0x2CEC of overlay 187): the scene is suspended, the window comes up with its handlers, the portrait of the member is
/// pressed and the name written in the header.
/// </summary>
/// <param name="screen">the effect screen whose window and member this sets</param>
/// <param name="services">what the opener works through</param>
/// <param name="handles">the handlers the window is given</param>
// orig: sub_866C7 exe 0x7E8A7 (symbolic assembly read against the disassembly); the closer is EffectScreen.Close (sub_8698A); tests: EffectScreenOpenerTests
public sealed class EffectScreenOpener(EffectScreen screen, ScreenOpenServices services, ScreenHandles handles)
{
    // the last list control (a signed compare ends the loop after it)
    private const int LastListControl = ScreenIds.LastListControl;

    // the buttons the opener sets: the party and spells buttons it hides unless the scene is suspended, the effects button (0x2C2A) it presses next to the member's portrait, and the row the mode button is counted in
    private const int PartyButton = HudCallbacks.PartyButton;
    private const int SpellsButton = ScreenButton.Spells;
    private const int EffectsButton = HudCallbacks.BarEffectsButton;
    private const int ModeRow = PartyStripControls.ModeRow;


    private readonly EffectScreen _screen = screen ?? throw new ArgumentNullException(nameof(screen));
    private readonly ScreenOpenServices _services = services ?? throw new ArgumentNullException(nameof(services));
    private readonly ScreenHandles _handles = handles ?? throw new ArgumentNullException(nameof(handles));

    /// <summary>The GUI window of the screen, or null while there is none.</summary>
    // orig: the far pointer DS:1FE8 (the same window as DS:11A4 while the screen is up)
    public GuiOpenWindow? GuiWindow { get; private set; }

    /// <summary>The window was closed: its pointer is cleared, so the next opening makes a window again.</summary>
    public void Forget() => GuiWindow = null;

    /// <summary>
    /// Opens the screen for a party slot. The member becomes the selected actor and the active records; the scene is suspended; the window is made (or, when the screen is
    /// already up, only given the message callback again); the frame set is loaded; the handlers are set; the list buttons, the strip, the stat buttons and the screen buttons
    /// get their user fields; the screen buttons and the level labels are put in their states, the member's name is the header, the window is shown and the help line becomes the
    /// idle callback.
    /// </summary>
    /// <param name="slot">the party slot (0..3)</param>
    // orig: sub_866C7 exe 0x7E8A7 (a0 the character record far pointer, a4 the combat record far, a8 the slot): DS:119C / DS:11A0 the records, 3931:025B = the slot, DS:1A59 = 0,
    // sub_27B2A, the hold counter, DS:326E = 0x2F (the text colour, ScreenTextColor), sub_70E80 (the backdrop picture 0x4E3C at (0x2F, 0)), the input mode 4; with
    // DS:1FE8 clear: sub_6BCD2 (0x2CEC, 0, 9, the message callback 42D6:002F) into DS:1FE8 and DS:11A4, else sub_36BA7 (a nonzero answer: the fatal exit 0x2321); sub_7BD24(8) into
    // 3931:002F; sub_79C49 (the draw hook, replaced); DS:4C2B = 5; sub_36BD7 (42D6:0043) and sub_36C07 (4272:00A2); the list controls 0x2BCD..0x2BEF get the button callback
    // 42D6:0034 and the mask 0x66 (sub_6BD48); the strip 0x2BC0, the stat buttons 0x2BFD..0x2C02 and the screen buttons (0x27E5, or 0x27E6 unless the scene mode is 2) .. 0x27EB
    // get the help line's handle (sub_3B1F6); unless the scene mode is 2 the controls 0x2C2C and 0x2C29 are set to state 1; sub_79238 writes the member's name in 0x2C36; the
    // states 4 of 0x2C2A, 0x2C24 + the slot and 0x2C2D + the cell 3781:489D64; the states 1 and the empty text DS:1FF0 for 0x2C37 and 0x2C38; sub_364D8; the help line as the idle
    // callback; DS:3CD4 = 1; sub_284FD(1); the cursor 0x11771 (sub_6C103); sub_284BD(1)
    // C: the loop over the list controls ends after 0x2BEF (a signed compare); the party slot is the 16-bit word the original stores
    // DIVERGENCE: the records are the party slot's (the original keeps their far pointers in DS:119C / 11A0, which CharacterScreens.ActiveActor stands for); DS:4C2B is not
    // modelled, and DS:326E is set once the window is there (the kit's text colour); the draw hook swap sub_79C49, the hold counter and the release sub_284BD are the host's (replaced.csv). A window that cannot be made ends
    // the call at the fatal exit of the opener (WindowOpener.Open), which the host may let return
    // orig: the colour word sub_866C7 stores in DS:326E
    private const int ScreenTextColor = 0x2F;

    public void Open(short slot)
    {
        var world = _screen.World;
        world.Inventory.State.SelectedActor = slot;
        world.Screens.ActiveActor = slot;
        world.Screens.PortraitClickRunning = false;
        world.SuspendScene();
        _services.DrawBackdrop();
        _services.SetInputMode(ScreenOpening.InputMode);
        if (GuiWindow is null)
        {
            GuiWindow = _services.OpenWindow(ScreenOpening.Template, ScreenOpening.WindowX, ScreenOpening.WindowY, _handles.Message);
            if (GuiWindow is null)
            {
                return;
            }
            _screen.Window = _services.Canvas(GuiWindow);
            world.HudText.Window = _screen.Window;
            world.ScreenWindow.Controls = GuiWindow.Controls;
            (world.ScreenWindow.Left, world.ScreenWindow.Top) = (GuiWindow.X, GuiWindow.Y);
        }
        else if (GuiWindowCallbacks.SetMessageCallback(GuiWindow, _handles.Message) != 0)
        {
            ScreenOpening.Fatal(_services, ScreenOpening.FatalOpenFailed);
        }
        var window = GuiWindow;
        // DS:326E = 0x2F: the text colour the panel leaves to the selected member (PartyPanel); the screen witness of
        // oracle/contracts/sweeps/screens/cr16-screen-statistics-key-e-x4 shows the selected member's lines in it after the statistics screen's close set 0x34
        _screen.Window?.SetTextColor(ScreenTextColor);
        world.ScreenWindow.Frames = _services.LoadPieces(ScreenOpening.FrameSet);
        GuiWindowCallbacks.SetAfterControlsCallback(window, _handles.AfterControls);
        GuiWindowCallbacks.SetBeforeControlsCallback(window, _handles.BeforeControls);
        for (var control = ScreenOpening.ListFirst; control <= LastListControl; control++)
        {
            GuiControls.SetControlData(window.Controls, control, _handles.ListButton, ScreenOpening.ListMask);
        }
        ScreenOpening.HelpControls(window.Controls, world);
        if (world.SceneMode != ScreenOpening.SceneSuspended)
        {
            ScreenOpening.State(window, PartyButton, ScreenOpening.HiddenState);
            ScreenOpening.State(window, SpellsButton, ScreenOpening.HiddenState);
        }
        world.HudText.DrawHeader(_screen.Window!, ScreenOpening.HeaderControl, Name(world, slot));
        ScreenOpening.State(window, EffectsButton, ScreenOpening.PressedButton);
        ScreenOpening.State(window, ScreenOpening.FirstPortrait + slot, ScreenOpening.PressedButton);
        ScreenOpening.State(window, ModeRow + _services.ModeButton(), ScreenOpening.PressedButton);
        ScreenOpening.State(window, ScreenOpening.HeaderLabelA, ScreenOpening.HiddenState);
        ScreenOpening.State(window, ScreenOpening.HeaderLabelB, ScreenOpening.HiddenState);
        ScreenOpening.Label(_services, window, ScreenOpening.HeaderLabelA, string.Empty);
        ScreenOpening.Label(_services, window, ScreenOpening.HeaderLabelB, string.Empty);
        _services.Gui.ShowWindow(window);
        _services.Dispatcher.SetIdleCallback(ScreenOpening.Help(world));
        _services.EnableDisplay();
        _services.Display.Present();
        _services.SelectCursor(ScreenOpening.DefaultCursor, 1);
    }

    // the member's name: the combat record's text at +0x28
    private static string Name(GameWorld world, short slot)
    {
        var name = world.CombatRecords.Combatant(slot).Slice(CombatRecords.NameOffset, CombatRecords.NameFieldLength);
        var end = name.IndexOf((byte)0);
        return System.Text.Encoding.Latin1.GetString(end < 0 ? name : name[..end]);
    }
}
