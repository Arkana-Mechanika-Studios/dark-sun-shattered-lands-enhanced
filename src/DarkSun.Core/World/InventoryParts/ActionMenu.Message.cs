using System.Buffers.Binary;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Inventory;

// The message callback of the object action menu.
public sealed partial class ActionMenu
{
    // the geometry of the row of three buttons: the first button's left edge and the row's top for each menu, the buttons' pitch and size
    private const int CreatureLeft = 3;
    private const int ItemLeft = 0xD;
    private const int CreatureTop = 0x3B;
    private const int ItemTop = 0x3E;
    private const int ButtonPitch = 0x14;
    private const int ButtonSize = 0xF;

    // the colours of the lines of the list of who can use the item, and its first line's place
    private const int ListForeground = 0x81;
    private const int ListBackground = 0x96;
    private const int ListLeft = 0xD;
    private const int ListTop = 0xB;
    private const int ListStep = 8;

    private const int ModeWord = 6;
    private const int ClassMask = 0x10;
    private const int MemberMask = 0x12;
    private const int ControlTagCount = 8;
    private const int FirstControl = 0x3BC5;

    /// <summary>
    /// The window's message callback. A close request takes the menu away and answers -1. The pointer on the body control: entering gives the window's caption its default text;
    /// the press and right press close the menu once it has been armed by the arming actions; the motion over one of the three buttons gives the caption that button's text. A click on a
    /// button talks (centring the view on the object first), uses, takes, or turns the item's panel into the list of who can use it. Every message but the close request ends with the answer 0.
    /// </summary>
    /// <param name="message">the GUI message: the event in word 0, the control in word 1, the action in word 2 and the pointer in words 6 and 7</param>
    /// <returns>-1 for a close request, else 0</returns>
    // orig: sub_691F7 exe 0x5F2B7 (a0 the 24-byte message; the jump tables at overlay offsets 0xB69 (the controls 0x3BC5..0x3BCC) and 0xB79 (the actions 2, 4, 0x20, 0x40, 0x80, 0x100) read from
    // the executable); event 1: sub_691A0 (ActionWindow.Close) and the answer 0xFFFF; event 5 on the control 0x3B60: the actions 0x40 and 0x100 set DS:9CDC, the actions 0x20 and 0x80 and those
    // two go on when DS:9CDC is set: sub_691A0, sub_39A8E, then, as the original goes on into the next case, the caption of 0x3BCD (a creature) or 0x3BC8 as for the action 2: DS:0858 /
    // DS:0861; the action 4: the control's rectangle (sub_3B0F1) must hold the pointer less the window's corner (sub_79212), the pointer's row must lie in [top, top + 0xF) (top 0x3B for a
    // creature, 0x3E for an item) and the button di of 0, 1, 2 whose [left + 0x14 * di, + 0xF) holds the pointer sets the caption (a creature: 0x3BCD, the texts DS:0848 + 4 * di, the
    // input mode 4; an item: 0x3BC8, the third text DS:0866 for a container, the input mode 6) and redraws that button (sub_357AE with 'BUTN' and sub_3A5F6, mode 0); event 2 on the controls
    // 0x3BC5 / 0x3BCA (talk), 0x3BC6 / 0x3BCB (use), 0x3BC7 / 0x3BCC (take) and 0x3BC8 (the description toggle), the others none; the end is sub_29325 and the answer 0
    // C: the pointer's coordinates are unsigned words less the window's corner; the row and button tests are unsigned
    // C: the arming actions fall through the press actions and these through the caption of the action 2, as in the original (no break)
    // UNCERTAIN: that the caption set after the menu was taken away does nothing (the original's window pointer is null then and sub_357AE answers a null pointer for it)
    // UNCERTAIN: the colours 0x81 and 0x96 of the list are the foreground and the background in that order
    // DIVERGENCE: sub_29325 flushes the keyboard queue (sub_3FCAD); the host's event queue is not touched. The hold counter (ds_clear_pair_and_increment_0bb8) is the host's
    public int Message(GuiMessage message)
    {
        switch (message.Event)
        {
            case GuiEvent.Close:
                _world.ActionWindow.Close();
                return -1;
            case GuiEvent.Five:
                if (message.ControlId == BodyControl)
                {
                    Body(message);
                }
                break;
            case GuiEvent.Control:
                Click(message.ControlId);
                break;
        }
        _services.Screen.Input.FlushInput();
        return 0;
    }

