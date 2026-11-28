using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// Opens the spell and psionic screen of a party member (window 0x2CEC of overlay 198): the scene is suspended, the window comes up with its handlers, the member's lists are made
/// valid, the kind of list the member shows is named on the screen's buttons and the portrait of the member is pressed.
/// </summary>
/// <param name="services">what the opener works through</param>
/// <param name="world">the world whose party and screen state it opens</param>
/// <param name="handles">the handlers the window is given</param>
/// <param name="validate">makes a member's screen state valid (4272:00D4, <see cref="SpellScreenTabs.Validate"/> by default)</param>
// orig: sub_8F535 exe 0x88015 (symbolic assembly read against the disassembly); the closer is SpellScreenWindow.Close (sub_8F9D3); tests: SpellScreenOpenerTests
public sealed class SpellScreenOpener(GameWorld world, ScreenOpenServices services, ScreenHandles handles, Action<int>? validate = null)
{
    // the last list control: the loop ends before it (a signed compare), unlike the effect screen's
    private const int LastListControl = ScreenIds.LastListControl;

    private const int PartyButton = HudCallbacks.PartyButton;
    private const int SpellsButton = ScreenButton.Spells;
    private const int ModeRow = PartyStripControls.ModeRow;
    private const int Shown = GuiButtonState.Enable;
    private const int Hidden = GuiButtonState.Disable;

    // the data segment: the names of the kinds of list (four far pointers), the names of the power groups, the two hints and the empty text
    private const int KindNames = 0x1240;
    private const int GroupNames = 0x30FA;
    private const int ToggleHint = 0x314F;
    private const int LevelHint = 0x3168;
    private const int DisciplineHint = 0x317B;
    private const int EmptyText = 0x3112;

    private const byte PsionicKind = SpellScreenState.PsionicPowers;
    private const int Members = SpellScreenState.Slots;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly ScreenOpenServices _services = services ?? throw new ArgumentNullException(nameof(services));
    private readonly ScreenHandles _handles = handles ?? throw new ArgumentNullException(nameof(handles));

    /// <summary>The GUI window of the screen, or null while there is none.</summary>
    // orig: the far pointer 40BC:0000 (the same window as DS:11A4 while the screen is up)
    public GuiOpenWindow? GuiWindow { get; private set; }

    /// <summary>The window was closed: its pointer is cleared, so the next opening makes a window again.</summary>
    // orig: the closer sub_8F7A3 (spell_close exe 0x884B3) closes the window with sub_6BC8F and clears the window pointer cell (DS:40BC:0000)
    public void Forget() => GuiWindow = null;

