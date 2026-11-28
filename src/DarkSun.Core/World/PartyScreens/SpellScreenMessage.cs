using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The message callback of the party's spell and psionic screen (overlay 198): a click on a portrait selects the member whose lists are shown (or casts the power that waits for a
/// target on the member), the two header buttons step through the kinds of list, the levels and the power groups, and everything else goes to the interface's common callbacks.
/// </summary>
/// <param name="world">the world whose party and screen state it works on</param>
/// <param name="services">what the screen works through</param>
/// <param name="active">the window that is active (the pointer DS:11A4), or null</param>
/// <param name="hud">the interface's common callbacks</param>
/// <param name="validate">makes a member's screen state valid (4272:00D4, <see cref="SpellScreenTabs.Validate"/> by default)</param>
// orig: overlay 198: sub_8FAB2 exe 0x88592 (symbolic assembly read against the disassembly; the jump table at overlay offset 0x10E7 read from the executable); the closer is
// SpellScreenWindow.Close (sub_8F9D3); tests: SpellScreenMessageTests
public sealed class SpellScreenMessage(GameWorld world, ScreenOpenServices services, Func<GuiOpenWindow?> active, IHudCallbacks hud, Action<int>? validate = null)
{
    /// <summary>The controls: the first portrait, the screen button that does nothing here, the two header buttons and the control of the map view that starts a waiting power.</summary>
    public const int FirstPortrait = ScreenOpening.FirstPortrait;
    public const int PowersButton = ScreenButton.Spells;
    public const int KindButton = ScreenOpening.HeaderLabelA;
    public const int LevelButton = ScreenOpening.HeaderLabelB;
    public const int PlayfieldControl = 0x2844;

    /// <summary>The keys the screen leaves alone (lower case): U and C.</summary>
    public const int KeyU = 0x75;
    public const int KeyC = 0x63;

    /// <summary>The modifier word (message word 9) below which a click is a plain one, with no key held.</summary>
    public const int PlainClickBelow = 8;

    private const int LastHandled = 0x14;
    private const int Shown = GuiButtonState.Enable;
    private const int Hidden = GuiButtonState.Disable;
    private const int ModifierWord = 9;
    private const byte NoGroup = CastGroups.NoGroup;

    // the data segment: the names of the kinds of list (four far pointers), the names of the power groups, the two hints, the empty text and the notice of the combat
    private const int KindNames = 0x1240;
    private const int GroupNames = 0x30FA;
    private const int ToggleHint = 0x314F;
    private const int LevelHint = 0x3168;
    private const int DisciplineHint = 0x317B;
    private const int EmptyText = 0x3112;
    private const int CombatNotice = 0x3195;

    // the icons a waiting power is cast with: by the descriptor ranges of the executable's tables
    private const int SpellIcons = ScreenIds.SpellIconBase;
    private const int SpellEnd = 0x8A;
    private const int PsionicIcons = ScreenIds.PsionicIconBase;
    private const int PsionicEnd = 0xAC;
    private const int OtherIcon = 0x1779;
    private const int CastEnd = 0xC4;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly ScreenOpenServices _services = services ?? throw new ArgumentNullException(nameof(services));
    private readonly Func<GuiOpenWindow?> _active = active ?? throw new ArgumentNullException(nameof(active));
    private readonly IHudCallbacks _hud = hud ?? throw new ArgumentNullException(nameof(hud));
    private readonly Action<int> _validate = validate ?? new SpellScreenTabs(world).Validate;
    private readonly CastGroups _groups = new(world);

    private SpellScreenState State => _world.SpellScreenState;

    private short Selected => _world.Inventory.State.SelectedActor;

    private PartsData Data => _world.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    private GuiOpenWindow Window => _active() ?? throw new InvalidOperationException("The active window is not set (DS:11A4 is null).");

    private void Close() => _world.SpellWindow.Close();

