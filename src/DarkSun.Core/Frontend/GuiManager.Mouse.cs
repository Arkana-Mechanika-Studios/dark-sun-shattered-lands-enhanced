namespace DarkSun.Core.Frontend;

// The mouse event: what is under the pointer, the cursor, the notifications to the controls that were left and entered, presses and releases.
public sealed partial class GuiManager
{
    private const int PacketWords = 7;
    private const ushort PressMask = 2;
    private const ushort ReleaseMask = 4;
    private const ushort RightPressMask = 8;
    private const ushort RightReleaseMask = 0x10;
    private const ushort MoveMask = 8;
    private const ushort InertButtonStatus = GuiControls.InertStatus;

    /// <summary>
    /// Resolves the handler a control's user field designates (the field at +0x62 of an AFPM record holds a far pointer in the original); null when the control has none. The notifications
    /// of the mouse event go through it.
    /// </summary>
    // orig: the dword at +0x62 of the AFPM control record (GuiControlRecord.UserData), called by sub_39220 (GuiNotifications.Send)
    public Func<GuiControlRecord, Action<GuiMessage>?>? NotificationHandlers { get; set; }

    /// <summary>
    /// Handles a mouse packet. The pointer position becomes the mouse position and the object under it is looked up; an AFPM control that is being dragged (the pointer state holds a hover
    /// id) moves the cursor by its offsets (kind 1 snaps the position to the 8-pixel grid, kind 2 asks the control's callback), otherwise the cursor goes to the pointer. The cursor is
    /// erased, the object that was under the pointer is drawn normally and the new one highlighted, and the controls that were left and entered are told. A press stores the object
    /// pressed; a release activates the window and acts on the object: a menu entry is selected, a text box is clicked, a button toggles and reports its id, an AFPM control is told.
    /// </summary>
    /// <param name="packet">the mouse packet (the poll's raw words): word 3 is the x, word 4 the y and word 6 the event bits (2 left press, 4 left release, 8 right press, 0x10 right release)</param>
    /// <returns>the id of the button released, the command of the menu entry selected, 0 for nothing, or -1 when a callback, a toggle or a text box click failed</returns>
    // orig: AFPM control event handler sub_38D14 exe 0x2E114 asm (two tag tables at 28D1:0504 and 28D1:04EC and their jump tables); tests: GuiManagerMouseTests
    // C: the busy word (DS:3CD6) is 1 during the work and 0 at every exit. The previous tag, object, entry and window are kept for the notifications. The drag block runs only when the object
    // is an AFPM control and the pointer state's hover id is not 0; with it the position is (mouse - the control's inner left + its drag offset, mouse - inner top + offset); the second
    // look-up decides the cursor: when it finds the same object or the same entry, the cursor is the (snapped or called-back) position less the offset plus the inner left and top, otherwise
    // the mouse. The notifications go to the previous object with mask 8 (always), and with masks 4 (left) and 2 (entered, to the new object) when the object changed. A press (bits 2 or 8) on
    // a button stores it and calls the toggle with 0 (which does nothing), on an AFPM control sends 0x100 (right) and 0x40 (left); a release (bits 4 or 0x10) activates the pointer window,
    // then: MENU selects the entry, EBOX that can take the keyboard is clicked (a failure is -1), BUTN that is the pressed button and not inert toggles (a failure is -1), takes the toggle
    // word (0 for checked) and returns its id, AFPM sends 0x80 (right) and 0x20 (left). The press cells are cleared and the key target set to the pointer window after a release (not when the
    // release found nothing under the pointer, or on a failure).
    // DIVERGENCE: the notifications reach controls through NotificationHandlers (the +0x62 field is a far pointer in the original); the extra dword of a notification is the window's id (a far
    // pointer in the original). The font-selection pair around the drag callback (sub_3591B / sub_358F3) is the per-renderer font selection (replaced.csv).
    public int HandleMouse(ReadOnlySpan<ushort> packet)
    {
        if (packet.Length < PacketWords)
        {
            throw new ArgumentException($"A mouse packet has {PacketWords} words.", nameof(packet));
        }
        var cursor = Services.Cursor;
        Interaction.DisplayLocked = 1;
        var x = (short)packet[3];
        var y = (short)packet[4];
        var bits = packet[6];
        var result = 0;
        cursor.MouseX = x;
        cursor.MouseY = y;
        var oldTag = Interaction.TargetTag;
        var oldTarget = Interaction.Target;
        var oldIndex = Interaction.Index;
        var oldWindow = Interaction.HitWindow;
        FindUnderPoint(x, y, out var target, out var targetIndex);
        short cursorX = x, cursorY = y;
        if (target is GuiControlRecord { Tag: GuiControlTag.Apfm } afpm && Services.Pointer.HoverId != 0)
        {
            int adjustedX = (short)(x - afpm.Inner.Left + afpm.DragOffsetX);
            int adjustedY = (short)(y - afpm.Inner.Top + afpm.DragOffsetY);
            int dragX = x, dragY = y;
            var failed = false;
            switch (afpm.HoverId)
            {
                case 1:
                    failed = GuiCoordinates.SnapToGrid(adjustedX, adjustedY, out dragX, out dragY) != 0;
                    break;
                case 2:
                    failed = afpm.DragCallback is { } callback && callback(adjustedX, adjustedY, ref dragX, ref dragY) != 0;
                    break;
            }
            if (failed)
            {
                Interaction.DisplayLocked = 0;
                return -1;
            }
            FindUnderPoint(x, y, out var again, out var againIndex);
            if (SameObject(again, target) || againIndex == targetIndex)
            {
                cursorX = (short)(dragX - afpm.DragOffsetX + afpm.Inner.Left);
                cursorY = (short)(dragY - afpm.DragOffsetY + afpm.Inner.Top);
            }
        }
        cursor.X = cursorX;
        cursor.Y = cursorY;
        if (cursor.PageFlipping == 0 || cursor.ShownPage == cursor.WorkPage)
        {
            cursor.Erase();
        }
        else
        {
            cursor.RepaintPageFlipped();
        }
        if (!SameObject(Interaction.Target, target) || Interaction.Index != targetIndex)
        {
            RedrawHovered(0);
        }
        Interaction.Target = target;
        Interaction.Index = (short)targetIndex;
        Interaction.TargetTag = target is null ? null : TagOf(target);
        if ((Interaction.Target is not null || Interaction.Index != NoEntry) && (!SameObject(Interaction.Target, oldTarget) || Interaction.Index != oldIndex))
        {
            RedrawHovered(1);
        }
        Services.Pointer.SelectFocus(Interaction.Target is GuiControlRecord focus ? Live(focus) : null, x, y);
        if (cursor.PageFlipping == 0 || cursor.ShownPage == cursor.WorkPage)
        {
            cursor.Draw();
        }
        Interaction.DisplayLocked = 0;
        Notify(oldTag, oldTarget, oldWindow, MoveMask, packet);
        if (!SameObject(oldTarget, Interaction.Target))
        {
            Notify(oldTag, oldTarget, oldWindow, GuiPointerAction.Leave, packet);
            Notify(Interaction.TargetTag, Interaction.Target, Interaction.HitWindow, GuiPointerAction.Enter, packet);
        }
        if (((bits & PressMask) != 0 || (bits & RightPressMask) != 0) && Interaction.Target is { } pressed)
        {
            if (PressOn(pressed, bits, packet) != 0)
            {
                return -1;
            }
        }
        if ((bits & ReleaseMask) == 0 && (bits & RightReleaseMask) == 0)
        {
            return result;
        }
        ActivateWindow(Interaction.HitWindow);
        if (Interaction.Target is not { } released)
        {
            return result;
        }
        switch (released)
        {
            case GuiMenu menu:
                result = SelectMenuItem(menu, Interaction.Index);
                break;
            case GuiEbox box:
                if ((box.Flags & GuiEbox.SelectableFlag) != 0
                    && box.Click(cursor.MouseX, cursor.MouseY, Services.Font, Draw, Services.Highlight, cursor.Page, Services.Errors) != 0)
                {
                    return -1;
                }
                break;
            case GuiControlRecord { Tag: GuiControlTag.Button } button:
                if (SameObject(Interaction.PressedButton, Interaction.Target) && Interaction.PressedButtonIndex == Interaction.Index
                    && (Live(button).Status & InertButtonStatus) == 0)
                {
                    var live = Live(button);
                    if (ToggleButton(live, 1) != 0)
                    {
                        return -1;
                    }
                    live = Live(live);
                    result = live.Id;
                    Interaction.ButtonToggleResult = (short)((live.Flags & GuiControls.CheckedFlag) != 0 ? 0 : 1);
                }
                break;
            case GuiControlRecord { Tag: GuiControlTag.Apfm } control:
                if ((bits & RightReleaseMask) != 0)
                {
                    Notify(Interaction.TargetTag, control, Interaction.HitWindow, GuiPointerAction.RightRelease, packet);
                }
                if ((bits & ReleaseMask) != 0)
                {
                    Notify(Interaction.TargetTag, control, Interaction.HitWindow, GuiPointerAction.Release, packet);
                }
                break;
        }
        Interaction.PressWindow = null;
        Interaction.PressTarget = null;
        Interaction.PressTag = null;
        Interaction.PressIndex = NoEntry;
        Services.KeyTarget.Window = Interaction.HitWindow;
        return result;
    }

