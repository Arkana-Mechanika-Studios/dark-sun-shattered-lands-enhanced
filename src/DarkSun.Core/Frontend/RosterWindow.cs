using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Frontend;

/// <summary>
/// The roster window of the party screens: its opener, which lists the saved characters and shows the first one who is not in the party, and its message handler,
/// which scrolls the ten rows with the keys and the arrows, selects a row, adds the selected character to the party, deletes a saved character and leaves.
/// </summary>
// orig: overlay 153: opener sub_5E7C7 exe 0x53CB7 (matched C, the night group of sub_5E6D0) and handler sub_5EA68 exe 0x53F58 (named symbolic assembly, read against it
// and the jump tables at overlay offsets 0x8D0 and 0x914); the rows and the selection are CharacterRoster's; the window and its controls are IRosterScreen's; tests:
// RosterWindowTests
public sealed class RosterWindow(GameWorld world, CharacterRoster roster, IRosterScreen screen, RosterMemberAdd add)
{
    /// <summary>The control that adds the selected character (and the enter key).</summary>
    public const int AddControl = 0x809;

    /// <summary>The control that leaves the roster (and the escape key).</summary>
    public const int ExitControl = 0x80A;

    /// <summary>The control of the delete button.</summary>
    public const int DeleteControl = 0x831;

    /// <summary>The scroll arrows: the controls 0x82D and 0x284A scroll up, 0x82E and 0x284B scroll down.</summary>
    public const int PageUpControl = 0x82D;

    /// <summary>See <see cref="PageUpControl"/>.</summary>
    public const int PageUpArrow = 0x284A;

    /// <summary>See <see cref="PageUpControl"/>.</summary>
    public const int PageDownControl = 0x82E;

    /// <summary>See <see cref="PageUpControl"/>.</summary>
    public const int PageDownArrow = 0x284B;





    private const int LastRow = 9;
    private const int LastRowControl = CharacterRoster.FirstRowControl + LastRow;
    private const int PageSize = 10;
    private const int Pause = 15;
    private const int NoCharacters = 0x397;
    private const int DeleteTitle = 0x3B2;
    private const int Yes = 0x3C6;
    private const int No = 0x3CA;
    private const int Cancel = 0x3CD;
    private const int DeleteMenuX = 0x5C;
    private const int DeleteMenuY = 0x47;
    private const int FirstSelectControl = 0x808;
    private const int SecondSelectControl = 0x809;
    private const int FirstIcon = 0x1794;
    private const int SecondIcon = 0x1795;

    /// <summary>The scroll position the keys and arrows keep, which the rows' scroll position takes from.</summary>
    // orig: word DS:038B (0 in the data segment's image); the roster's scroll position 37BA:0002 is set from it
    public short Page { get; set; }

    private PartsData Data => world.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    /// <summary>
    /// Opens the roster window for a party slot: the saved characters are listed, the window is made with its two icons, the ten rows are filled, the first character
    /// who is not in the party is selected and the window is drawn; with none to select a notice says so and the roster is left at once.
    /// </summary>
    /// <param name="slot">the party slot the roster adds to</param>
    // orig: sub_5E7C7 exe 0x53CB7 (slot): 3931:025B = slot, DS:0389 = 1, the entries allocated (sub_3FAB2 20 by 0x33; none: the notice "NO MEMORY" and the end),
    // 37BA:0000 = 0, sub_5E908 (20), the display hold, sub_29D26 (4), the window sub_6BCD2 (0xBD0, 0xA0000, sub_5EA68) with sub_79C49, the icons of the controls 0x808 and
    // 0x809 (sub_3AB5C: 0x1794, 0x1795), sub_5EFD4 for the rows 0 to 9, sub_5E6D0, the paint callback (sub_36C07, sub_5E6B0), sub_364D8, sub_284FD (1), sub_6C103 (0x11771)
    // and, when the selected row is -1, the notice DS:0397 ([NoCharacters]) and sub_5F488
    // C: the scroll position 37BA:0002 and DS:038B keep their values from the last time
    // DIVERGENCE: the entries are allocated with the roster, so the allocation cannot fail
    public void Open(int slot)
    {
        world.Inventory.State.SelectedActor = (short)slot;
        roster.Mode = 1;
        roster.Selected = 0;
        roster.Build(CharacterRoster.Capacity);
        screen.Hold();
        screen.OpenWindow();
        screen.SetControlIcon(FirstSelectControl, FirstIcon);
        screen.SetControlIcon(SecondSelectControl, SecondIcon);
        ShowRows();
        roster.SelectFirstOutsideParty();
        screen.SetPaintCallback();
        screen.RedrawWindow();
        screen.Refresh(1);
        world.ItemUse.Presentation.SetPrompt(GuiCursorResource.Default, 1);
        if (roster.Selected == -1)
        {
            NothingToChoose();
        }
    }

