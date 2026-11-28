using DarkSun.Core.Frontend;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.Powers;
using DarkSun.Core.World.Resting;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The quick-spell window of a party member (window 0x36B2): it opens over the scene with a slot for each of the six powers the member used lately, and runs until a slot, a close
/// request or another button is pressed. A slot is pressed to cast its power (at once when it needs no target, else by choosing a target), shown a frame while the pointer is on it,
/// and described by the right button.
/// </summary>
/// <param name="world">the world whose party and power tables the window reads</param>
/// <param name="services">what the opener works through (the window opener, the GUI manager, the display, the input queue, the cursor and the frame set)</param>
/// <param name="popups">the popup windows: the game menu cell this window is, the scene it suspended and its closer</param>
/// <param name="poll">the GUI's message poll the window runs on</param>
/// <param name="spellScreen">the opener of the spell and psionic screen, which the window gives way to</param>
// orig: overlay 154: sub_5FFBC exe 0x5567C (Open, symbolic assembly read against the disassembly; far 41B4:0034) and sub_603BC exe 0x55A7C (Callback, same; far 41B4:0043); the
// draw hooks are QuickSpellPanel.Redraw (sub_6088F, 41B4:003E) and PopupCallbacks.RestoreScreen (sub_60B0B, 41B4:0039), the closer PopupWindows.CloseGameMenu (sub_607D8); the
// window is the cell 37BB:000E / DS:16F550, which PopupWindows holds as GameMenu; tests: QuickSpellWindowTests
// UNCERTAIN: that the overlay's stubs 41B4:0034, 0039, 003E and 0043 reach these functions is read from the stub table of the overlay (the entry offsets of the resident stubs)
public sealed class QuickSpellWindow(GameWorld world, ScreenOpenServices services, PopupWindows popups, GuiPollMessage poll, SpellScreenOpener spellScreen)
{
    /// <summary>The window template of the quick-spell window.</summary>
    // orig: the first argument of sub_6BCD2 in sub_5FFBC (the operand 0x36B2)
    public const int Template = 0x36B2;

    /// <summary>The frame set the window draws its slots from (the table index of the picture loader).</summary>
    // orig: sub_7BD24(8)
    public const int FrameSet = PieceBitmaps.ScreenFrames;

    /// <summary>The control that opens the spell and psionic screen; every other control closes the window.</summary>
    public const int ScreenButton = 0x2C29;

    /// <summary>The last control the window gives the callback and the mask to: the six slots and the one after them.</summary>
    public const int LastControl = 0x2BD3;

    /// <summary>The status bits the controls are given (with the callback as their user field).</summary>
    // orig: sub_3B243(window, id, mask 0x1C6, operation 1)
    public const int ControlMask = 0x1C6;

    /// <summary>The value the slot controls hold as their user field: the callback's exe offset.</summary>
    // orig: the far pointer 41B4:0043 (sub_603BC exe 0x55A7C)
    public const uint Handle = 0x55A7C;


    /// <summary>The frames of the frame set drawn over the slot the pointer is on and over the one it left.</summary>
    public const int HoverFrame = 7;
    public const int RestingFrame = 5;

    // the data segment: the notices
    private const int NotActiveNotice = 0x3EB;
    private const int NoPowersNotice = 0x405;
    private const int PsionicRefusedNotice = 0x418;
    private const int NoneLeftNotice = 0x431;
    private const int ActedNotice = 0x442;
    private const int OutOfPlayNotice = 0x44F;

    // the kinds of power: the two kinds of spell and the psionic powers
    private const byte FirstSpells = 0;
    private const byte SecondSpells = 1;
    private const byte Psionic = 2;
    private const int PsionicPromptDelta = ScreenIds.PsionicIconBase;
    private const int WaitFlag = 1;
    private const int ActiveStatus = (int)CombatStatus.Okay;
    private const int TargetNone = 0;
    private const int TargetCaster = 7;
    private const int TargetingMode = 5;

    // the descriptors the power table holds (0 .. 0xC3)
    private const int DescriptorCount = 196;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly ScreenOpenServices _services = services ?? throw new ArgumentNullException(nameof(services));
    private readonly PopupWindows _popups = popups ?? throw new ArgumentNullException(nameof(popups));
    private readonly GuiPollMessage _poll = poll ?? throw new ArgumentNullException(nameof(poll));
    private readonly SpellScreenOpener _spellScreen = spellScreen ?? throw new ArgumentNullException(nameof(spellScreen));

    private PartsData Data => _world.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    private QuickSpellPanel Panel => _world.QuickSpells;

