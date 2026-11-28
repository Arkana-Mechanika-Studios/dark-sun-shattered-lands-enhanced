using System.Text;

namespace DarkSun.Core.Frontend;

/// <summary>
/// The load and save selector: ten slots with captions, selection, scrolling, confirmation and cancellation, then the disk writer or reader
/// (the maintainers' notes (not published), part "fsave"). The state is the original's image 3BA7: ten records of 125 bytes (the filename at
/// +2, 80 bytes, the caption at +82), the base slot (the word at +0), the selected slot (+0x4E4), the window (+0x4E6) and the load flag (+0x4EA).
/// </summary>
// orig: load sub_7CBF0 exe 0x74300, save sub_7CC06 exe 0x74316, opener sub_7CE1D exe 0x7452D with sub_7CCD2 exe 0x743E2 (the directory scan), sub_7CC1C
// exe 0x7432C (a slot's caption), sub_7D726 exe 0x74E36 (a slot button) and sub_7D7BD exe 0x74ECD (the selection); callback sub_7D1BA exe 0x748CA; cleanup
// sub_7CF3D exe 0x7464D; save sub_7CF7B exe 0x7468B; load sub_7D09B exe 0x747AB; tests: FrontSaveTests, FrontSaveReplayTests
public sealed class SaveMenu(ISaveMenuFiles files, ISaveMenuScreen? screen = null, ISaveMenuServices? services = null)
{
    /// <summary>The number of slots.</summary>
    public const int Slots = 10;

    /// <summary>The size of a slot record.</summary>
    public const int RecordSize = 125;

    /// <summary>The offset of the filename in a record, and its size.</summary>
    public const int FilenameAt = 2;

    /// <summary>See <see cref="FilenameAt"/>.</summary>
    public const int FilenameSize = 80;

    /// <summary>The offset of the caption in a record.</summary>
    public const int CaptionAt = 82;

    /// <summary>The first slot button (slot 0); the buttons are 0x80B..0x814.</summary>
    public const int FirstSlotControl = 0x80B;

    /// <summary>The confirm button (also the caption field's accept, 0xFA1).</summary>
    public const int ConfirmControl = 0x809;

    /// <summary>The cancel button.</summary>
    public const int CancelControl = 0x80A;

    /// <summary>The caption field.</summary>
    public const int CaptionField = 0xFA1;

    /// <summary>The maximum length of a caption the field takes.</summary>
    public const int CaptionLimit = 0x2C;


    // the image: the records, then padding to the selected slot at 0x4E4 (a record's caption of 45 bytes reaches two bytes past its 43)
    private readonly byte[] _image = new byte[Slots * RecordSize + 2];
    private readonly ISaveMenuFiles _files = files ?? throw new ArgumentNullException(nameof(files));
    private readonly ISaveMenuScreen _screen = screen ?? new NullSaveMenuScreen();
    private readonly ISaveMenuServices _services = services ?? DefaultSaveMenuServices.Instance;

    /// <summary>The local calls the selector made, in order (the replay compares them with the trace).</summary>
    public List<string> Calls { get; } = [];

    /// <summary>Whether the selector is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>The selector is the load selector (the load flag, 04EA).</summary>
    public bool LoadFlag { get; private set; }

    /// <summary>The selected slot (04E4), 0 to 9, relative to <see cref="BaseSlot"/>.</summary>
    public int SelectedSlot { get; private set; }

    /// <summary>The base slot (the word at +0 of the image; the scroll position, never changed by the selector's code).</summary>
    public int BaseSlot
    {
        get => (short)(_image[0] | _image[1] << 8);
        set
        {
            _image[0] = (byte)value;
            _image[1] = (byte)(value >> 8);
        }
    }

    /// <summary>The filename of a record (the text up to its end).</summary>
    public string Filename(int record) => Text(FilenameOffset(record), FilenameSize);

    /// <summary>The caption of a record.</summary>
    public string Caption(int record) => Text(CaptionOffset(record), RecordSize - CaptionAt);

    /// <summary>Puts a filename into a record (the original's initial state has the party's own file there).</summary>
    public void SetFilename(int record, string name) => Put(FilenameOffset(record), FilenameSize, name);

    // where a record's filename and caption start in the image
    private static int FilenameOffset(int record) => record * RecordSize + FilenameAt;

    private static int CaptionOffset(int record) => record * RecordSize + CaptionAt;

    /// <summary>Opens the selector to load.</summary>
    // orig: sub_7CBF0 exe 0x74300 (load flag 1), then the opener
    public void OpenLoad()
    {
        LoadFlag = true;
        Calls.Add("menu_load_open");
        Open();
    }