    /// <summary>
    /// The window's message callback. A close request closes the screen, ends the dialog loop and answers -1. A key goes to the interface's main callback, except U and C. A control
    /// message goes by its control: a portrait selects the member (in combat only a notice is given) or, while a power waits for a target, casts the power on the member; the screen
    /// buttons' own control does nothing; the first header button steps to the next kind of list and the second to the next level or power group (the plain click up, any other down);
    /// every other control goes to the party strip's callback, and a click on the map view while a power waits for its target starts the targeting. Every path but the close request
    /// ends with the input flushed and the answer 0.
    /// </summary>
    /// <param name="message">the GUI message: the event in word 0, the control in word 1, the BIOS key in word 6 and the modifier in word 9</param>
    /// <returns>-1 for a close request, else 0</returns>
    // orig: sub_8FAB2 exe 0x88592 (a0 the 24-byte message); the pending-target word DS:4AF7 is read once at the start ([bp - 2]); event 1: sub_8F9D3 (Close), DS:11DA = 0, answer
    // 0xFFFF; event 6: the key or 0x20 and 0xFF is 0x75 or 0x63 (ends), else 4272:0020 with the closer 4319:0025; event 2: the control less 0x2C24 (unsigned) above 0x14 or one of
    // the controls 0x2C28 and 0x2C2A..0x2C36 go to the strip callback 4272:0043 and then the targeting; 0x2C24..0x2C27 are the portraits, 0x2C29 ends, 0x2C37 and 0x2C38 the header
    // buttons; the end is sub_29325 and the answer 0
    // C: the levels are signed bytes (the compares with 0 are signed), the level passed to sub_89184 is a byte and its answer is compared as a byte
    // DIVERGENCE: the hold counter (ds_clear_pair_and_increment_0bb8, replaced.csv: the host's present) is not kept; sub_29325 (exe 0x1E725) flushes the keyboard queue (sub_3FCAD)
    // UNCERTAIN: that 4319:0025 is the screen's closer sub_8F9D3 (read from the stub table of the overlay)
    public int Message(GuiMessage message)
    {
        var pending = _world.Inventory.State.PortraitTarget;
        switch (message.Event)
        {
            case GuiEvent.Close:
                Close();
                _world.Screens.ModalLoopRunning = false;
                return -1;
            case GuiEvent.Key:
                var key = (message.KeyWord | 0x20) & 0xFF;
                if (key != KeyU && key != KeyC)
                {
                    _hud.Main(message, Close);
                }
                break;
            case GuiEvent.Control:
                Control(message, pending);
                break;
        }
        _services.Input.FlushInput();
        return 0;
    }

    private void Control(GuiMessage message, short pending)
    {
        var control = message.ControlId;
        if ((ushort)(control - FirstPortrait) <= LastHandled)
        {
            if (control - FirstPortrait < PartyRoster.Size)
            {
                Portrait(message, pending);
                return;
            }
            switch (control)
            {
                case PowersButton:
                    return;
                case KindButton:
                    ChangeKind(message);
                    return;
                case LevelButton:
                    ChangeLevel(message);
                    return;
            }
        }
        Strip(message, pending);
    }

    // the strip's callback; a click on the map view while a power waits for its target begins the targeting of that power
    private void Strip(GuiMessage message, short pending)
    {
        _hud.Strip(message, Close);
        if (pending == 0 || message.ControlId != PlayfieldControl)
        {
            return;
        }
        var power = (ushort)_world.Inventory.State.PendingDescriptor;
        var icon = power < SpellEnd ? power + SpellIcons : power < PsionicEnd ? power + PsionicIcons : OtherIcon;
        if (power >= CastEnd)
        {
            return;
        }
        var actor = (sbyte)_world.ItemUse.ActiveActor;
        _world.Targeting.Begin(actor, (ushort)icon, power, 0, (byte)new PowerEffects(_world).CasterLevel(actor, power));
    }

    // a click on a portrait
    private void Portrait(GuiMessage message, short pending)
    {
        if (pending != 0 && message[ModifierWord] < PlainClickBelow)
        {
            CastOnMember(message.ControlId - FirstPortrait);
            return;
        }
        if (_world.Registers.Mode != 0)
        {
            _world.Notice(Data.Text(CombatNotice));
            return;
        }
        _world.Screens.RememberedScreen[Selected & 3] = RememberedScreenKind.Spells;
        _hud.Portrait(message, Close);
        if (_world.ScreenWindow.Controls is null)
        {
            return;
        }
        Show(Selected);
    }

    // the power that waits for a target is cast on the member whose portrait was clicked
    private void CastOnMember(int member)
    {
        var state = _world.Inventory.State;
        state.PortraitTarget = 0;
        _services.SelectCursor(ScreenOpening.DefaultCursor, 1);
        var actor = state.SelectedActor;
        var power = state.PendingDescriptor;
        var level = (byte)new PowerEffects(_world).CasterLevel(actor, power);
        _world.Powers.Cast(new CastRequest(actor, member, power, level, 0, 0, 0, 0, new RepeatCounter(), 0, 0));
        _world.ItemUse.Finalize(1);
        var input = _world.Engine.Input;
        if (input.ControlMode == 5)
        {
            input.ControlMode = 1;
        }
        if (input.UpdateMode == 5)
        {
            input.UpdateMode = 1;
        }
        _services.Gui.ShowWindow(Window);
        _services.Display.Present();
        if (_world.Registers.Mode == 0)
        {
            return;
        }
        _world.CombatState.GrantActions(input.CursorSource, 0);
        Close();
        _world.ResumeScene();
        _services.Gui.RefreshDisplay();
        _services.Display.Present();
    }

