namespace DarkSun.Core.Frontend;

/// <summary>
/// What the load and save selector shows: the window's controls (the slot buttons 0x80B..0x814, the confirm button 0x809, the cancel button 0x80A and the
/// caption field 0xFA1) as the selector's code sets them. The host draws; the selector never reads the screen back, except the caption field.
/// </summary>
// orig: window WIND 3009 (resource 0xBC1) of sub_7CE1D exe 0x7452D; sub_3A8EA exe 0x2FCEA (window, control, state), sub_3A9CA (a button's text), sub_3D896
// (set a field's text), sub_3D914 (read a field's text, at most 0x2C bytes), sub_3D874 (give a field the keyboard)
public interface ISaveMenuScreen
{
    /// <summary>The window is built and shown.</summary>
    // orig: sub_364D8 exe 0x2B8D8 (show) after the opener's controls are set
    void Opened(bool load);

    /// <summary>The window is closed (cleanup sub_7CF3D).</summary>
    // orig: sub_6BC8F exe 0x6213F (close window, 1)
    void Closed();

    /// <summary>A control changes state: one of the <see cref="GuiButtonState"/> values (enabled, disabled, checked, unchecked, pressed, released).</summary>
    // UNCERTAIN: observed uses (the maintainers' notes (not published): a slot button is pressed then checked when selected, disabled when empty in the load selector,
    // enabled when it holds a game; the confirm and cancel buttons are pressed then released)
    void ControlState(int control, int state);

    /// <summary>A slot button takes the slot's caption as its text.</summary>
    // orig: sub_3A9CA exe 0x2FDCA (window, 0x80B + slot, caption)
    void SlotText(int slot, string caption);

    /// <summary>Sets the caption field's text.</summary>
    // orig: sub_3D896 exe 0x32C96 (window, 0xFA1, text)
    void SetEditText(string text);

    /// <summary>The caption field's text (at most 44 characters).</summary>
    // orig: sub_3D914 exe 0x32D14 (window, 0xFA1, buffer, 0x2C)
    string GetEditText();

    /// <summary>The caption field takes the keyboard.</summary>
    // orig: sub_3D874 exe 0x32C74
    void FocusEdit();

    /// <summary>The window is redrawn.</summary>
    // orig: sub_284FD exe 0x1D8FD (1 after a control changed)
    void Refresh();
}

/// <summary>A selector screen that shows nothing and holds the caption field's text.</summary>
public sealed class NullSaveMenuScreen : ISaveMenuScreen
{
    private string _edit = "";

    /// <inheritdoc />
    public void Opened(bool load)
    {
    }

    /// <inheritdoc />
    public void Closed()
    {
    }

    /// <inheritdoc />
    public void ControlState(int control, int state)
    {
    }

    /// <inheritdoc />
    public void SlotText(int slot, string caption)
    {
    }

    /// <inheritdoc />
    public void SetEditText(string text) => _edit = text;

    /// <inheritdoc />
    public string GetEditText() => _edit;

    /// <inheritdoc />
    public void FocusEdit()
    {
    }

    /// <inheritdoc />
    public void Refresh()
    {
    }
}

/// <summary>
/// The save folder and the disk service of the selector: the directory scan of the opener, the caption read from a saved game, the writer
/// (save_copy_to_disk) and the reader (save_copy_from_disk). The selector knows files by the names it built (a DOS path: the prefix and SAVEnn.SAV); the
/// implementation maps them onto its own folder.
/// </summary>
// orig: sub_7CCD2 exe 0x743E2 (findfirst / findnext over "SAVE??.SAV": sub_4070A exe 0x35B0A / sub_40776 exe 0x35B76), sub_7CC1C exe 0x7432C (open the file, read STXT/1 into the
// caption: sub_34664 exe 0x29A64, vm_resource_read, sub_348B2), save_copy_to_disk exe 0x6912D, save_copy_from_disk exe 0x69218
public interface ISaveMenuFiles
{
    /// <summary>The path text the selector puts before a file name (the original's current directory, DS:4D1F).</summary>
    string PathPrefix => "";

    /// <summary>The names of the saved-game files (SAVE??.SAV) in the order a directory scan finds them.</summary>
    IEnumerable<string> FindSlotFiles();

    /// <summary>The caption of the saved game (STXT/1), or null when the file cannot be opened as a save or has no caption: the slot then counts as empty.</summary>
    byte[]? ReadCaption(string path);

    /// <summary>Writes the game to the file with the caption; false when it cannot be written.</summary>
    // orig: save_copy_to_disk exe 0x6912D (path, caption): bank 0 serialized into the working archive, then copied to the path
    bool Write(string path, string caption);