    /// <summary>Opens the selector to save.</summary>
    // orig: sub_7CC06 exe 0x74316 (load flag 0), then the opener
    public void OpenSave()
    {
        LoadFlag = false;
        Calls.Add("menu_save_open");
        Open();
    }

    /// <summary>Opens the selector to load (true) or to save (false).</summary>
    public void Open(bool load)
    {
        if (load)
        {
            OpenLoad();
        }
        else
        {
            OpenSave();
        }
    }

    /// <summary>The opener: the slots are scanned, every button takes its slot's caption and state, the selected slot is chosen.</summary>
    // orig: sub_7CE1D exe 0x7452D: the window WIND 3009 built with the callback and the cleanup, in the load selector the confirm button's texts (0x178E,
    // 0x178F), the selected slot's button pressed (state 4), the scan sub_7CCD2(10), sub_7D726 for each slot, sub_7D7BD for the selected one, the window shown
    private void Open()
    {
        IsOpen = true;
        _screen.ControlState(SelectedSlot + FirstSlotControl, GuiButtonState.Press);
        ScanSlots(Slots);
        for (var slot = 0; slot < Slots; slot++)
        {
            ShowSlot(slot);
        }
        SelectSlot(SelectedSlot);
        _screen.Opened(LoadFlag);
        _screen.Refresh();
    }

    // orig: sub_7CCD2 exe 0x743E2: every record's filename and caption are cleared; the files "SAVE??.SAV" of the folder fill the records their number
    // names: the number is atoi of the two characters at 4, minus 1; the filename is the path prefix and the name, the caption is read from the file
    // BUG (changed): the original's number is not bounded above (SAVE11.SAV and up write past the ten records); here such a file is skipped
    // C: a file the caption cannot be read from clears its filename again (sub_7CC1C), so the slot is empty
    private void ScanSlots(int count)
    {
        for (var record = 0; record < count; record++)
        {
            _image[FilenameOffset(record)] = 0;
            _image[CaptionOffset(record)] = 0;
        }
        Calls.Add("scan_slots");
        foreach (var name in _files.FindSlotFiles())
        {
            var number = Number(name);
            if (number is < 0 or >= Slots)
            {
                continue;
            }
            var path = Append(_files.PathPrefix, name);
            Put(FilenameOffset(number), FilenameSize, path);
            ReadCaption(number);
        }
    }

    // orig: sub_7CC1C exe 0x7432C
    private void ReadCaption(int record)
    {
        var caption = _files.ReadCaption(Filename(record));
        if (caption is null)
        {
            _image[FilenameOffset(record)] = 0;
            _image[CaptionOffset(record)] = 0;
            return;
        }
        // the whole chunk is read into the caption: 45 bytes into 43, and the two over are the next record's first bytes
        var length = Math.Min(caption.Length, _image.Length - (CaptionOffset(record)));
        Array.Clear(_image, CaptionOffset(record), Math.Min(RecordSize - CaptionAt, length));
        caption.AsSpan(0, length).CopyTo(_image.AsSpan(CaptionOffset(record)));
    }

    // the slot number a file name holds: atoi of the two characters at 4, minus 1
    private static int Number(string name)
    {
        if (name.Length < 6)
        {
            return -1;
        }
        var digits = name.Substring(4, 2);
        var value = 0;
        var seen = false;
        foreach (var c in digits.TrimStart(' '))
        {
            if (c is < '0' or > '9')
            {
                break;
            }
            value = value * 10 + (c - '0');
            seen = true;
        }
        return (seen ? value : 0) - 1;
    }

    // orig: sub_7D726 exe 0x74E36: the button takes the caption; in the load selector it is dimmed (1) with no file and lit (0) with one
    private void ShowSlot(int slot)
    {
        _screen.SlotText(slot, Caption(BaseSlot + slot));
        if (LoadFlag)
        {
            _screen.ControlState(slot + FirstSlotControl, Filename(BaseSlot + slot).Length == 0 ? GuiButtonState.Disable : GuiButtonState.Enable);
        }
        _screen.Refresh();
    }

    // orig: sub_7D7BD exe 0x74ECD: the slot's button is selected (state 2) and the caption field takes its caption
    private void SelectSlot(int slot)
    {
        _screen.ControlState(slot + FirstSlotControl, GuiButtonState.Check);
        _screen.SetEditText(Caption(BaseSlot + slot));
        _screen.Refresh();
    }

    private bool HasFile(int slot) => Filename(BaseSlot + slot).Length != 0;

