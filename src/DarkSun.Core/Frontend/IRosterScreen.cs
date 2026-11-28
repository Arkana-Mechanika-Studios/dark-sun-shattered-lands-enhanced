namespace DarkSun.Core.Frontend;

/// <summary>
/// What the roster screen shows: the window's controls (the ten row buttons 0x80B..0x814 and the name field 0xFA4) and its picture, as the roster's code
/// sets them. The host draws; the roster never reads the screen back.
/// </summary>
// the host's side of the roster window (WIND 0xBD0, created by the opener sub_5E7C7 exe 0x53CB7 with the callbacks sub_5EA68 and sub_5E6B0): the window
// primitives sub_3A8EA exe 0x2FCEA (a control's state), sub_3A9CA exe 0x2FDCA (a button's text), sub_3D896 exe 0x32C96 (an edit box's text), the display hold
// of the batch around a change and sub_284FD exe 0x1D8FD (the redraw), and the interface bitmap draw sub_7BC93 exe 0x72FA3
public interface IRosterScreen
{
    /// <summary>A row's button changes state (0 normal, 1 dimmed because the character is in the party, 2 and 5 pressed and released, 4 selected).</summary>
    // UNCERTAIN: the state numbers are the original's (as ISaveMenuScreen.ControlState), the meanings the observed uses of the roster code
    void ControlState(int control, int state);

    /// <summary>A row's button takes a name as its text.</summary>
    void ButtonText(int control, string text);

    /// <summary>The name field takes a text.</summary>
    void SetNameField(string text);

    /// <summary>Starts a batch of changes: the display is held until <see cref="Refresh"/> ends it.</summary>
    // the display hold counter DS:0BB8 is incremented by the original's helper before a run of control changes
    void Hold();

    /// <summary>Ends a batch (force 0) or redraws at once (1).</summary>
    void Refresh(int force);

    /// <summary>Draws an interface bitmap at a place on the page.</summary>
    void DrawBitmap(int bitmap, int x, int y);

    /// <summary>Waits a number of frames of the display (the pause between a button pressed and released).</summary>
    // sub_70F38 exe 0x67948 (replaced.csv: the host's frame pacing); DIVERGENCE (default): no wait
    void Delay(int frames)
    {
    }

    /// <summary>Draws the window again: its frame and all its controls.</summary>
    // sub_364D8 exe 0x2B8D8 (as IWindowCanvas.Redraw); default: nothing is drawn
    void RedrawWindow()
    {
    }

    /// <summary>
    /// Makes the roster window: the input mode 4 is set, the window WIND 0xBD0 is made at the top left of the page and the roster's message handler
    /// (<see cref="RosterWindow.Handle"/>) is installed on it.
    /// </summary>
    // sub_29D26 (4) exe 0x1F126, sub_6BCD2 (0xBD0, 0xA0000, sub_5EA68) exe 0x62182 and sub_79C49 exe 0x70F59 (replaced.csv: the host's callback dispatch); default: no window
    void OpenWindow()
    {
    }

    /// <summary>A button of the window takes an icon (the glyph drawn on it).</summary>
    // sub_3AB5C exe 0x2FF5C (button_set_icon); default: nothing is drawn
    void SetControlIcon(int control, int icon)
    {
    }

    /// <summary>The window's paint callback is installed (<see cref="CharacterRoster.Paint"/>).</summary>
    // sub_36C07 exe 0x2C007 (GuiWindowCallbacks.SetBeforeControlsCallback); default: nothing is drawn
    void SetPaintCallback()
    {
    }

