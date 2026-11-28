namespace DarkSun.Core.Frontend;

/// <summary>One control of an open GUI window as the window's own record holds it: its tag and id, the rectangle, and the two words button states change.</summary>
/// <param name="Tag">the control's kind tag ("BUTN", "EBOX", ...)</param>
/// <param name="Flags">the word at +0x0C of the control record</param>
/// <param name="Status">the word at +0x58 of the control record</param>
/// <param name="UserData">the 32-bit field at +0x62 of an AFPM control record (set by <see cref="GuiControls.SetUserData"/>)</param>
/// <param name="Callback">the callback stored at +0x54 of the control record (the managed handler, not a far pointer)</param>
/// <param name="DrawFlags">the word at +0x0E of the control record (the draw routine's look flags: 1 frame, 2 inset panel, 4 and 8 the button looks, 0x10 caption)</param>
/// <param name="Caption">the 24-byte caption at +0x3C of the control record, one char per original byte, up to its first NUL (see <see cref="GuiControls.SetCaption"/>)</param>
/// <param name="Hotkey">the byte at +0x6C of the control record: the key that presses a button, 0 for none (see <see cref="GuiShortcuts.FindButtonHotkey"/>)</param>
/// <param name="BitmapId">the dword at +0x2C of the control record: the id of the control's background BMP resource, 0 for none (the widget initialiser sub_38591 loads it)</param>
/// <param name="Bitmap">the host bitmap the initialiser loaded for <paramref name="BitmapId"/> (the far pointer at +0x30), or null</param>
/// <param name="SecondBitmapId">the dword at +0x34: the id of a second BMP resource, 0 for none</param>
/// <param name="SecondBitmap">the host bitmap loaded for <paramref name="SecondBitmapId"/> (the far pointer at +0x38), or null</param>
/// <param name="Inner">the inner rectangle at +0x20..+0x26 of the control record (left, top, right, bottom, the inclusive edges): the area inside the frame and the inset panel, set by the draw routine <see cref="GuiControls.DrawFrame"/></param>
/// <param name="HoverId">the word at +0x66 of an AFPM control record: the id the control reports while the pointer is over it (see <see cref="GuiPointerState.SelectFocus"/>)</param>
/// <param name="HasHandlerPair">whether both dwords at +0x5A and +0x5E of an AFPM control record are set (see <see cref="GuiPointerState.SelectFocus"/>)</param>
/// <param name="Label">the button's label: the length byte at +0x6D and the characters from +0x6E (see <see cref="GuiControls.InitializeButton"/>)</param>
/// <param name="IconId">the dword at +0x64 of a button record: the id of the button's ICON resource, 0 for none</param>
/// <param name="Icon">the host bitmap loaded for <paramref name="IconId"/> (the far pointer at +0x68), or null</param>
/// <param name="IconX">the word at +0x5C: where the icon is drawn</param>
/// <param name="IconY">the word at +0x5E: where the icon is drawn</param>
/// <param name="LabelX">the word at +0x60: where the label is drawn</param>
/// <param name="LabelY">the word at +0x62: where the label is drawn</param>
/// <param name="DragOffsetX">the word at +0x68 of an AFPM control record: added to the pointer's position, less the control's inner left, while the control is dragged (see <see cref="GuiManager.HandleMouse"/>)</param>
/// <param name="DragOffsetY">the word at +0x6A of an AFPM control record: as <paramref name="DragOffsetX"/>, for the vertical position</param>
/// <param name="DragCallback">the callback at +0x70 of an AFPM control record: called for the drag of kind 2 with the adjusted position and two cells for the position to use</param>
/// <param name="RecordId">the word at +0x5A of a button record, which the hotkey lookup writes into the message (sub_3ADC8); null: the low word of <paramref name="Id"/>, the dword the entry carries at +8 (the window creation stores the same number in both for the buttons the game builds; the differential generates records where they differ)</param>
/// <param name="StoredRectangle">the four words at +0x10 of the record (left, top, right, bottom) when they are not just the position and the size (see <see cref="GuiControls.GetRectangle"/>, which copies them, answer 7 of the maintainers' notes (not published)); null: derived from <paramref name="Left"/>, <paramref name="Top"/>, <paramref name="Width"/> and <paramref name="Height"/></param>
// orig: the control record the window creation builds from WIND/BUTN (find_control sub_357AE exe 0x2ABAE compares its tag +4 and id +8; button_set_state
// sub_3A8EA exe 0x2FCEA changes +0x58 and +0x0C); the rectangle is the control resource's size at the template's position
public sealed record GuiControlRecord(string Tag, int Id, int Left, int Top, int Width, int Height, ushort Flags = 0, ushort Status = 0, uint UserData = 0, object? Callback = null, ushort DrawFlags = 0, string Caption = "", byte Hotkey = 0,
    uint BitmapId = 0, object? Bitmap = null, uint SecondBitmapId = 0, object? SecondBitmap = null, GuiRectangle Inner = default, int HoverId = 0, bool HasHandlerPair = false,
    string Label = "", uint IconId = 0, object? Icon = null, int IconX = 0, int IconY = 0, int LabelX = 0, int LabelY = 0, int DragOffsetX = 0, int DragOffsetY = 0,
    GuiDragCallback? DragCallback = null, GuiRectangle? StoredRectangle = null, ushort? RecordId = null)
{
    /// <summary>The four words at +0x10 as stored: the explicit ones, otherwise left, top, left + width - 1 and top + height - 1 (what the placement code stores).</summary>
    public GuiRectangle Rectangle => StoredRectangle ?? new GuiRectangle(Left, Top, Left + Width - 1, Top + Height - 1);

    /// <summary>Whether a point is inside the control.</summary>
    public bool Contains(int x, int y) => x >= Left && x < Left + Width && y >= Top && y < Top + Height;
}