    /// <summary>The window's callback: a control event (type 2) or a key (type 6) acts; any other message is not handled.</summary>
    /// <param name="message">the twelve-word GUI message: the type, the control id (event 2) and the key word at index 6 (event 6)</param>
    /// <returns>0 handled, 0xFFFF (-1) for a message of another type or after a load or save that stopped the game</returns>
    // orig: sub_7D1BA exe 0x748CA: type 2 -> the control table (2057 and 4001 confirm, 2058 cancel, 2059..2068 a slot), type 6 -> the key table (Escape,
    // Enter, Up, Down), other types return -1
    public int Callback(GuiMessage message) => Callback(message.ToArray());

    /// <inheritdoc cref="Callback(GuiMessage)"/>
    public int Callback(ReadOnlySpan<ushort> message)
    {
        if (message.Length < GuiMessage.Words)
        {
            throw new ArgumentException("A GUI message is twelve words.", nameof(message));
        }
        Calls.Add("save_dialog_callback");
        switch (message[GuiMessage.EventIndex])
        {
            case GuiEvent.Control:
                return ControlEvent(message[GuiMessage.ControlIdIndex]);
            case GuiEvent.Key:
                switch (message[GuiMessage.KeyWordIndex])
                {
                    case BiosKey.Down:
                        Down();
                        return 0;
                    case BiosKey.Up:
                        Up();
                        return 0;
                    case BiosKey.Enter:
                        return Confirm();
                    case BiosKey.Escape:
                        Cancel();
                        return 0;
                    default:
                        return 0;
                }
            default:
                return -1;
        }
    }

    private int ControlEvent(int control)
    {
        if (control is ConfirmControl or CaptionField)
        {
            return Confirm();
        }
        if (control == CancelControl)
        {
            Cancel();
            return 0;
        }
        if (control is >= FirstSlotControl and < FirstSlotControl + Slots)
        {
            ClickSlot(control);
        }
        return 0;
    }

    // orig: the Down key: the selected button is released (5) unless it is an empty load slot, then the next slot (skipping empty ones in the load selector,
    // wrapping from the last to the first); the new one is pressed (4) and selected
    private void Down()
    {
        if (!LoadFlag || HasFile(SelectedSlot))
        {
            _screen.ControlState(SelectedSlot + FirstSlotControl, GuiButtonState.Release);
        }
        while (true)
        {
            if (SelectedSlot >= Slots - 1)
            {
                SelectedSlot = 0;
                break;
            }
            SelectedSlot++;
            if (!LoadFlag || HasFile(SelectedSlot))
            {
                break;
            }
        }
        Land();
    }

    // orig: the Up key: the same upwards; wrapping from the first to the last, and in the load selector, if the last is empty, once downwards from it
    private void Up()
    {
        if (!LoadFlag || HasFile(SelectedSlot))
        {
            _screen.ControlState(SelectedSlot + FirstSlotControl, GuiButtonState.Release);
        }
        var retry = true;
        while (true)
        {
            if (SelectedSlot <= 0)
            {
                SelectedSlot = 9;
                if (!LoadFlag || HasFile(SelectedSlot) || !retry)
                {
                    break;
                }
                retry = false;
                continue;
            }
            SelectedSlot--;
            if (!LoadFlag || HasFile(SelectedSlot))
            {
                break;
            }
        }
        Land();
    }

    // the new slot is lit and selected, unless it is an empty load slot (nothing is lit then)
    private void Land()
    {
        if (!LoadFlag || HasFile(SelectedSlot))
        {
            _screen.ControlState(SelectedSlot + FirstSlotControl, GuiButtonState.Press);
            SelectSlot(SelectedSlot);
        }
        _screen.Refresh();
    }

    // orig: the slot buttons 2059..2068: the old one released (5), the clicked one pressed (4), the selection moves; the load selector selects (sub_7D7BD), the
    // save selector puts the slot's own caption (record 0..9, not offset by the base slot) in the field and gives it the keyboard
    private void ClickSlot(int control)
    {
        _screen.ControlState(SelectedSlot + FirstSlotControl, GuiButtonState.Release);
        _screen.ControlState(control, GuiButtonState.Press);
        _screen.Refresh();
        SelectedSlot = control - FirstSlotControl;
        if (LoadFlag)
        {
            SelectSlot(SelectedSlot);
            return;
        }
        _screen.SetEditText(Caption(SelectedSlot));
        _screen.FocusEdit();
    }