    /// <summary>
    /// Opens the window for a member and runs it. A member who is not active, or who has used no power lately, is given the spell and psionic screen instead and told so. Otherwise
    /// the scene is suspended (unless it already is), the window comes up with its draw hooks and its slots' callbacks, the frame set is loaded, the six slots are drawn and the
    /// window is run until it is closed.
    /// </summary>
    /// <param name="member">the party slot</param>
    // orig: sub_5FFBC exe 0x5567C asm: DS:9CDC = 0, DS:4AFB = the member; a combat status (byte +28 of the combat pool record) other than 1: sub_8F535 (the member's records and slot) and
    // the notice DS:03EB; the member's first history word (DS:4AFD + 30 * member) zero: sub_8F535 and the notice DS:0405; else the hold counter, DS:0BC9 other than 2 sets 37BB:0006
    // and suspends the scene (sub_27B2A); the window sub_6BCD2(0x36B2, 0, 0, 41B4:0043) into 37BB:000E and DS:11A4; the hooks sub_36BD7 (41B4:003E) and sub_36C07 (41B4:0039); the
    // controls 0x2BCD..0x2BD3 get 41B4:0043 as their user field (sub_3B1F6) and the status mask 0x1C6 (sub_3B243, operation 1); the frame set sub_7BD24(8) into 3931:002F; for each of
    // the six slots the rectangle of the control (sub_3B0F1), frame 2 at the corner plus the window's corner when the frame set is loaded, the history word (zero: the next slot),
    // the usable word (a spell below 0x45: the counter DS:4B08 + 30 * member + the group byte of 3FB9:019C + 7 * spell is not zero and the byte 37BD:00AF + 3931:025B is zero; a spell
    // below 0x8A: the same with DS:4B11; a psionic power below 0xAC: 41DD:002A (PsionicPermission.CanStart) of the member and the power less 0x8A, and the icon 0xBB8 + that), the
    // icon (0x5208 + the spell, 0xBB8 + the power, else 0x2B5F) read (vm_resource_read) and drawn at the corner + (1, 1) and freed, and frame 6 over the slot when the frame set is
    // loaded and the word is zero; sub_284FD(1); the cursor sub_6C103(0x11771); sub_284BD(1); then sub_35C75 and sub_35A17 until the cell 37BB:000E is cleared
    // C: the "usable" word is initialised once, before the first slot: an entry that names no power (0xAC or more) keeps the answer of the slot before it; the psionic answer is not
    // tested for the round's action (the spells' is)
    // C: the entry less one is an unsigned compare against 0x8A and 0xAC
    // DIVERGENCE: the hold counter (ds_clear_pair_and_increment_0bb8), the draw hook swap and the release (sub_284BD) are the host's (replaced.csv); the call of the spell screen's
    // opener takes the slot, where the original also passes the two records of the slot. After the window opener's fatal exit returned (it ends the program in the original) the
    // window is not run
    public void Open(int member)
    {
        var world = _world;
        world.SpellWindow.GroupPictureArmed = false;
        Panel.Member = member;
        if (world.CombatRecords.Combatant(member)[CombatRecords.Status] != ActiveStatus)
        {
            _spellScreen.Open((short)member);
            world.Notice(Data.Text(NotActiveNotice));
            return;
        }
        if (Panel.History(member, 0) == 0)
        {
            _spellScreen.Open((short)member);
            world.Notice(Data.Text(NoPowersNotice));
            return;
        }
        if (world.SceneMode != ScreenOpening.SceneSuspended)
        {
            _popups.GameMenuSuspendedScene = 1;
            world.SuspendScene();
        }
        var window = _services.OpenWindow(Template, 0, 0, Callback);
        _popups.GameMenu = window;
        _popups.ActiveScreenWindow = window;
        if (window is null)
        {
            return;
        }
        GuiWindowCallbacks.SetAfterControlsCallback(window, _ => Panel.Redraw());
        GuiWindowCallbacks.SetBeforeControlsCallback(window, _ => PopupCallbacks.RestoreScreen());
        for (var control = QuickSpellPanel.FirstControl; control <= LastControl; control++)
        {
            GuiControls.SetControlData(window.Controls, control, Handle, ControlMask);
        }
        var frames = _services.LoadPieces(FrameSet);
        world.ScreenWindow.Frames = frames;
        Panel.Controls = window.Controls;
        (Panel.WindowLeft, Panel.WindowTop) = (window.X, window.Y);
        Panel.FramesLoaded = frames is not null;
        DrawSlots(member, frames is not null);
        _services.Display.Present();
        _services.SelectCursor(ScreenOpening.DefaultCursor, WaitFlag);
        while (_popups.GameMenu is { } running)
        {
            _poll(running, out var message);
            _services.Dispatcher.DispatchAndPresent(message, _services.Display);
        }
    }