    // the member's lists are made valid again, the kind of list is named on the header buttons and the hints follow it, and the group picture is drawn
    private void Show(int member)
    {
        var state = State;
        var window = Window;
        _validate(member);
        if (state.PriestLevel[member] != 0 && state.WizardLevel[member] != 0)
        {
            state.BothKinds = 1;
        }
        var kind = (sbyte)state.Kind[member];
        if (kind == SpellScreenState.PriestSpells)
        {
            _world.HudText.LevelOrPicks = (sbyte)state.PriestLevel[member];
        }
        else if (kind == SpellScreenState.WizardSpells)
        {
            _world.HudText.LevelOrPicks = (sbyte)state.WizardLevel[member];
        }
        if ((sbyte)state.Kind[member] != 0)
        {
            ScreenOpening.Label(_services, window, KindButton, KindName(state.Kind[member]));
            ScreenOpening.State(window, KindButton, Shown);
            ScreenOpening.State(window, LevelButton, Shown);
            _world.HudHelp.FirstPowerHelp = Data.Text(ToggleHint);
            if (state.Kind[member] != SpellScreenState.PsionicPowers)
            {
                _world.HudText.DrawLevel();
                _world.HudHelp.SecondPowerHelp = Data.Text(LevelHint);
            }
            else
            {
                ScreenOpening.Label(_services, window, LevelButton, GroupName(state.PowerGroup[member]));
                _world.HudHelp.SecondPowerHelp = Data.Text(DisciplineHint);
            }
        }
        else
        {
            state.Listed = 0;
            ScreenOpening.Label(_services, window, KindButton, Data.Text(EmptyText));
            ScreenOpening.Label(_services, window, LevelButton, Data.Text(EmptyText));
            ScreenOpening.State(window, KindButton, Hidden);
            ScreenOpening.State(window, LevelButton, Hidden);
            _world.HudHelp.FirstPowerHelp = null;
            _world.HudHelp.SecondPowerHelp = null;
        }
        _world.SpellScreenView.DrawGroupPicture();
        _services.Display.Present();
    }

    private string KindName(byte kind) => Data.Text(Data.Word((ushort)(KindNames + ((sbyte)kind << 2))));

    private string GroupName(byte group) => Data.Text(Data.Word((ushort)(GroupNames + ((sbyte)group << 2))));

    // whether the member has a character (the word +16 of its character record)
    private bool HasCharacter(int member) =>
        CombatRecords.Word(_world.CombatRecords.Character(member), CombatRecords.CharacterExternalId) != 0;

    /// <summary>
    /// The first header button: the next kind of list, in the order priest spells, wizard spells, psionic powers, skipping the ones the member has nothing in.
    /// </summary>
    // orig: sub_8FAB2 exe 0x88592, the case 0x2C37 (function offset 0x362): nothing for a member with no character; the button is pressed (state 4), sub_284FD(1), the hold; the kind 1
    // goes to the kind 2 when the wizard level is above 0 (else as the kind 2), the kind 2 to the kind 3 unless the group is 0xFF (then as the kind 3), the kind 3 to the kind 1 when
    // the priest level is above 0, else to the kind 2 when the wizard level is, else stays; a new kind 1 or 2 takes the level as the page DS:4AEC; then the names and the level label
    private void ChangeKind(GuiMessage message)
    {
        var member = Selected;
        if (!HasCharacter(member))
        {
            return;
        }
        var state = State;
        ScreenOpening.State(Window, message.ControlId, GuiButtonState.Press);
        _services.Display.Present();
        switch ((int)(sbyte)state.Kind[member])
        {
            case SpellScreenState.PriestSpells:
                if ((sbyte)state.WizardLevel[member] > 0)
                {
                    ToWizard(member);
                    break;
                }
                AfterWizard(member);
                break;
            case SpellScreenState.WizardSpells:
                AfterWizard(member);
                break;
            case SpellScreenState.PsionicPowers:
                ToPriest(member);
                break;
        }
        Retitle(member);
        Finish(message.ControlId);
    }

    private void ToWizard(int member)
    {
        State.Kind[member] = SpellScreenState.WizardSpells;
        _world.HudText.LevelOrPicks = (sbyte)State.WizardLevel[member];
    }

    private void AfterWizard(int member)
    {
        if (State.PowerGroup[member] == NoGroup)
        {
            ToPriest(member);
            return;
        }
        State.Kind[member] = SpellScreenState.PsionicPowers;
    }

    private void ToPriest(int member)
    {
        if ((sbyte)State.PriestLevel[member] > 0)
        {
            State.Kind[member] = SpellScreenState.PriestSpells;
            _world.HudText.LevelOrPicks = (sbyte)State.PriestLevel[member];
        }
        else if ((sbyte)State.WizardLevel[member] > 0)
        {
            ToWizard(member);
        }
    }