    // orig: 2057 / 4001 / Enter: the button flashes (4, the caption is taken from the field, the slot button is shown again, 5), the window is cleaned up,
    // the load or the save runs for the selected slot, and the callback returns (-1 when the game was stopped)
    private int Confirm()
    {
        _screen.ControlState(ConfirmControl, GuiButtonState.Press);
        _screen.Refresh();
        var edit = _screen.GetEditText();
        Put(CaptionOffset(BaseSlot + SelectedSlot), CaptionLimit + 1, edit.Length > CaptionLimit ? edit[..CaptionLimit] : edit);
        ShowSlot(SelectedSlot);
        _screen.ControlState(ConfirmControl, GuiButtonState.Release);
        _screen.Refresh();
        Cleanup();
        if (LoadFlag)
        {
            Load(SelectedSlot);
        }
        else
        {
            Save(SelectedSlot);
        }
        // orig: only the save branch tests the word (the load branch of the callback jumps past it)
        if (!LoadFlag && _services.Stopped)
        {
            _services.EndProgram();
            return -1;
        }
        _services.Left(true);
        return 0;
    }

    // orig: 2058 / Escape: the cancel button flashes (4, a wait of 15 ticks, 5), the window is cleaned up
    private void Cancel()
    {
        _screen.ControlState(CancelControl, GuiButtonState.Press);
        _screen.Refresh();
        _services.Delay(15);
        _screen.ControlState(CancelControl, GuiButtonState.Release);
        _screen.Refresh();
        Cleanup();
        _services.Left(false);
    }

    /// <summary>Closes the window and clears its pointer.</summary>
    // orig: sub_7CF3D exe 0x7464D: sub_6BC8F(window, 1) when there is one, the pointer cleared, sub_7BA9D and sub_39A8E restore the parent screen's state
    public void Cleanup()
    {
        Calls.Add("save_dialog_cleanup");
        if (IsOpen)
        {
            _screen.Closed();
        }
        IsOpen = false;
    }

    /// <summary>Saves the game in a slot: the file name is built, the record takes the path, and the disk writer runs with the record's caption.</summary>
    // orig: sub_7CF7B exe 0x7468B: the record (base + slot) takes the path prefix and "SAVE%.2d.SAV" of base + slot + 1 (the name appended within 80 bytes),
    // [SavingGame], save_copy_to_disk(filename, caption); on failure the failure message, else the preferences record and [GameSaved]: sub_71419 opens CHARSAVE.GFF
    // (DS:10F6), and when sub_33554 selects it, sub_33BA0 deletes PREF/100 and sub_336C4 writes the 11 bytes (DS:11AE, 232E..2330, 4B5FFA, 11AA, 11AC); sub_71455 closes it
    public void Save(int slot)
    {
        Calls.Add("menu_save");
        var record = BaseSlot + slot;
        Put(FilenameOffset(record), FilenameSize, Append(_files.PathPrefix, $"SAVE{record + 1:D2}.SAV"));
        _services.Message(SaveMenuMessage.Saving);
        Calls.Add("save_to_disk");
        if (!_files.Write(Filename(record), Caption(record)))
        {
            _services.Message(SaveMenuMessage.SaveFailed);
            return;
        }
        if (_services.Preferences() is { Length: >= 11 } preferences)
        {
            _files.WritePreferences(preferences);
        }
        _services.Message(SaveMenuMessage.Saved);
    }

    /// <summary>Loads the game of a slot: the disk reader runs with the record's filename, then the preferences chunk, if the game has one, is applied.</summary>
    // orig: sub_7D09B exe 0x747AB: DS:4C2B 9 -> 0, [LoadingGame], save_copy_from_disk(filename of base + slot) with its result ignored, then FRPR/100 -> the
    // preferences (when the chunk is there)
    public void Load(int slot)
    {
        Calls.Add("menu_load");
        _services.BeginLoad();
        _services.Message(SaveMenuMessage.Loading);
        Calls.Add("load_from_disk");
        _files.Read(Filename(BaseSlot + slot));
        if (_files.ReadPreferences() is { Length: >= 11 } frame)
        {
            _services.RestorePreferences(frame);
        }
    }

    // a path prefix and a name, the name appended within the 80 bytes by sub_2D2EB (BoundedText.Append): a longer text is cut at 79 characters
    private static string Append(string prefix, string name) => BoundedText.Append(prefix, name, FilenameSize);

    private string Text(int at, int limit)
    {
        var end = at;
        while (end < at + limit && end < _image.Length && _image[end] != 0)
        {
            end++;
        }
        return Encoding.Latin1.GetString(_image, at, end - at);
    }

    private void Put(int at, int size, string text)
    {
        var bytes = Encoding.Latin1.GetBytes(text);
        var count = Math.Min(bytes.Length, size - 1);
        Array.Clear(_image, at, Math.Min(size, _image.Length - at));
        bytes.AsSpan(0, count).CopyTo(_image.AsSpan(at));
    }
}
