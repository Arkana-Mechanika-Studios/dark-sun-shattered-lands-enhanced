using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.World.Inventory;

// The portrait callback (overlay 176): a click on a portrait selects the member; the right button opens the menu of the slot.
public sealed partial class HudCallbacks
{
    // the menu's place: the two columns of the lower strip and the two rows, or the column of the inventory and a row for each member
    private const int OddColumn = 0x69;
    private const int EvenColumn = 0x36;
    private const int LowerRow = 0x5A;
    private const int UpperRow = 0x1E;
    private const int RowMargin = 0x28;
    private const int InventoryColumn = 0x0D;
    private const int InventoryRow = 0x27;
    private const int InventoryRowStep = 0x30;
    private const int LeftLimit = 0x22;
    private const int LeftSpan = 0x92;
    private const int TopSpan = 0x44;

    // the position of the second menu and the controls
    private const int MenuX = 0x5C;
    private const int MenuY = 0x47;
    private const int RightButtons = 8;
    private const int NameControl = PartyStripControls.NameBox;

    // the data segment: the menus' titles and labels and the notice for a party that is being edited
    private const int InactiveTitle = 0x1AC1;
    private const int NewLabel = 0x1B77;
    private const int AddLabel = 0x1B7B;
    private const int CancelLabel = 0x1B7F;
    private const int PartyModeNotice = 0x1B5D;
    private const int FullTitle = 0x1B86;
    private const int FullLabel = 0x1B9A;
    private const int NameLabel = 0x1BA7;
    private const int EditLabel = 0x1BB1;
    private const int RemoveLabel = 0x1BB6;
    private const int ClassesLabel = 0x1BBB;
    private const int LastMemberTitle = 0x1BC0;
    private const int LastMemberLabel = 0x1BD5;
    private const int RemoveTitle = 0x1BDA;
    private const int RemoveYes = 0x1BEF;
    private const int RemoveNo = 0x1BF3;

    private const int FirstClassLevel = 0x24;
    private const int MinimumClassLevel = 2;

    /// <summary>
    /// A click on a portrait: the portrait is selected; with the right button (a button state of 8 or more in the message's word 9) the slot's menu opens at a place chosen from the
    /// slot. An empty slot offers a new character (or, when the roster is complete, to add one from it), to add one from the roster, or to cancel; it says so instead when the party is
    /// being edited. A member offers to edit (or rename) it, to remove it from the party (the leader cannot be, and another becomes the leader when the leader is), or to take a class
    /// when it is a human of level 2 or more.
    /// </summary>
    /// <param name="message">the GUI message: the control in word 1 and the buttons in word 9</param>
    /// <param name="close">closes the window the message came from</param>
    /// <returns>0</returns>
    // orig: sub_79821 exe 0x70B31 (symbolic assembly read against the disassembly; the message by value, the closer the word after it): the hold counter, sub_79042 (HudText.SelectPortrait) of the
    // message, a word 9 below 8 ends with sub_284FD(1); 4281:002F (nothing); the place: with the inventory window 3B6A:003C not set x is 0x69 for an odd member else 0x36 and y 0x5A for a member
    // above 1 else 0x1E, plus 0x28; set x is 0x0D and y 0x30 * member + 0x27; x is 4211:00B6 (PopupPlacement.Horizontal with 0x22 and 0x92) and y 4211:00B1 (Vertical with 0 and 0x44); the
    // character record of the member (indexed by it) with the word +0x10 set goes to the member's menu; an empty slot: the party mode word 377E:090 39C set gives the notice DS:1B5D, else the
    // menu sub_5F861 (x, y, the title DS:1AC1, cancel allowed, the labels DS:1B77, DS:1B7B and DS:1B7F): 1 with 4239:0048 (CharacterRoster.IsComplete) answering 0 closes the window and opens the
    // creation (422E:003E), with it answering nonzero asks again (0x5C, 0x47, DS:1B86, the labels DS:1B9A and DS:1B7F and a null third) and a 1 closes the window and opens the roster (41AE:0020);
    // 2 closes the window and opens the roster; any other answer restores the screen (the idle callback 4272:0057 and the input mode 4). A member: the menu (x, y, the combat record's name, cancel
    // allowed, the labels DS:1BA7 for a status other than 0 else DS:1BB1, none in the party mode else DS:1BB6, and DS:1BBB when the first class level (+0x24) is 2 or more and the race (+0x18) is 1
    // else DS:1B7F): 1 with a status of 0 closes the window and opens the editing (422E:0048), else puts the name in the box 0xFA3 (sub_3D896) and gives it the keyboard (2D87:0004) and exchanges
    // the display; 2 clears DS:1A59, and for the member that is the selected leader (3781:0369) selects another member that has a character (sub_28850, DS:4979), then the leader still
    // being the member shows the menu (DS:1BC0, the label DS:1BD5, no others) and restores the screen, else asks (DS:1BDA, the labels DS:1BEF, DS:1BF3 and DS:1B7F) and a 1 removes the member
    // (41AE:0025 with 0), restores the screen and shows the active window; 3 with the class condition closes the window and opens the class selection (430A:0039), else restores the screen; any
    // other answer restores the screen; every path but the notice ends with sub_284FD(1)
    // C: the status is a signed byte; the class level is compared as a signed byte
    // the cell the leader test reads is the selected actor 3781:0369 (its FBOV fixup resolved); a rename of a member with a status other than 0 exchanges the display twice (once by the
    // call, once by the tail)
    // Verified against generated original calls (differential portrait-v1, 544 cases: the menus with their titles and three labels, every opener, the notice, the name box, the member
    // selection, the screen restore and the exchanges answered at the boundary and compared in order).
    // DIVERGENCE: the hold counter and the redraw sub_7BA9D after the closer are the host's; the original's records for the editing are the slot's
    public int Portrait(GuiMessage message, Action? close)
    {
        _world.HudText.SelectPortrait(message.ControlId);
        if (message[9] < RightButtons)
        {
            Present();
            return 0;
        }
        var member = Selected;
        int x;
        int y;
        if (_world.Screens.Open != CharacterScreen.Inventory)
        {
            x = (member & 1) != 0 ? OddColumn : EvenColumn;
            y = (member > 1 ? LowerRow : UpperRow) + RowMargin;
        }
        else
        {
            x = InventoryColumn;
            y = member * InventoryRowStep + InventoryRow;
        }
        x = PopupPlacement.Horizontal(x, LeftLimit, LeftSpan);
        y = PopupPlacement.Vertical(y, 0, TopSpan);
        var records = _world.CombatRecords;
        if (CombatRecords.Word(records.Character(member), CombatRecords.CharacterExternalId) == 0)
        {
            return EmptySlot(member, x, y, close);
        }
        return Member(member, x, y, close);
    }

