using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.World.Inventory;

// The party strip's callback (overlay 176): the name box, the portraits, the computer-control toggles and the buttons that switch screens.
public sealed partial class HudCallbacks
{
    /// <summary>The name box of the strip, the first control of the portraits' row and of the toggles' row, and the buttons that leave the screen.</summary>
    public const int NameBox = PartyStripControls.NameBox;
    public const int FirstRowPortrait = PartyStripControls.ModeRow;
    public const int LastRowPortrait = 0x2C30;
    public const int FirstToggle = PartyStripControls.MarkRow;
    public const int LastToggle = 0x2C34;
    public const int PartyButton = 0x2C2C;
    public const int ExitButton = ScreenButton.Exit;
    public const int HeaderControl = PartyStripControls.Header;

    private const int NameFieldLength = 15;
    private const int Computer = 0x20;
    private const int Fixed = 0x40;
    private const int CombatLeader = 4;
    private const int HeaderLimit = 15;
    private const int StatusLimit = (int)CombatStatus.Okay;

    // the data segment: the notices and the description lines
    private const int WaitNotice = 0x1AF5;
    private const int LeaderFormat = 0x1AA3;
    private const int FixedText = 0x1B13;
    private const int ComputerOffText = 0x1B2E;
    private const int ComputerOnText = 0x1B46;

    /// <summary>
    /// A message of the party strip. The name box commits the name the player typed into the member's name. The portraits of the lower row select a member (in combat only the active one)
    /// and name the leader on the description line. The toggles switch a member's computer control. The party button and the exit button leave the screen. The screen buttons close
    /// the screen that is up and open the one they stand for, for the member the screen was on.
    /// </summary>
    /// <param name="message">the GUI message: the control in word 1</param>
    /// <param name="close">closes the window the message came from</param>
    /// <returns>0</returns>
    // orig: sub_7929B exe 0x705AB (symbolic assembly read against the disassembly; the table at overlay offset 0xD25: the controls 0xFA3, 0x283C, 0x2844, 0x2C28, 0x2C29, 0x2C2A, 0x2C2C,
    // 0x2C2D..0x2C30 and 0x2C31..0x2C34, any other ends); the cases are named below
    public int Strip(GuiMessage message, Action? close)
    {
        var control = message.ControlId;
        switch (control)
        {
            case NameBox:
                CommitName();
                break;
            case >= FirstRowPortrait and <= LastRowPortrait:
                SelectLeader(control);
                break;
            case >= FirstToggle and <= LastToggle:
                ToggleComputer(control);
                break;
            case PartyButton:
                close?.Invoke();
                ReviveMembers();
                Do.OpenCommandBar();
                break;
            case ExitButton:
                close?.Invoke();
                ReviveMembers();
                if (_world.SceneMode == 0)
                {
                    Do.Title(0);
                }
                else
                {
                    LeaveScreens();
                }
                break;
            case StatisticsButton or InventoryButton or SpellsButton or BarEffectsButton:
                SwitchScreen(control, close);
                break;
        }
        return 0;
    }

    /// <summary>
    /// The name typed into the strip's name box becomes the member's name: the text is read (15 characters at most) and, when it differs from the name, copied over it; the header shows
    /// the name.
    /// </summary>
    // orig: the 0xFA3 case of sub_7929B: the member (3931:025B) must have a character (word +0x10) and there must be an active window; sub_3D914 (GuiManager.GetEditText) of the box,
    // 15 characters; 0000:3891 (_strncmp) of the text and the combat record's name, 15 characters; a difference: 0000:38C9 (_strncpy) of the text over the name; sub_79238
    // (HudText.DrawHeader) of the header control 0x2C36 with the name
    private void CommitName()
    {
        var member = Selected;
        var records = _world.CombatRecords;
        if (CombatRecords.Word(records.Character(member), CombatRecords.CharacterExternalId) == 0 || _services.Active() is not { } window)
        {
            return;
        }
        var buffer = new byte[NameFieldLength + 1];
        _services.Screen.Gui.GetEditText(window, NameBox, buffer, NameFieldLength);
        var typed = GameText.CString(buffer);
        var combat = records.Combatant(member);
        var name = combat.Slice(CombatRecords.NameOffset, CombatRecords.NameFieldLength);
        if (string.CompareOrdinal(typed, 0, GameText.CString(name), 0, NameFieldLength) != 0)
        {
            var bytes = Encoding.Latin1.GetBytes(typed.Length > NameFieldLength ? typed[..NameFieldLength] : typed);
            name[..NameFieldLength].Clear();
            bytes.CopyTo(name);
        }
        _world.HudText.DrawHeader(_services.Screen.Canvas(window), HeaderControl, NameOf(combat));
    }