    // the kind's name on the first button and then the level label, or the power group's name on the second
    private void Retitle(int member)
    {
        var state = State;
        if (state.Kind[member] == 0)
        {
            return;
        }
        ScreenOpening.Label(_services, Window, KindButton, KindName(state.Kind[member]));
        if (state.Kind[member] != SpellScreenState.PsionicPowers)
        {
            _world.HudText.DrawLevel();
            return;
        }
        ScreenOpening.Label(_services, Window, LevelButton, GroupName(state.PowerGroup[member]));
    }

    // the button is released, the window shown, the display exchanged and the ordinary cursor chosen
    private void Finish(int control)
    {
        _services.Gui.ShowWindow(Window);
        ScreenOpening.State(Window, control, GuiButtonState.Release);
        _services.Display.Present();
        _services.SelectCursor(ScreenOpening.DefaultCursor, 1);
    }

    /// <summary>
    /// The second header button: the next level of the spells shown (a plain click) or the one before it (any other), or the next power group.
    /// </summary>
    // orig: sub_8FAB2 exe 0x88592, the case 0x2C38 (function offset 0x4BA): nothing for a member with no character; state 4, sub_284FD(1), the hold; word 9 below 8 goes up: the kinds 1 and 2
    // ask sub_89184 (SpellScreenRules.FirstCastableLevel, the member, the kind, DS:4AEC): when it answers the level itself the level is set to 0, then the level is the answer and
    // 0 becomes 1; the kind 3 asks sub_7B203 (CastGroups.NextWithPowers) for the next group and again when that was none; any other word goes down: the kinds 1 and 2 take 1 off the level
    // and, at 0, take the first castable level over and over until the level asked for is the answer; the kind 3 as up; the level goes back to DS:4AE0 or DS:4AE4 and the buttons are
    // named
    // UNCERTAIN: what sub_89184 answers for a level it does not find (the tests take the rules as ported)
    private void ChangeLevel(GuiMessage message)
    {
        var member = Selected;
        if (!HasCharacter(member))
        {
            return;
        }
        var state = State;
        ScreenOpening.State(Window, message.ControlId, GuiButtonState.Press);
        _services.Display.Present();
        int kind = (sbyte)state.Kind[member];
        if (message[ModifierWord] < PlainClickBelow)
        {
            if (kind is SpellScreenState.PriestSpells or SpellScreenState.WizardSpells)
            {
                Up(member, kind);
            }
            else if (kind == SpellScreenState.PsionicPowers)
            {
                NextGroup(member);
            }
        }
        else if (kind is SpellScreenState.PriestSpells or SpellScreenState.WizardSpells)
        {
            Down(member, kind);
        }
        else if (kind == SpellScreenState.PsionicPowers)
        {
            NextGroup(member);
        }
        if (kind == SpellScreenState.PriestSpells)
        {
            state.PriestLevel[member] = (byte)_world.HudText.LevelOrPicks;
        }
        else if (kind == SpellScreenState.WizardSpells)
        {
            state.WizardLevel[member] = (byte)_world.HudText.LevelOrPicks;
        }
        Retitle(member);
        Finish(message.ControlId);
    }

    // the first castable level of the member's list of a kind above a level, as the byte the original passes and compares
    private byte Castable(int member, int kind, byte level) => (byte)_world.SpellScreens.FirstCastableLevel(member, kind, level);

    private void Up(int member, int kind)
    {
        var hud = _world.HudText;
        if (Castable(member, kind, (byte)hud.LevelOrPicks) == (byte)hud.LevelOrPicks)
        {
            hud.LevelOrPicks = 0;
        }
        hud.LevelOrPicks = (sbyte)Castable(member, kind, (byte)hud.LevelOrPicks);
        if (hud.LevelOrPicks == 0)
        {
            hud.LevelOrPicks = 1;
        }
    }

    private void Down(int member, int kind)
    {
        var hud = _world.HudText;
        var levels = kind == SpellScreenState.PriestSpells ? State.PriestLevel : State.WizardLevel;
        hud.LevelOrPicks--;
        if (hud.LevelOrPicks != 0)
        {
            return;
        }
        while (Castable(member, kind, (byte)hud.LevelOrPicks) != 0)
        {
            var level = Castable(member, kind, (byte)hud.LevelOrPicks);
            levels[member] = level;
            hud.LevelOrPicks = (sbyte)level;
            if (Castable(member, kind, level) == (byte)hud.LevelOrPicks)
            {
                return;
            }
        }
    }

    // the next group of powers the member has; none asks again, which starts over
    private void NextGroup(int member)
    {
        var state = State;
        state.PowerGroup[member] = _groups.NextWithPowers((sbyte)state.PowerGroup[member]);
        if (state.PowerGroup[member] == NoGroup)
        {
            state.PowerGroup[member] = _groups.NextWithPowers((sbyte)state.PowerGroup[member]);
        }
    }
}