    // the pointer on the body control
    private void Body(GuiMessage message)
    {
        switch (message[2])
        {
            case GuiPointerAction.Press:
            case GuiPointerAction.RightPress:
                _world.SpellWindow.GroupPictureArmed = true;
                Pressed();
                break;
            case GuiPointerAction.Release:
            case GuiPointerAction.RightRelease:
                Pressed();
                break;
            case GuiPointerAction.Enter:
                Caption();
                break;
            case GuiPointerAction.Leave:
                Hover(message);
                break;
        }
    }

    // a press: the menu is taken away once it has been armed (and the caption is then set on a window that is gone)
    private void Pressed()
    {
        if (!_world.SpellWindow.GroupPictureArmed)
        {
            return;
        }
        _world.ActionWindow.Close();
        _services.Screen.Gui.RefreshDisplay();
        Caption();
    }

    // the caption the window starts with: the creature menu's or the item menu's
    private void Caption()
    {
        if (Window is null)
        {
            return;
        }
        if (Entry(_world.ActionWindow.Target).Kind == CreatureKind)
        {
            Label(CreatureCaption, Data.Text(CreatureText));
        }
        else
        {
            Label(ItemCaption, Data.Text(ItemText));
        }
    }

    // the pointer moves over the body: the button it is over gives the caption its text
    private void Hover(GuiMessage message)
    {
        if (Window is not { } window)
        {
            return;
        }
        window.Controls.GetRectangle(BodyControl, out var area);
        var x = (ushort)(message[ModeWord] - window.X);
        var y = (ushort)(message[ModeWord + 1] - window.Y);
        if (!GuiGeometry.InRectangle(area.Left, area.Top, area.Right, area.Bottom, x, y))
        {
            return;
        }
        var creature = Entry(_world.ActionWindow.Target).Kind == CreatureKind;
        var left = creature ? CreatureLeft : ItemLeft;
        var top = creature ? CreatureTop : ItemTop;
        if (y < top || top + ButtonSize <= y)
        {
            return;
        }
        for (var button = 0; button < Buttons; button++)
        {
            var from = left + button * ButtonPitch;
            if (from > x || from + ButtonSize <= x)
            {
                continue;
            }
            if (creature)
            {
                _services.Screen.SetInputMode(CreatureMode);
                Label(CreatureCaption, ButtonCaption(button));
                _services.Screen.Gui.DrawButton(window.Controls, CreatureCaption, 0);
            }
            else
            {
                _services.Screen.SetInputMode(ItemMode);
                Label(ItemCaption, button == 2 && IsContainer(_world.ActionWindow.Target) ? Data.Text(OpenText) : ButtonCaption(button));
                _services.Screen.Gui.DrawButton(window.Controls, ItemCaption, 0);
            }
        }
    }

    // a control of the buttons was clicked
    private void Click(int control)
    {
        if ((ushort)(control - FirstControl) >= ControlTagCount)
        {
            return;
        }
        switch (control)
        {
            case ItemTalk:
            case CreatureTalk:
                Talk();
                break;
            case ItemUseButton:
            case CreatureUse:
                Use();
                break;
            case ItemTake:
            case CreatureTake:
                Take();
                break;
            case ItemCaption:
                Toggle();
                break;
        }
    }

    private void Talk()
    {
        var handle = _world.ActionWindow.Target;
        _world.ActionWindow.Close();
        _services.CenterOn(handle, 1);
        _services.Talk(Actor, handle);
    }