    /// <summary>A portrait of the lower row: the member becomes the one the strip names, the leader.</summary>
    // orig: the 0x2C2D..0x2C30 case of sub_7929B: in combat (377E:0019) only the active actor DS:4979 can be chosen, any other gives the notice DS:1AF5; the member must have a character
    // and a status of 1 or less; the old leader's portrait 3781:0369 + 0x2C2D is released (state 5), DS:4979 and the selected member become the member (sub_28850 with 0), the new
    // leader's portrait is pressed (state 4), the description line says sprintf(DS:1AA3, the leader's name) (sub_7914D) and the display is exchanged
    private void SelectLeader(int control)
    {
        var member = control - FirstRowPortrait;
        var records = _world.CombatRecords;
        if (_world.Registers.Mode != 0 && member != _world.Engine.Input.CursorSource)
        {
            _world.Notice(Text(WaitNotice));
            return;
        }
        if (CombatRecords.Word(records.Character(member), CombatRecords.CharacterExternalId) == 0 || (sbyte)records.Combatant(member)[CombatRecords.Status] > StatusLimit)
        {
            return;
        }
        State(FirstRowPortrait + _world.Registers.SelectedActor, Released);
        _world.Engine.Input.CursorSource = (short)member;
        _world.Flow.End.SelectMember(member, false);
        State(FirstRowPortrait + _world.Registers.SelectedActor, Pressed);
        var leader = records.Combatant(_world.Registers.SelectedActor);
        if (Canvas is { } canvas)
        {
            _world.HudText.DrawDescription(canvas, DescriptionControl, PrintfFormatter.Format(Text(LeaderFormat), NameOf(leader)));
        }
        Present();
    }

    /// <summary>A toggle of a member's computer control: the bit is set and the button pressed, or cleared and released; a member whose control is fixed says so.</summary>
    // orig: the 0x2C31..0x2C34 case of sub_7929B: the member must have a character; the combat record's flag byte (+0x21): bit 0x40 gives the text DS:1B13; else bit 0x20 set clears it, the button
    // control is released (state 5) and the text is DS:1B2E; clear sets it, presses the button (state 4) and the text is DS:1B46; the text goes to the description line (sub_7914D) and
    // the display is exchanged
    private void ToggleComputer(int control)
    {
        var member = control - FirstToggle;
        var records = _world.CombatRecords;
        if (CombatRecords.Word(records.Character(member), CombatRecords.CharacterExternalId) == 0)
        {
            return;
        }
        var combat = records.Combatant(member);
        string text;
        if ((combat[CombatRecords.Flags] & Fixed) != 0)
        {
            text = Text(FixedText);
        }
        else if ((combat[CombatRecords.Flags] & Computer) != 0)
        {
            combat[CombatRecords.Flags] &= unchecked((byte)~Computer);
            State(control, Released);
            text = Text(ComputerOffText);
        }
        else
        {
            combat[CombatRecords.Flags] |= Computer;
            State(control, Pressed);
            text = Text(ComputerOnText);
        }
        if (Canvas is { } canvas)
        {
            _world.HudText.DrawDescription(canvas, DescriptionControl, text);
        }
        Present();
    }

    /// <summary>
    /// A screen button: the button of the screen that is up is released, the new button is pressed, the screen that is up is closed, and the screen the new button stands for is opened for
    /// the member the screens work on.
    /// </summary>
    // orig: the 0x283C, 0x2C28, 0x2C29 and 0x2C2A cases of sub_7929B: with an active window (DS:11A4) the hold counter, the button of the screen whose window pointer is the active window
    // (40DE:0000 the statistics button 0x283C, 40BC:0000 the spells 0x2C29, DS:1FE8 the effects 0x2C2A, 3B6A:003C the inventory 0x2C28) is released (state 5) and that pointer is cleared
    // unless the new button is the inventory's, the new button is pressed (state 4); sub_284FD(1); the closer; DS:0BC9 other than 1 runs sub_7BA9D; DS:4C27 = 0; the statistics screen
    // (sub_916D2), the inventory (sub_7536B with no second owner), the spell screen (sub_8F535) or the effect screen (sub_866C7) is opened for 3931:025B, the pointer of the first, third
    // and fourth being set to the active window first
    private void SwitchScreen(int control, Action? close)
    {
        if (_services.Active() is not null)
        {
            switch (Screen)
            {
                case Shown.Statistics:
                    State(StatisticsButton, Released);
                    break;
                case Shown.Spells:
                    State(SpellsButton, Released);
                    break;
                case Shown.Effects:
                    State(BarEffectsButton, Released);
                    break;
                case Shown.Inventory:
                    State(InventoryButton, Released);
                    break;
            }
            State(control, Pressed);
        }
        Present();
        close?.Invoke();
        _world.ItemTrade.InventoryFromTrade = false;
        OpenScreen(control, Selected);
    }

    // the screen a screen button stands for, opened for a member
    private void OpenScreen(int control, short member)
    {
        switch (control)
        {
            case StatisticsButton:
                _world.Screens.OpenStatistics(member);
                break;
            case InventoryButton:
                _world.Screens.OpenInventory(member, NoSecondOwner);
                break;
            case SpellsButton:
                Do.Spells(member);
                break;
            case BarEffectsButton:
                Do.Effects(member);
                break;
        }
    }
}