    /// <summary>
    /// The window's message handler: a key moves the selection or presses ADD or EXIT, a control press does what its button is for, and any other message is not
    /// the roster's.
    /// </summary>
    /// <param name="message">the GUI message: the event in word 0, the control in word 1 and the BIOS key in word 6</param>
    /// <returns>0 for a message of a control press or a key, -1 for any other</returns>
    // orig: sub_5EA68 exe 0x53F58 (message): the event 6 (a key) looks the key word up in the table cs:0914 (escape, enter, up, down), the event 2 (a control)
    // the control id in cs:08D0 (0x809, 0x80A, 0x80B..0x814, 0x82D, 0x82E, 0x831, 0x284A, 0x284B); a key or control not in its table does nothing and answers 0; any other event
    // answers 0xFFFF
    public int Handle(GuiMessage message)
    {
        switch (message.Event)
        {
            case GuiEvent.Key:
                Key(message.KeyWord);
                return 0;
            case GuiEvent.Control:
                Control(message.ControlId);
                return 0;
            default:
                return -1;
        }
    }

    private void Key(int key)
    {
        switch (key)
        {
            case BiosKey.Escape:
                Exit();
                break;
            case BiosKey.Enter:
                Add();
                break;
            case BiosKey.Up:
                MoveUp();
                break;
            case BiosKey.Down:
                MoveDown();
                break;
        }
    }

    private void Control(int control)
    {
        switch (control)
        {
            case AddControl:
                Add();
                break;
            case ExitControl:
                Exit();
                break;
            case >= CharacterRoster.FirstRowControl and <= LastRowControl:
                Choose(control);
                break;
            case PageUpControl or PageUpArrow:
                ScrollPage(-PageSize);
                break;
            case PageDownControl or PageDownArrow:
                ScrollPage(PageSize);
                break;
            case DeleteControl:
                Delete();
                break;
        }
    }

    // the key to the next row down: past the last saved character the list wraps to the top, a row whose character is in the party is passed over, and the tenth row
    // scrolls the list by a page
    // orig: sub_5EA68, the key 0x5000 (cs 0x40): while the selected row plus the scroll position is not below the count less one the list wraps (cs 0x168); a row not in
    // the party (sub_5F0A3) is released (state 5); below the ninth row the next is taken, and one in the party is passed over, else it is pressed (state 4), chosen (sub_5F0E3)
    // and sub_284FD (1); at the ninth row DS:038B grows by 10, is cut to the count less 10 (and to 0), the scroll position takes it, the row is the old position less the new
    // scroll position less 1, the rows are refreshed (sub_5EFD4 0 to 9), sub_5E6D0 and sub_284FD (1)
    private void MoveDown()
    {
        while (true)
        {
            if (roster.Selected + roster.Top >= roster.Count - 1)
            {
                FromTheTop();
                return;
            }
            ReleaseSelected();
            if (roster.Selected < LastRow)
            {
                roster.Selected++;
                if (roster.IsInParty(roster.Selected))
                {
                    continue;
                }
                PressSelected();
                screen.Refresh(1);
                return;
            }
            var position = roster.Selected + roster.Top;
            Page += PageSize;
            if (roster.Count - PageSize < Page)
            {
                Page = (short)(roster.Count - PageSize);
                if (Page < 0)
                {
                    Page = 0;
                }
            }
            roster.Top = Page;
            roster.Selected = (short)(position - roster.Top - 1);
            ShowRows();
            roster.SelectFirstOutsideParty();
            screen.Refresh(1);
            return;
        }
    }

    // orig: sub_5EA68, the key 0x4800 (cs 0x19D): the first row of the first page wraps to the top (cs 0x168); a row not in the party is released; above the first row the
    // row before is taken, and one in the party is passed over, else it is pressed, chosen and sub_284FD (1); at the first row DS:038B shrinks by 10 (not below 0), the scroll
    // position takes it, the row is the old position less the new scroll position plus 1, the rows are refreshed, sub_5E6D0 and sub_284FD (1)
    private void MoveUp()
    {
        while (true)
        {
            if (roster.Top + roster.Selected == 0)
            {
                FromTheTop();
                return;
            }
            ReleaseSelected();
            if (roster.Selected > 0)
            {
                roster.Selected--;
                if (roster.IsInParty(roster.Selected))
                {
                    continue;
                }
                PressSelected();
                screen.Refresh(1);
                return;
            }
            var position = roster.Selected + roster.Top;
            Page -= PageSize;
            if (Page < 0)
            {
                Page = 0;
            }
            roster.Top = Page;
            roster.Selected = (short)(position - roster.Top + 1);
            ShowRows();
            roster.SelectFirstOutsideParty();
            screen.Refresh(1);
            return;
        }
    }

    // orig: sub_5EA68 cs 0x168: the selected row and the scroll position are zeroed (DS:038B is left), the rows refreshed, sub_5E6D0 and sub_284FD (1)
    private void FromTheTop()
    {
        roster.Selected = 0;
        roster.Top = 0;
        ShowRows();
        roster.SelectFirstOutsideParty();
        screen.Refresh(1);
    }