    /// <summary>
    /// The window's message callback. A close request closes the window. A pointer message on a slot (event 5) draws the slot's frame as the pointer enters (frame 7) and leaves
    /// (frame 5), arms the window, shows the description of the slot's power (right button, after the arming) or casts the power (click); a control message on the spell screen's
    /// button closes the window and opens the screen; any other control closes it.
    /// </summary>
    /// <param name="message">the GUI message: the event in word 0, the control in word 1, the pointer message in word 2</param>
    /// <returns>-1 when the window was asked to close, else 0</returns>
    // orig: sub_603BC exe 0x55A7C asm (message by value; the jump table at overlay offset 0x10F4 read from the executable: the words 2, 4, 0x40, 0x80 and 0x100): event 1 closes the
    // window (sub_607D8) and answers -1; event 5: the slot is the control less 0x2BCD, and the word 2 picks the case, an unknown word ending as the others do; event 2 on the
    // control 0x2C29 clears 37BB:0006, closes the window and opens the spell screen (sub_8F535) for the slot 3781:489D64; any other event 2 closes the window; every path but the
    // close ends with sub_29325 (the input flushed) and answers 0
    // UNCERTAIN: the slot the spell screen is opened for is the word 3781:489D64, which the spell screen's opener also reads as the pressed button of its lower row (ModeButton)
    public int Callback(GuiMessage message)
    {
        switch (message.Event)
        {
            case GuiEvent.Close:
                _popups.CloseGameMenu();
                return -1;
            case GuiEvent.Five:
                SlotMessage(message.ControlId - QuickSpellPanel.FirstControl, message[2]);
                break;
            case GuiEvent.Control when message.ControlId == ScreenButton:
                _popups.GameMenuSuspendedScene = 0;
                _popups.CloseGameMenu();
                _spellScreen.Open((short)_services.ModeButton());
                break;
            case GuiEvent.Control:
                _popups.CloseGameMenu();
                break;
        }
        _services.Input.FlushInput();
        return 0;
    }

    // the six slots drawn as the opener draws them (the usable word and the icons are the opener's, not the panel's redraw)
    private void DrawSlots(int member, bool framesLoaded)
    {
        var presentation = _world.PartyPresentation;
        var usable = false;
        for (var slot = 0; slot < QuickSpellPanel.Slots; slot++)
        {
            var rectangle = default(GuiRectangle);
            Panel.Controls?.GetRectangle(QuickSpellPanel.FirstControl + slot, out rectangle);
            var x = rectangle.Left + Panel.WindowLeft;
            var y = rectangle.Top + Panel.WindowTop;
            if (framesLoaded)
            {
                presentation.DrawSlotFrame(x, y, QuickSpellPanel.SlotFrame);
            }
            var entry = Panel.History(member, slot);
            if (entry == 0)
            {
                continue;
            }
            var power = (ushort)(entry - 1);
            int icon;
            if (power < QuickSpellPanel.FirstPsionic)
            {
                usable = SpellUsable(member, power);
                icon = power + QuickSpellPanel.FirstSpellIcon;
            }
            else if (power < QuickSpellPanel.PowerCount)
            {
                usable = _world.Psionics.CanStart(member, power - QuickSpellPanel.FirstPsionic);
                icon = power + QuickSpellPanel.FirstPsionicIcon - QuickSpellPanel.FirstPsionic;
            }
            else
            {
                icon = QuickSpellPanel.UnknownIcon;
            }
            presentation.DrawIcon(icon, x + 1, y + 1);
            if (!usable && framesLoaded)
            {
                presentation.DrawSlotFrame(x, y, QuickSpellPanel.DimFrame);
            }
        }
    }

    // a spell is usable when the member has a counter left for its group and the selected actor has not acted this round
    private bool SpellUsable(int member, int spell)
    {
        var counters = spell < QuickSpellPanel.FirstPriest ? QuickSpellPanel.FirstKindCounters : QuickSpellPanel.SecondKindCounters;
        var group = _world.CombatAi.Tables.PowerGroup(spell);
        var left = _world.ItemUse.MemoryByte(counters + member * RestCache.Stride + group);
        return left != 0 && _world.CombatState.Acted[_world.Inventory.State.SelectedActor] == 0;
    }

    // the cases of event 5, by the pointer message
    private void SlotMessage(int slot, int what)
    {
        switch (what)
        {
            case GuiPointerAction.Enter:
                SlotFrame(slot, HoverFrame);
                break;
            case GuiPointerAction.Leave:
                SlotFrame(slot, RestingFrame);
                break;
            case GuiPointerAction.RightPress:
                _world.SpellWindow.GroupPictureArmed = true;
                break;
            case GuiPointerAction.RightRelease:
                Describe(slot);
                break;
            case GuiPointerAction.Press:
                Cast(slot);
                break;
        }
    }