    // a press on the object under the pointer: the cells are stored, a button remembers itself and toggles with 0, an AFPM control is told; nonzero when the toggle failed
    private int PressOn(object pressed, ushort bits, ReadOnlySpan<ushort> packet)
    {
        Interaction.PressWindow = Interaction.HitWindow;
        Interaction.PressTarget = pressed;
        Interaction.PressTag = TagOf(pressed);
        Interaction.PressIndex = Interaction.Index;
        switch (pressed)
        {
            case GuiControlRecord { Tag: GuiControlTag.Button } button:
                Interaction.PressedButton = pressed;
                Interaction.PressedButtonIndex = Interaction.Index;
                return ToggleButton(Live(button), 0);
            case GuiControlRecord { Tag: GuiControlTag.Apfm } control:
                if ((bits & RightPressMask) != 0)
                {
                    Notify(Interaction.TargetTag, control, Interaction.HitWindow, GuiPointerAction.RightPress, packet);
                }
                if ((bits & PressMask) != 0)
                {
                    Notify(Interaction.TargetTag, control, Interaction.HitWindow, GuiPointerAction.Press, packet);
                }
                break;
        }
        return 0;
    }

    // the toggle of a button (GuiControls.ToggleOnRelease) in the controls of its window, drawn through the frame painter
    private int ToggleButton(GuiControlRecord button, int argument) =>
        button.Callback is GuiOpenWindow window ? window.Controls.ToggleOnRelease(button, argument, Draw.Cursor, new FramePainter(window.Controls, Draw)) : 0;

    // a notification to a control: the previous or new object, as the handler of its record takes it; only AFPM controls take them
    private void Notify(string? tag, object? control, GuiOpenWindow? window, ushort mask, ReadOnlySpan<ushort> packet)
    {
        if (control is GuiControlRecord record && tag is not null)
        {
            var live = Live(record);
            GuiNotifications.Send(tag, live, window?.Id ?? 0, mask, packet[..PacketWords], NotificationHandlers?.Invoke(live));
        }
    }

    // the tag of an object as the first dword of its record gives it
    private static string TagOf(object target) => target switch
    {
        GuiControlRecord record => record.Tag,
        GuiMenu => GuiControlTag.Menu,
        GuiEbox => GuiControlTag.Ebox,
        _ => GuiControlTag.Window,
    };
}