/// <summary>
/// The controls of one open GUI window: <c>find_control</c> by tag and id, the six button states, and the control under a point. The host builds it from the
/// window template and the control resources (<c>GuiArt</c>); the front-end screens' rules use it through the window they own.
/// </summary>
// orig: sub_357AE exe 0x2ABAE (find_control(window, tag, id)); sub_3A8EA exe 0x2FCEA (button_set_state(window, id, state))
public sealed partial class GuiControls
{
    private readonly List<GuiControlRecord> _controls;

    /// <summary>The controls, in the order the window created them.</summary>
    public GuiControls(IEnumerable<GuiControlRecord> controls)
    {
        ArgumentNullException.ThrowIfNull(controls);
        _controls = [.. controls];
    }

    /// <summary>The controls.</summary>
    public IReadOnlyList<GuiControlRecord> All => _controls;

    /// <summary>Called after a state change: the control id and the state.</summary>
    public Action<int, int>? StateChanged { get; set; }

    /// <summary>The first control with a tag and an id, or null (the original returns a null pointer and reports the missing control).</summary>
    // orig: sub_357AE exe 0x2ABAE: the window's control records from +0x105 + the template's offset, 30 bytes each, tag at +4 and id at +8
    public GuiControlRecord? Find(string tag, int id) => _controls.FirstOrDefault(c => c.Tag == tag && c.Id == id);

    /// <summary>A button by id.</summary>
    public GuiControlRecord? Button(int id) => Find(GuiControlTag.Button, id);

    /// <summary>
    /// Sets a button's state: 0 and 1 clear and set the inert look (status bit 1 and flag 0x4000), 2 and 3 set and clear the flag 0x8000, 4 and 5 set and clear
    /// the pressed bit (status bit 0). Returns 0, or -1 when the window has no such button.
    /// </summary>
    // orig: sub_3A8EA exe 0x2FCEA: the jump table at 2A1D:07EE (its words, read from the executable, are 078E 077E 079E 07A9 07B4 07BE: the state 0 jumps to the block that clears, the state 1 to the one that sets); the state 0: +0x58 &= ~2, +0x0C &= ~0x4000; 1: +0x58 |= 2, +0x0C |= 0x4000; 2: +0x0C |= 0x8000;
    // 3: +0x0C &= ~0x8000; 4: +0x58 |= 1; 5: +0x58 &= ~1; a state above 5 changes nothing; then, when the window flags (+0x9E) hold 8 or 0x10, the control is redrawn
    // (the near routine 0x426 with mode 2); the missing control also leaves a message in the error buffer
    // C: a button with status bit 2 is inert to the mouse and drawn disabled (GuiManager.Mouse, GuiControls.DrawButton): the state 1 disables, the state 0 enables, as the callers use them (the
    // character creation's accept button is set with `ok ? 0 : 1`, the load selector's empty slot is 1). An earlier reading of the table had 0 and 1 the other way round
    public int SetState(int id, int state)
    {
        var index = _controls.FindIndex(c => c.Tag == GuiControlTag.Button && c.Id == id);
        if (index < 0)
        {
            return -1;
        }
        var control = _controls[index];
        var (flags, status) = (control.Flags, control.Status);
        switch (state)
        {
            case 0:
                status = (ushort)(status & ~2);
                flags = (ushort)(flags & ~0x4000);
                break;
            case 1:
                status |= 2;
                flags |= 0x4000;
                break;
            case 2:
                flags |= 0x8000;
                break;
            case 3:
                flags = (ushort)(flags & ~0x8000);
                break;
            case 4:
                status |= 1;
                break;
            case 5:
                status = (ushort)(status & ~1);
                break;
        }
        _controls[index] = control with { Flags = flags, Status = status };
        StateChanged?.Invoke(id, state);
        return 0;
    }

    /// <summary>The topmost (last created) control at a point, or null.</summary>
    public GuiControlRecord? ControlAt(int x, int y, string tag = GuiControlTag.Button) => _controls.LastOrDefault(c => c.Tag == tag && c.Contains(x, y));
}
