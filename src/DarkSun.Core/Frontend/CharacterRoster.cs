using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Frontend;

/// <summary>One line of the roster: a saved character.</summary>
/// <param name="Id">the character's external id (the combat record's word +6)</param>
/// <param name="Resource">the number of its CACT / CHAR chunks in the saved-character file</param>
/// <param name="Name">its name (the combat record's text +0x28)</param>
public sealed record RosterEntry(short Id, short Resource, string Name)
{
    /// <summary>The empty line.</summary>
    public static RosterEntry Empty { get; } = new(0, 0, "");
}

/// <summary>
/// The roster of saved characters the party screen adds from and removes to: the list of the saved-character file's characters, ten rows of it on the
/// screen from a scroll position, the selected row, and the row's button states.
/// </summary>
// orig: overlay 153: list builder sub_5E908 exe 0x53DF8, first selection sub_5E6D0 exe 0x53BC0, row refresh sub_5EFD4 exe 0x544C4, party test sub_5F0A3 exe 0x54593,
// row highlight sub_5F0E3 exe 0x545D3, background callback sub_5E6B0 exe 0x53BA0, delete sub_5F5D1 exe 0x54AC1 (matched C); the state is the image 37BA: the selected row (word +0), the scroll
// position (word +2) and the window (dword +4), the entries are an allocation of 20 records of 0x33 bytes (the id, the chunk number and the name from +4) at the
// far pointer DS:4932, their count DS:4930; the opener and the window handler are RosterWindow's; tests: CharacterRosterTests
// DIVERGENCE: the window and its controls are IRosterScreen's, the saved-character file ISavedCharacterFile's; a row past the twenty entries reads as an empty one
public sealed class CharacterRoster(GameWorld world, IRosterScreen? screen = null, ISavedCharacterFile? file = null)
{
    /// <summary>The entries the allocation holds.</summary>
    public const int Capacity = 0x14;

    /// <summary>The rows on the screen.</summary>
    public const int Rows = 10;

    /// <summary>The first row button (row 0); the buttons are 0x80B..0x814.</summary>
    public const int FirstRowControl = 0x80B;

    /// <summary>The name field.</summary>
    public const int NameField = 0xFA4;

    /// <summary>The interface bitmap the window's callback draws.</summary>
    public const int BackgroundBitmap = 0x11;

    private const int FirstResource = 1;
    private const int ResourceLimit = 0x14;

    private readonly IRosterScreen _screen = screen ?? NullRosterScreen.Instance;
    private readonly ISavedCharacterFile _file = file ?? NullSavedCharacterFile.Instance;

    /// <summary>The entries; the first <see cref="Count"/> are saved characters.</summary>
    public RosterEntry[] Entries { get; } = Enumerable.Repeat(RosterEntry.Empty, Capacity).ToArray();

    /// <summary>How many saved characters the list holds.</summary>
    // orig: DS:4930
    public short Count { get; private set; }

    /// <summary>The selected row, -1 for none.</summary>
    // orig: 37BA:0000
    public short Selected { get; set; }

    /// <summary>The entry shown at the first row.</summary>
    // orig: 37BA:0002
    public short Top { get; set; }

    /// <summary>The roster window's mode: nonzero when the window lists saved characters to add (its opener sets it to 1).</summary>
    // orig: DS:0389; UNCERTAIN: the name; the delete takes the entry's id when it is set, else looks the id up in the combat record named by the entry's chunk number
    public short Mode { get; set; } = 1;

    /// <summary>The entry of a row (an empty one past the allocation).</summary>
    public RosterEntry Entry(int row) => (uint)(row + Top) < Capacity ? Entries[row + Top] : RosterEntry.Empty;

    /// <summary>
    /// Lists the saved characters: the first <paramref name="cleared"/> entries are emptied, then each chunk 1..19 of the file that holds a nonzero id and
    /// loads as a character into the spare slot (the selected actor) gives an entry with that character's id and name; the character is freed again.
    /// </summary>
    /// <param name="cleared">how many entries to empty first (the opener passes 20)</param>
    // orig: sub_5E908 exe 0x53DF8 (count): sub_71419 (open), the entries' id, chunk number and first name byte cleared, then for chunk 1 to 19: vm_resource_read of
    // CACT (a word) = 0, the word nonzero and gpldisk_ictrl_check (3931:025B, chunk, "CHAR", 7) not -1; the entry takes the combat record's word +6 of the slot
    // 3931:025B, the chunk number and the record's name (+0x28), sub_2BD34 frees the slot's graph; the count goes to DS:4930; sub_71455 (close)
    // C: the slot is the selected actor 3931:025B, which the opener sets to 20 before; the entries that are not cleared keep their old content
    public void Build(int cleared)
    {
        var slot = world.Inventory.State.SelectedActor;
        var found = 0;
        _file.Open();
        for (var index = 0; index < cleared && index < Capacity; index++)
        {
            Entries[index] = RosterEntry.Empty;
        }
        for (var resource = FirstResource; resource < ResourceLimit; resource++)
        {
            if (_file.ReadId(resource) is { } id && id != 0 && _file.Load(slot, resource))
            {
                var combat = world.CombatRecords.Combatant(slot);
                Entries[found++] = new RosterEntry(BinaryPrimitives.ReadInt16LittleEndian(combat[CombatRecords.ExternalId..]), (short)resource, Text(combat[CombatRecords.NameOffset..]));
                world.Contents.Graphs.Free(slot);
            }
        }
        Count = (short)found;
        _file.Close();
    }