    // the differential check's seams (portrait-v1): the routines the original calls at these places (sub_3D896, sub_3D874, sub_364D8, sub_28850) answered at the call
    internal Action<GuiOpenWindow, int, byte[]>? SetEditTextAnswer { get; set; }

    internal Action<GuiOpenWindow, int>? FocusEditAnswer { get; set; }

    internal Action<GuiOpenWindow>? ShowWindowAnswer { get; set; }

    internal Action<int>? SelectMemberAnswer { get; set; }

    // the menu of an empty slot
    private int EmptySlot(short member, int x, int y, Action? close)
    {
        if (_services.Screen.PartyMode() != 0)
        {
            _world.Notice(Text(PartyModeNotice));
            return 0;
        }
        var answer = _services.Menu(x, y, Text(InactiveTitle), 1, [Text(NewLabel), Text(AddLabel), Text(CancelLabel)]);
        switch (answer)
        {
            case 1:
                if (!Do.RosterComplete())
                {
                    close?.Invoke();
                    Do.CreateCharacter(member);
                }
                else if (_services.Menu(MenuX, MenuY, Text(FullTitle), 1, [Text(FullLabel), Text(CancelLabel), null]) == 1)
                {
                    close?.Invoke();
                    Do.AddFromRoster(member);
                }
                break;
            case 2:
                close?.Invoke();
                Do.AddFromRoster(member);
                break;
            default:
                RestoreScreen();
                break;
        }
        Present();
        return 0;
    }

    // the menu of a member
    private int Member(short member, int x, int y, Action? close)
    {
        var records = _world.CombatRecords;
        var combat = records.Combatant(member);
        var character = records.Character(member);
        var canTakeClass = (sbyte)character[FirstClassLevel] >= MinimumClassLevel && character[CombatRecords.Race] == (int)Race.Human;
        var answer = _services.Menu(x, y, NameOf(combat), 1,
            [Text(combat[CombatRecords.Status] != (byte)CombatStatus.New ? NameLabel : EditLabel), _services.Screen.PartyMode() != 0 ? null : Text(RemoveLabel), Text(canTakeClass ? ClassesLabel : CancelLabel)]);
        switch (answer)
        {
            case 1:
                if ((sbyte)combat[CombatRecords.Status] == (sbyte)CombatStatus.New)
                {
                    close?.Invoke();
                    Do.EditCharacter(member);
                }
                else
                {
                    if (_services.Active() is { } window)
                    {
                        var name = System.Text.Encoding.Latin1.GetBytes(NameOf(combat));
                        if (SetEditTextAnswer is { } setText)
                        {
                            setText(window, NameControl, name);
                        }
                        else
                        {
                            _services.Screen.Gui.SetEditText(window, NameControl, name);
                        }
                        if (FocusEditAnswer is { } focus)
                        {
                            focus(window, NameControl);
                        }
                        else
                        {
                            _services.Screen.Gui.FocusEdit(window, NameControl);
                        }
                    }
                    Present();
                }
                break;
            case 2:
                Remove(member, x, y);
                return 0;
            case 3 when canTakeClass:
                close?.Invoke();
                Do.Classes(member);
                break;
            default:
                RestoreScreen();
                break;
        }
        Present();
        return 0;
    }

    // the removal of a member from the party: the leader is replaced first, and the last member cannot go
    private void Remove(short member, int x, int y)
    {
        _world.Screens.PortraitClickRunning = false;
        var records = _world.CombatRecords;
        if (member == _world.Registers.SelectedActor)
        {
            for (var other = 0; other < PartyRoster.Size; other++)
            {
                if (member != other && CombatRecords.Word(records.Character(other), CombatRecords.CharacterExternalId) != 0)
                {
                    _world.Engine.Input.CursorSource = (short)other;
                    if (SelectMemberAnswer is { } select)
                    {
                        select(other);
                    }
                    else
                    {
                        _world.Flow.End.SelectMember(other, false);
                    }
                    _world.Engine.Input.CursorSource = _world.Registers.SelectedActor;
                    break;
                }
            }
        }
        if (member == _world.Registers.SelectedActor)
        {
            _services.Menu(x, y, Text(LastMemberTitle), 1, [Text(LastMemberLabel), null, null]);
            RestoreScreen();
            Present();
            return;
        }
        if (_services.Menu(x, y, Text(RemoveTitle), 1, [Text(RemoveYes), Text(RemoveNo), Text(CancelLabel)]) == 1)
        {
            Do.RemoveMember();
            RestoreScreen();
            if (_services.Active() is { } window)
            {
                if (ShowWindowAnswer is { } show)
                {
                    show(window);
                }
                else
                {
                    _services.Screen.Gui.ShowWindow(window);
                }
            }
        }
        Present();
    }
}