    private void Use()
    {
        var handle = _world.ActionWindow.Target;
        _world.ActionWindow.Close();
        _services.Screen.Gui.RefreshDisplay();
        UseActor(Actor, handle);
        if (IsContainer(handle))
        {
            OpenContainer(handle);
        }
    }

    private void Take()
    {
        var world = _world;
        var handle = world.ActionWindow.Target;
        world.ActionWindow.Close();
        _services.Screen.Gui.RefreshDisplay();
        if ((ushort)handle < ObjectStore.NoObject)
        {
            if (world.ItemTrade.HasHeldItem)
            {
                var record = world.Actors.RecordBytes(handle);
                Dispatch(BinaryPrimitives.ReadUInt16LittleEndian(record[9..]), BinaryPrimitives.ReadUInt16LittleEndian(record[11..]), handle);
            }
            else
            {
                PickUp(handle);
            }
        }
        if (!world.ItemTrade.HasHeldItem)
        {
            return;
        }
        world.Engine.Input.Set(PickUpMode);
        _services.Screen.SelectCursor(world.Containers.HeldIcon(), 0);
        world.ItemUse.Services.PutDownHeld(Actor, State.HeldOwner);
    }

    // the item's panel and the list of who can use the item take the window's place by turns
    private void Toggle()
    {
        var world = _world;
        world.ItemUse.DetailsToggle = (short)(world.ItemUse.DetailsToggle == 0 ? 1 : 0);
        if (Window is not { } window)
        {
            return;
        }
        _services.Screen.Gui.ShowWindow(window);
        DrawContent();
        _services.Screen.Display.Present();
    }

    /// <summary>
    /// Draws what the window shows into it after the window itself was drawn: a creature's look, an item's panel or the list of who can use the item. The window's own redraw (the
    /// host redraws the open windows over each scene pass) paints the frame, the pictures and the buttons only, so the host calls this after it.
    /// </summary>
    // orig: the contents sub_68C10 draws once (sub_69B2C, 4324:002A) and sub_691F7 draws on the toggle; the original's window keeps them on the screen (the scene is suspended and nothing is
    // redrawn), the host redraws the scene and the windows on each pass, so the contents are drawn again
    public void Redraw()
    {
        if (Window is not null)
        {
            DrawContent();
        }
    }

    // the window's contents: the creature's look, the item's panel, or the list of who can use the item (the toggle's other state)
    private void DrawContent()
    {
        var world = _world;
        var canvas = world.ActionWindow.Window!;
        var (kind, item) = Entry(world.ActionWindow.Target);
        if (kind == CreatureKind)
        {
            _services.DrawCreatureLook(canvas, world.ActionWindow.Target);
            return;
        }
        if (world.ItemUse.DetailsToggle != 0)
        {
            _services.DrawItemPanel(canvas, item);
            return;
        }
        var y = ListTop;
        canvas.DrawText(Data.Text(UseableText), ListLeft, y, ListForeground, ListBackground);
        y += ListStep;
        var template = (ushort)CombatRecords.Word(world.CombatRecords.Item(item), CombatRecords.ItemType);
        var count = 0;
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            // DIVERGENCE: a template past the pool (the original reads past it) lets no one use the item
            var classes = template < ObjectStore.NoObject ? CombatRecords.Word(world.CombatRecords.Template(template), ClassMask) : 0;
            if ((classes & CombatRecords.Word(world.CombatRecords.Character(member), MemberMask)) == 0)
            {
                continue;
            }
            count++;
            canvas.DrawText(GameText.CString(world.CombatRecords.Combatant(member).Slice(CombatRecords.NameOffset, CombatRecords.NameFieldLength)), ListLeft, y, ListForeground, ListBackground);
            y += ListStep;
        }
        if (count == 0)
        {
            canvas.DrawText(Data.Text(NoClassText), ListLeft, y, ListForeground, ListBackground);
        }
    }
}