    /// <summary>Whether the character of a row is already in the party.</summary>
    /// <param name="row">the row, from the scroll position</param>
    // orig: sub_5F0A3 exe 0x54593 (row): 1 when the word at +16 of one of the four party character records equals the entry's id
    public bool IsInParty(int row)
    {
        var id = Entry(row).Id;
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            if (BinaryPrimitives.ReadInt16LittleEndian(world.CombatRecords.Character(member)[CombatRecords.CharacterExternalId..]) == id)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>A row's button takes the entry's name and its states: released, enabled, and dimmed when the character is in the party.</summary>
    // orig: sub_5EFD4 exe 0x544C4 (row): sub_3A9CA (window, 0x80B + row, the entry's name), then sub_3A8EA states 2, 0 and 5, and 1 when sub_5F0A3 is nonzero
    public void ShowRow(int row)
    {
        var control = FirstRowControl + row;
        _screen.ButtonText(control, Entry(row).Name);
        _screen.ControlState(control, GuiButtonState.Check);
        _screen.ControlState(control, GuiButtonState.Enable);
        _screen.ControlState(control, GuiButtonState.Release);
        if (IsInParty(row))
        {
            _screen.ControlState(control, GuiButtonState.Disable);
        }
    }

    /// <summary>A row is the chosen one: its button is enabled and the name field shows its name.</summary>
    // orig: sub_5F0E3 exe 0x545D3 (row): sub_3A8EA (window, 0x80B + row, 0) and sub_3D896 (window, 0xFA4, the entry's name)
    public void Choose(int row)
    {
        _screen.ControlState(FirstRowControl + row, GuiButtonState.Enable);
        _screen.SetNameField(Entry(row).Name);
    }

    /// <summary>
    /// Selects the first saved character who is not in the party: from the selected row down the visible rows, then once more from the top of the list; when
    /// there is none the selection is -1.
    /// </summary>
    // orig: sub_5E6D0 exe 0x53BC0: the display hold (DS:0BB8 incremented); while the selected row is below 10 and the row plus the scroll position below the
    // count, the four party records' ids are compared with the entry's; no match: sub_5F0E3 (the row), the row button state 4 and the search ends, else the
    // next row; nothing found the first time: the row and the scroll position are zeroed and the search runs again; nothing again: the row is -1; sub_284FD (0)
    // C: the selected row and the scroll position are signed words
    public void SelectFirstOutsideParty()
    {
        var found = false;
        var again = false;
        _screen.Hold();
        while (true)
        {
            while (Selected < Rows && Selected + Top < Count)
            {
                if (!IsInParty(Selected))
                {
                    Choose(Selected);
                    _screen.ControlState(Selected + FirstRowControl, GuiButtonState.Press);
                    found = true;
                    break;
                }
                Selected++;
            }
            if (found)
            {
                break;
            }
            if (!again)
            {
                Selected = Top = 0;
                again = true;
                continue;
            }
            Selected = -1;
            break;
        }
        _screen.Refresh(0);
    }

    /// <summary>
    /// Deletes the selected saved character from the file: the file's CACT chunk that holds its id is emptied (deleted and written again as a zero word).
    /// </summary>
    // orig: sub_5F5D1 exe 0x54AC1: sub_71419 (open); the id is the selected entry's (DS:0389 set) or the word +6 of the combat record numbered by the entry's chunk
    // number; the chunks 1..19 in turn are read (vm_resource_read, CACT) until one holds that nonzero id; when there is one, sub_33554 selects the file, sub_33BA0
    // deletes the chunk and sub_336C4 writes it again as the word 0 (2 bytes), and sub_71455 closes the file
    // BUG: the entry is the one at the selected row without the scroll position, so a scrolled list deletes another character; the file is not closed again when no
    // chunk holds the id
    // DIVERGENCE: an entry outside the allocation (the selection -1) reads as an empty one
    public void DeleteSaved()
    {
        var found = -1;
        _file.Open();
        // FIX(sub_5F5D1-roster-delete-scroll): the entry is the one at the selected row of the scrolled list, and the file is closed again when no chunk holds its id
        var index = world.Fixed ? Selected + Top : Selected;
        var entry = (uint)index < Capacity ? Entries[index] : RosterEntry.Empty;
        var target = Mode != 0
            ? entry.Id
            : BinaryPrimitives.ReadInt16LittleEndian(world.CombatRecords.Combatant(entry.Resource)[CombatRecords.ExternalId..]);
        for (var resource = FirstResource; resource < ResourceLimit && found == -1; resource++)
        {
            if (_file.ReadId(resource) is { } id && id != 0 && id == target)
            {
                found = resource;
            }
        }
        if (found == -1)
        {
            if (world.Fixed)
            {
                _file.Close();
            }
            return;
        }
        if (_file.Select())
        {
            _file.DeleteChunk(found);
            _file.WriteId(found, 0);
        }
        _file.Close();
    }

    /// <summary>The window's paint callback: the roster's picture at the window's corner.</summary>
    /// <param name="windowX">the window's x (the word +150 of its record)</param>
    /// <param name="windowY">the window's y (the word +152)</param>
    /// <returns>0</returns>
    // orig: sub_5E6B0 exe 0x53BA0 (window): sub_7BC93 (0x11, the window's word +150, its word +152, 0); returns 0
    public int Paint(int windowX, int windowY)
    {
        _screen.DrawBitmap(BackgroundBitmap, windowX, windowY);
        return 0;
    }

    private static string Text(ReadOnlySpan<byte> bytes)
    {
        var end = bytes.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? bytes : bytes[..end]);
    }
}