    // orig: sub_5EA68, the controls 0x82D and 0x284A (cs 0x2CB) and 0x82E and 0x284B (cs 0x301): DS:038B changes by a page (up: not below 0; down: cut to the count less 10,
    // and to 0), the scroll position takes it, the rows are refreshed and sub_5E6D0 selects again; there is no sub_284FD (1) here
    private void ScrollPage(int delta)
    {
        Page += (short)delta;
        if (delta < 0 ? Page < 0 : roster.Count - PageSize < Page)
        {
            Page = delta < 0 ? (short)0 : (short)Math.Max(roster.Count - PageSize, 0);
        }
        roster.Top = Page;
        ShowRows();
        roster.SelectFirstOutsideParty();
    }

    // orig: sub_5EA68, the row controls (cs 0x347): the old selected row's button is released (state 5, the control 0x80B + the row, the exit button for -1), the pressed
    // button gets state 4, the row is its control less 0x80B, sub_5F0E3 chooses it and sub_284FD (1)
    private void Choose(int control)
    {
        screen.ControlState((short)(roster.Selected + CharacterRoster.FirstRowControl), GuiButtonState.Release);
        screen.ControlState(control, GuiButtonState.Press);
        roster.Selected = (short)(control - CharacterRoster.FirstRowControl);
        roster.Choose(roster.Selected);
        screen.Refresh(1);
    }

    // orig: sub_5EA68, the key 0x1C0D and the control 0x809 (cs 0x3B4): no selected row (-1): the notice DS:0397 and sub_5F488; else the button is pressed (state 4),
    // sub_284FD (1), sub_5F142, the pause sub_70F38 (15), the button released (state 5), sub_284FD (1) and sub_5F488
    private void Add()
    {
        if (roster.Selected == -1)
        {
            NothingToChoose();
            return;
        }
        screen.ControlState(AddControl, GuiButtonState.Press);
        screen.Refresh(1);
        add.Add();
        screen.Delay(Pause);
        screen.ControlState(AddControl, GuiButtonState.Release);
        screen.Refresh(1);
        screen.Leave();
    }

    // orig: sub_5EA68, the escape key and the control 0x80A (cs 0x4B8): the button is pressed (state 4), sub_284FD (1), the pause (15), released (state 5), sub_284FD (1) and
    // sub_5F488
    private void Exit()
    {
        screen.ControlState(ExitControl, GuiButtonState.Press);
        screen.Refresh(1);
        screen.Delay(Pause);
        screen.ControlState(ExitControl, GuiButtonState.Release);
        screen.Refresh(1);
        screen.Leave();
    }

    // orig: sub_5EA68, the control 0x831 (cs 0x40B): the button is pressed, sub_284FD (1), the button menu 41B4:0025 (0x5C, 0x47, 1, DS:03B2 [DeletePerson], DS:03C6
    // "YES", DS:03CA "NO", DS:03CD "CANCEL"); the answer 1 deletes the saved character (sub_5F5D1), lists them again (sub_5E908 20), refreshes the rows and selects again
    // (sub_5E6D0); the button is released, the window drawn (sub_364D8), sub_284FD (1); no row left (-1): the notice and sub_5F488
    private void Delete()
    {
        screen.ControlState(DeleteControl, GuiButtonState.Press);
        screen.Refresh(1);
        if (screen.ButtonMenu(DeleteMenuX, DeleteMenuY, true, Data.Text(DeleteTitle), [Data.Text(Yes), Data.Text(No), Data.Text(Cancel)]) == 1)
        {
            roster.DeleteSaved();
            roster.Build(CharacterRoster.Capacity);
            ShowRows();
            roster.SelectFirstOutsideParty();
        }
        screen.ControlState(DeleteControl, GuiButtonState.Release);
        screen.RedrawWindow();
        screen.Refresh(1);
        if (roster.Selected == -1)
        {
            NothingToChoose();
        }
    }

    private void ShowRows()
    {
        for (var row = 0; row <= LastRow; row++)
        {
            roster.ShowRow(row);
        }
    }

    // the selected row's button is released unless its character is in the party
    private void ReleaseSelected()
    {
        if (!roster.IsInParty(roster.Selected))
        {
            screen.ControlState((short)(roster.Selected + CharacterRoster.FirstRowControl), GuiButtonState.Release);
        }
    }

    // the selected row's button is pressed and the row chosen
    private void PressSelected()
    {
        screen.ControlState((short)(roster.Selected + CharacterRoster.FirstRowControl), GuiButtonState.Press);
        roster.Choose(roster.Selected);
    }

    // orig: the notice DS:0397 (sub_5FCAE) and sub_5F488
    private void NothingToChoose()
    {
        world.Notice(Data.Text(NoCharacters));
        screen.Leave();
    }
}