    /// <summary>Makes the saved game the current one (the file copied over the working archive, bank 0 restored); the result is not read.</summary>
    // orig: save_copy_from_disk exe 0x69218 (path); sub_7D09B ignores its result
    bool Read(string path);

    /// <summary>The preferences record PREF/100 (in the saved characters' file CHARSAVE.GFF, which the load finds among the open archives), or null when there is none.</summary>
    // orig: vm_resource_read(PREF, 100) in sub_7D09B exe 0x747AB; the saved game itself carries none
    byte[]? ReadPreferences() => null;

    /// <summary>Writes the preferences record PREF/100 (11 bytes) into the saved characters' file, replacing the one there.</summary>
    // orig: the tail of sub_7CF7B: sub_71419 (CHARSAVE.GFF opened), sub_33554, sub_33BA0 (PREF, 100), sub_336C4 (frame, 11, PREF, 100), sub_71455
    void WritePreferences(ReadOnlySpan<byte> frame)
    {
    }
}

/// <summary>
/// What the selector reaches outside itself, each with a default that does nothing and says so: the messages, the delay of the cancel button's flash, the
/// scene it was opened from, the preferences a load restores.
/// </summary>
public interface ISaveMenuServices
{
    /// <summary>Whether the selector was opened over a running scene (DS:0BC9 = 1) and not over the title.</summary>
    // orig: sub_28184 exe 0x1D584 (ds_read_word_0bc9) in the callback's confirm and cancel branches
    bool InScene => true;

    /// <summary>Shows a status line ([SavingGame], [GameSaved], [LoadingGame], the save failure).</summary>
    // orig: sub_60B17 exe 0x561D7 (a line while the game is busy) and sub_5FCAE exe 0x5536E (a message); DIVERGENCE (default): shown nowhere
    void Message(SaveMenuMessage message)
    {
    }

    /// <summary>The flash of the cancel button waits for a moment.</summary>
    // orig: sub_70F38 exe 0x67948 (0xF ticks); DIVERGENCE (default): no wait
    void Delay(int ticks)
    {
    }

    /// <summary>The selector is left: after a confirmed save or load, or a cancel. The scene is redrawn (in a scene) or the title / game flow goes on.</summary>
    // orig: the callback's tail: confirm: sub_27CC9, then sub_277F3(0) outside a scene or sub_293EF(1, DS:3781:0369) in one; cancel: sub_27CC9, sub_39A8E, then
    // the title call 42A0:0020(0) outside a scene
    // UNCERTAIN (default): nothing; what sub_277F3 / sub_293EF / the title do is the host's (the title is ftitle's)
    void Left(bool confirmed)
    {
    }

    /// <summary>The preferences chunk of a loaded game (11 bytes: DS:11AE, 232E..2330, 4B5FFA, 11AA, 11AC) is applied.</summary>
    // orig: sub_7D09B exe 0x747AB: the sound / speed settings and the cursor, sub_6C0D6, sub_87674, sub_414B5; DIVERGENCE (default): not applied
    void RestorePreferences(ReadOnlySpan<byte> frame)
    {
    }

    /// <summary>The current preferences, as the 11-byte frame a save would carry, or null.</summary>
    // orig: sub_7CF7B exe 0x7468B builds the frame (SavedPreferences.Build); DIVERGENCE (default): none, so nothing is written
    byte[]? Preferences() => null;

    /// <summary>Whether the game was stopped by the load or save (DS:54FE nonzero): the callback then returns -1.</summary>
    // orig: word_58A5E (DS:54FE) tested after the local call in the callback; UNCERTAIN (default): false
    bool Stopped => false;

    /// <summary>A save that stopped the game ends the program: the main loop's word DS:11DA is cleared (the callback then returns -1).</summary>
    // orig: sub_7D1BA after the save (exe 0x74D33): cmp word_58A5E, 0; when set, mov word_5473A (DS:11DA), 0 and the answer 0xFFFF; default: nothing
    void EndProgram()
    {
    }

    /// <summary>The first thing a load does: DS:4C2B = 9 is cleared.</summary>
    // orig: sub_7D09B exe 0x747AB; UNCERTAIN: DS:4C2B (state_4356_4C2B) is not modelled
    void BeginLoad()
    {
    }
}

/// <summary>The default services.</summary>
public sealed class DefaultSaveMenuServices : ISaveMenuServices
{
    /// <summary>The one instance.</summary>
    public static DefaultSaveMenuServices Instance { get; } = new();
}

/// <summary>The status lines of a save or a load.</summary>
public enum SaveMenuMessage
{
    /// <summary>The game is being written.</summary>
    Saving,

    /// <summary>The game was written.</summary>
    Saved,

    /// <summary>The game could not be written.</summary>
    SaveFailed,

    /// <summary>The game is being read.</summary>
    Loading,
}