    // a frame of the frame set over the slot, at the slot's rectangle plus the window's corner; nothing without the frame set
    private void SlotFrame(int slot, int frame)
    {
        if (_world.ScreenWindow.Frames is null || _popups.GameMenu is not { } window)
        {
            return;
        }
        window.Controls.GetRectangle(QuickSpellPanel.FirstControl + slot, out var rectangle);
        _world.PartyPresentation.DrawSlotFrame(rectangle.Left + window.X, rectangle.Top + window.Y, frame);
    }

    // the right button on an armed window: the item details are closed and the window shown again, then the power's description is shown (the history word is its counter)
    private void Describe(int slot)
    {
        if (!_world.SpellWindow.GroupPictureArmed)
        {
            return;
        }
        if (_world.ItemUse.DetailsOpen)
        {
            _world.ItemUse.CloseDetails();
            _services.Gui.ShowWindow(_popups.GameMenu);
        }
        (_world.ItemDescriptionWindow ?? throw new InvalidOperationException("The item description window is not set (ItemDescriptionWindow).")).Show(
            Panel.History(Panel.Member, slot));
    }

    // a click on a slot: the power is cast at once when it needs no target, else the targeting begins; a power that cannot be used is told so
    // C: the history entry is read as a byte, and the entry less one is a byte
    // UNCERTAIN: a power from 196 on has no descriptor in the power table; it is taken as one that needs no target (the original reads the bytes of the image after the table)
    private void Cast(int slot)
    {
        var world = _world;
        var member = Panel.Member;
        var entry = (byte)Panel.History(member, slot);
        if (entry == 0)
        {
            return;
        }
        var power = (byte)(entry - 1);
        byte kind;
        int prompt;
        if (power < QuickSpellPanel.FirstPsionic)
        {
            kind = power < QuickSpellPanel.FirstPriest ? FirstSpells : SecondSpells;
            prompt = power + QuickSpellPanel.FirstSpellIcon;
        }
        else if (power < QuickSpellPanel.PowerCount)
        {
            kind = Psionic;
            prompt = power + PsionicPromptDelta;
        }
        else
        {
            kind = SecondSpells;
            prompt = QuickSpellPanel.UnknownIcon;
        }
        if (kind == Psionic && !world.Psionics.CanStart(member, power - QuickSpellPanel.FirstPsionic))
        {
            world.Notice(Data.Text(PsionicRefusedNotice));
            return;
        }
        if (kind != Psionic)
        {
            var counters = kind == FirstSpells ? QuickSpellPanel.FirstKindCounters : QuickSpellPanel.SecondKindCounters;
            if (world.ItemUse.MemoryByte(counters + member * RestCache.Stride + world.CombatAi.Tables.PowerGroup(power)) == 0)
            {
                world.Notice(Data.Text(NoneLeftNotice));
                return;
            }
        }
        if (world.Registers.Mode != 0 && world.CombatState.Acted[member] != 0)
        {
            world.Notice(Data.Text(ActedNotice));
            return;
        }
        if (kind != Psionic && world.SpellScreens.IsOutOfPlay(member))
        {
            world.Notice(Data.Text(OutOfPlayNotice));
            return;
        }
        _services.SelectCursor(prompt, WaitFlag);
        _services.Display.Present();
        world.ItemUse.SetContext((byte)member, kind, power);
        var target = power < DescriptorCount ? new PowerDescriptor(world.PowerTable!.Record(power)).TargetKind : TargetNone;
        if (target is TargetNone or TargetCaster)
        {
            _services.SelectCursor(ScreenOpening.DefaultCursor, WaitFlag);
            _popups.CloseGameMenu();
            _services.Gui.RefreshDisplay();
            var level = (byte)new PowerEffects(world).CasterLevel(member, power);
            world.Powers.Cast(new CastRequest(member, member, power, level, 0, 0, 0, 0, new RepeatCounter(), 0, 0));
            world.ItemUse.Finalize(1);
            if (world.Registers.Mode != 0)
            {
                world.CombatState.GrantActions(world.Engine.Input.CursorSource, 0);
            }
            return;
        }
        world.Engine.Input.Set(TargetingMode);
        _services.Input.FlushInput();
        _popups.CloseGameMenu();
        _services.Gui.RefreshDisplay();
        world.Targeting.Begin(member, prompt, power, 0, (byte)new PowerEffects(world).CasterLevel(member, power));
    }
}