    private PartsData Data => _world.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    /// <summary>
    /// Opens the screen for a party slot. With a party mode word, the old portrait is released and the active actor is the member shown. The member becomes the selected actor and
    /// the active records; the scene is suspended; the window is made (or only given the message callback again); the frame set is loaded; the handlers and the buttons' user
    /// fields are set; every member's lists are made valid; the member's kind of list names the buttons and sets the hints; the portrait is pressed and the window shown.
    /// </summary>
    /// <param name="slot">the party slot (0..3); replaced by the active actor while a party mode word is set</param>
    // orig: sub_8F535 exe 0x88015 (a0 the character record far pointer, a4 the combat record far, a8 the slot): a nonzero DS:09039C releases the portrait 0x2C24 + the slot of 40BC:0000
    // (state 5, when it is set) and takes DS:4979 as the slot, with its two records; DS:119C / 11A0, 3931:025B, DS:1A59 = 0, sub_27B2A, sub_29325, the hold counter, DS:326E (dead),
    // sub_70E80 (backdrop), the input mode 4; with 40BC:0000 clear sub_6BCD2 (0x2CEC, 0, 9, the message callback 4319:003E) into 40BC:0000 and DS:11A4, else sub_36BA7 (a nonzero
    // answer: the fatal exit 0x3142); sub_7BD24(8) into 3931:002F; the draw hook (replaced); DS:4C2B = 3; sub_36BD7 (4319:0052); sub_36C07 (4272:00A2); the strip, the stat buttons and
    // the screen buttons get the help line's handle (sub_3B1F6); the list controls 0x2BCD..0x2BEE the callback 4319:0043 and the mask 0x66 (sub_6BD48); 4272:00D4 (SpellScreenTabs.Validate)
    // for the four members; a wizard level above 0 draws the group picture (sub_90E79); DS:4ADE = 1 when the priest and the wizard levels are both set; DS:4AEC is the level of the kind
    // 1 or 2; a kind of list: the name of the kind (DS:1240) in 0x2C37, both labels in state 0, the toggle hint DS:314F as the first power help, and for a spell kind the level label
    // (4272:00BB, HudText.DrawLevel) and the hint DS:3168, for the psionic kind the group's name (DS:30FA) in 0x2C38 and the hint DS:317B; no kind: DS:9CE0 = 0, both labels empty
    // (DS:3112) and in state 1, the hints cleared; the states 4 of 0x2C29, 0x2C24 + the slot and 0x2C2D + the cell 3781:489D64, 1 of 0x2C2C unless the scene mode is 2; sub_364D8; the
    // help line as the idle callback; DS:9CDC = 0; DS:4AF7 = 0; sub_284FD(1); the cursor 0x11771; sub_284BD(1)
    // C: the levels, the kind and the group are signed bytes (cbw); the list control loop ends before 0x2BEF
    // DIVERGENCE: the records are the slot's (CharacterScreens.ActiveActor stands for DS:119C / 11A0); a slot outside 0..3 is taken as 0 where the original reads the bytes after the
    // arrays; DS:4C2B and the dead store to DS:326E are not modelled; the draw hook swap, the hold counter and the release are the host's (replaced.csv)
    public void Open(short slot)
    {
        var world = _world;
        var state = world.SpellScreenState;
        if (_services.PartyMode() != 0)
        {
            if (world.ScreenWindow.Controls is not null && GuiWindow is { } old)
            {
                old.Controls.SetState(ScreenOpening.FirstPortrait + slot, GuiButtonState.Release);
            }
            slot = world.Engine.Input.CursorSource;
        }
        world.Inventory.State.SelectedActor = slot;
        world.Screens.ActiveActor = slot;
        world.Screens.PortraitClickRunning = false;
        world.SuspendScene();
        _services.Input.FlushInput();
        _services.DrawBackdrop();
        _services.SetInputMode(ScreenOpening.InputMode);
        if (GuiWindow is null)
        {
            GuiWindow = _services.OpenWindow(ScreenOpening.Template, ScreenOpening.WindowX, ScreenOpening.WindowY, _handles.Message);
            if (GuiWindow is null)
            {
                return;
            }
            world.SpellWindow.Window = _services.Canvas(GuiWindow);
            world.HudText.Window = world.SpellWindow.Window;
            world.SpellWindow.Dispatcher = _services.Dispatcher;
            world.ScreenWindow.Controls = GuiWindow.Controls;
            (world.ScreenWindow.Left, world.ScreenWindow.Top) = (GuiWindow.X, GuiWindow.Y);
        }
        else if (GuiWindowCallbacks.SetMessageCallback(GuiWindow, _handles.Message) != 0)
        {
            ScreenOpening.Fatal(_services, FatalNoWindow);
        }
        var window = GuiWindow;
        world.ScreenWindow.Frames = _services.LoadPieces(ScreenOpening.FrameSet);
        GuiWindowCallbacks.SetAfterControlsCallback(window, _handles.AfterControls);
        GuiWindowCallbacks.SetBeforeControlsCallback(window, _handles.BeforeControls);
        ScreenOpening.HelpControls(window.Controls, world);
        for (var control = ScreenOpening.ListFirst; control < LastListControl; control++)
        {
            GuiControls.SetControlData(window.Controls, control, _handles.ListButton, ScreenOpening.ListMask);
        }
        var check = validate ?? new SpellScreenTabs(world).Validate;
        for (var member = 0; member < Members; member++)
        {
            check(member);
        }
        var at = (ushort)slot < Members ? slot : 0;
        if ((sbyte)state.WizardLevel[at] > 0)
        {
            world.SpellScreenView.DrawGroupPicture();
        }
        if (state.PriestLevel[at] != 0 && state.WizardLevel[at] != 0)
        {
            state.BothKinds = 1;
        }
        var kind = (sbyte)state.Kind[at];
        if (kind == SpellScreenState.PriestSpells)
        {
            world.HudText.LevelOrPicks = (sbyte)state.PriestLevel[at];
        }
        else if (kind == SpellScreenState.WizardSpells)
        {
            world.HudText.LevelOrPicks = (sbyte)state.WizardLevel[at];
        }
        if (kind != 0)
        {
            ScreenOpening.Label(_services, window, ScreenOpening.HeaderLabelA, Data.Text(Data.Word((ushort)(KindNames + (kind << 2)))));
            ScreenOpening.State(window, ScreenOpening.HeaderLabelA, Shown);
            ScreenOpening.State(window, ScreenOpening.HeaderLabelB, Shown);
            world.HudHelp.FirstPowerHelp = Data.Text(ToggleHint);
            if (kind != PsionicKind)
            {
                world.HudText.DrawLevel();
                world.HudHelp.SecondPowerHelp = Data.Text(LevelHint);
            }
            else
            {
                ScreenOpening.Label(_services, window, ScreenOpening.HeaderLabelB, Data.Text(Data.Word((ushort)(GroupNames + ((sbyte)state.PowerGroup[at] << 2)))));
                world.HudHelp.SecondPowerHelp = Data.Text(DisciplineHint);
            }
        }
        else
        {
            state.Listed = 0;
            ScreenOpening.Label(_services, window, ScreenOpening.HeaderLabelA, Data.Text(EmptyText));
            ScreenOpening.Label(_services, window, ScreenOpening.HeaderLabelB, Data.Text(EmptyText));
            ScreenOpening.State(window, ScreenOpening.HeaderLabelA, Hidden);
            ScreenOpening.State(window, ScreenOpening.HeaderLabelB, Hidden);
            world.HudHelp.FirstPowerHelp = null;
            world.HudHelp.SecondPowerHelp = null;
        }
        ScreenOpening.State(window, SpellsButton, GuiButtonState.Press);
        ScreenOpening.State(window, ScreenOpening.FirstPortrait + slot, GuiButtonState.Press);
        ScreenOpening.State(window, ModeRow + _services.ModeButton(), GuiButtonState.Press);
        if (world.SceneMode != ScreenOpening.SceneSuspended)
        {
            ScreenOpening.State(window, PartyButton, Hidden);
        }
        _services.Gui.ShowWindow(window);
        _services.Dispatcher.SetIdleCallback(ScreenOpening.Help(world));
        world.SpellWindow.GroupPictureArmed = false;
        world.Inventory.State.PortraitTarget = 0;
        _services.Display.Present();
        _services.SelectCursor(ScreenOpening.DefaultCursor, 1);
    }

    // the message of the fatal exit when the existing window refuses its callback
    private const int FatalNoWindow = 0x3142;
}