    /// <summary>
    /// Opens a small button menu with a title and three buttons and waits for the answer: 1 to 3 for a button, 0 for the cancel button or the escape key
    /// (when cancel is allowed).
    /// </summary>
    /// <param name="x">the menu's left edge</param>
    /// <param name="y">the menu's top edge</param>
    /// <param name="cancelAllowed">whether the cancel button and the escape key answer 0</param>
    /// <param name="title">the question</param>
    /// <param name="labels">the three buttons' labels (the hot key of each is the first character of its label)</param>
    /// <returns>the answer; the default answers 0 (cancelled)</returns>
    // sub_5F861 exe 0x54F21 (far 41B4:0025, the popup button menu whose callback is PopupButtonMenu.Callback)
    int ButtonMenu(int x, int y, bool cancelAllowed, string title, string[] labels) => 0;

    /// <summary>
    /// Leaves the roster: the window is closed and the screen the member was last on opens (the statistics screen, or the inventory).
    /// </summary>
    // sub_5F488 exe 0x54978 (CharacterScreens.Switch); default: nothing
    void Leave()
    {
    }
}

/// <summary>The roster screen that shows nothing.</summary>
// DIVERGENCE: the default
public sealed class NullRosterScreen : IRosterScreen
{
    /// <summary>The one instance.</summary>
    public static NullRosterScreen Instance { get; } = new();

    /// <inheritdoc />
    public void ControlState(int control, int state)
    {
    }

    /// <inheritdoc />
    public void ButtonText(int control, string text)
    {
    }

    /// <inheritdoc />
    public void SetNameField(string text)
    {
    }

    /// <inheritdoc />
    public void Hold()
    {
    }

    /// <inheritdoc />
    public void Refresh(int force)
    {
    }

    /// <inheritdoc />
    public void DrawBitmap(int bitmap, int x, int y)
    {
    }
}

/// <summary>
/// The saved characters' file (CHARSAVE.GFF) as the roster reads it: the file opened for a run of reads, the chunk that holds a character's id, and the
/// character loaded into a spare party slot to read its identity and name.
/// </summary>
// the file wrapper sub_71419 exe 0x67E29 (open) and sub_71455 exe 0x67E65 (close), vm_resource_read exe 0x29EA4 (the CACT chunk n of the file),
// gpldisk_ictrl_check exe 0x68000 (RdffInstantiator.Instantiate of the CHAR chunk into a slot's handle) and the archive operations of the delete
public interface ISavedCharacterFile
{
    /// <summary>The file is opened.</summary>
    void Open();

    /// <summary>The file is closed.</summary>
    void Close();

    /// <summary>The first word of the file's CACT chunk n (the character's id), or null when the chunk cannot be read.</summary>
    short? ReadId(int resource);

    /// <summary>Loads the file's CHAR chunk n into a party slot at priority 7; false when it cannot be loaded.</summary>
    bool Load(int slot, int resource);

    /// <summary>Makes the file the archive the chunk operations that follow act on; false when it cannot be selected.</summary>
    // sub_33554 exe 0x28954 (the archive id DS:F666F2); 0 is success
    bool Select();

    /// <summary>Deletes the file's CACT chunk n.</summary>
    // sub_33BA0 exe 0x28FA0 (CACT, n)
    void DeleteChunk(int resource);

    /// <summary>Writes the file's CACT chunk n as one word.</summary>
    // sub_336C4 exe 0x28AC4 (the word, 2, CACT, n)
    void WriteId(int resource, short value);
}

/// <summary>A saved-character file with no characters.</summary>
// DIVERGENCE: the default; there is no CHARSAVE.GFF
public sealed class NullSavedCharacterFile : ISavedCharacterFile
{
    /// <summary>The one instance.</summary>
    public static NullSavedCharacterFile Instance { get; } = new();

    /// <inheritdoc />
    public void Open()
    {
    }

    /// <inheritdoc />
    public void Close()
    {
    }

    /// <inheritdoc />
    public short? ReadId(int resource) => null;

    /// <inheritdoc />
    public bool Load(int slot, int resource) => false;

    /// <inheritdoc />
    public bool Select() => false;

    /// <inheritdoc />
    public void DeleteChunk(int resource)
    {
    }

    /// <inheritdoc />
    public void WriteId(int resource, short value)
    {
    }
}
