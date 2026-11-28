using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.Text;

namespace DarkSun.Presentation.Gui;

// The script text window, part: the menu window's and the input dialog's callbacks.
public sealed partial class GuiTextWindow
{
    // ---------------------------------------------------------------- the menu window's callback

    /// <summary>The menu window's message callback and global handler: the item buttons and keys choose, the paging arrows page the menu, the text arrows and keys scroll the text.</summary>
    // orig: sub_85A5A exe 0x7D9BA: the event 1 (DS:11DA = 0, answer -1); the event 2 with the controls 0x81C.. (an item), 0x82D / 0x82E (five lines of the text up / down), 0x82F / 0x830 (the menu a page up /
    // down: DS:1F0B moves by five, DS:5502 follows, the arrows 0x830 and 0x82F are set and the labels drawn again); the event 6 with 1 to 5 (item 1 to 5, answer -1), Y and N (item 1 and 2 when the title is
    // [AnswerYesNo]), the up and down keys (a page of the menu when there are more than five items, else a line of the text), the page keys (five lines of the text); the end: sub_29325 and the answer
    public int MenuMessage(GuiMessage message)
    {
        var answer = 0;
        switch (message.Event)
        {
            case GuiEvent.Close:
                CloseRequested = true;
                return -1;
            case GuiEvent.Control:
                var control = message.ControlId;
                if (control is >= FirstItem and <= FirstItem + 5)
                {
                    Select(control - FirstItem, pressed: false);
                }
                else if (control == ScrollUp && TextBoxOf() is { } up)
                {
                    ScrollTextUp(_text!, up, PageLines);
                }
                else if (control == ScrollDown && TextBoxOf() is { } down)
                {
                    ScrollTextDown(_text!, down, PageLines);
                }
                else if (control == PageUp)
                {
                    Page(-1);
                }
                else if (control == PageDown)
                {
                    Page(1);
                }
                break;
            case GuiEvent.Key:
                answer = MenuKey(message.KeyWord);
                break;
        }
        _stack.Input.FlushInput();
        return answer;
    }

    private GuiEbox? TextBoxOf() => _text?.FindEbox(TextBox, _stack.Errors);

    private int MenuKey(int word)
    {
        var state = State;
        var paged = state.Items.Count > TextWindow.VisibleItems;
        switch (word)
        {
            // the keys 1 to 5 choose that menu item: the high byte is the key's scan code, 2 for the key 1
            case BiosKey.One or BiosKey.Two or BiosKey.Three or BiosKey.Four or KeyFive:
                Select((word >> 8) - 2, pressed: true);
                return -1;
            case WordY or WordLowerY when state.IsYesNo:
                Select(0, pressed: true);
                return -1;
            case WordN or WordLowerN when state.IsYesNo:
                Select(1, pressed: true);
                return -1;
            case BiosKey.Down when paged:
                Page(1);
                break;
            case BiosKey.Down or BiosKey.PageDown:
                if (TextBoxOf() is { } down && _text is { } downWindow)
                {
                    ScrollTextDown(downWindow, down, word == BiosKey.Down ? LineStep : PageLines);
                }
                break;
            case BiosKey.Up when paged:
                Page(-1);
                break;
            case BiosKey.Up or BiosKey.PageUp:
                if (TextBoxOf() is { } up && _text is { } upWindow)
                {
                    ScrollTextUp(upWindow, up, word == BiosKey.Up ? LineStep : PageLines);
                }
                break;
        }
        return 0;
    }

    // an item is chosen when it is one of the shown items; a key presses its button first
    private void Select(int slot, bool pressed)
    {
        var state = State;
        if (slot + state.MenuTop >= state.Items.Count || _menu is not { } menu)
        {
            return;
        }
        if (pressed)
        {
            ButtonState(menu, FirstItem + slot, GuiButtonState.Press);
        }
        Selected = slot;
    }

    // the paging arrows: the position moves by five, the arrows follow and the labels are drawn again
    private void Page(int direction)
    {
        if (_menu is not { } menu)
        {
            return;
        }
        var state = State;
        state.PageMenu(direction);
        ButtonState(menu, PageDown, state.Items.Count - TextWindow.VisibleItems > state.MenuPage ? GuiButtonState.Enable : GuiButtonState.Disable);
        ButtonState(menu, PageUp, state.MenuTop == 0 ? GuiButtonState.Disable : GuiButtonState.Enable);
        MenuPaint();
    }

    // ---------------------------------------------------------------- the input dialog's callback

    private Func<GuiMessage, int> DialogMessage() => message => DialogCallback().Handle(message);

    private StringDialogCallback DialogCallback()
    {
        var window = _dialog ?? throw new InvalidOperationException("The input dialog is not open.");
        return new StringDialogCallback(() => DialogAccepted = true, _stack.Inventory.StringDialog(window, message => _text is null ? 0 : TextMessage(message)));
    }
}
