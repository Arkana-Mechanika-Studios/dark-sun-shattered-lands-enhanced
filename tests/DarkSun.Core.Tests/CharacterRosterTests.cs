using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>
/// The roster of saved characters (sub_5E908, sub_5E6D0, sub_5EFD4, sub_5F0A3, sub_5F0E3, sub_5E6B0) on a world with a fake saved-character file and a
/// recording screen. The expectations are worked out from the matched C; the original has no captured case for the roster.
/// </summary>
public sealed class CharacterRosterTests
{
    private const int Spare = 5;

    private sealed class Screen : IRosterScreen
    {
        public List<string> Calls { get; } = [];

        public void ControlState(int control, int state) => Calls.Add($"state {control:X} {state}");

        public void ButtonText(int control, string text) => Calls.Add($"text {control:X} {text}");

        public void SetNameField(string text) => Calls.Add($"name {text}");

        public void Hold() => Calls.Add("hold");

        public void Refresh(int force) => Calls.Add($"refresh {force}");

        public void DrawBitmap(int bitmap, int x, int y) => Calls.Add($"bitmap {bitmap} {x} {y}");
    }

    // chunk n of the file holds an id word and, when it loads, a character with the given external id and name in the spare slot's combat record
    private sealed class File(ChampionRig rig) : ISavedCharacterFile
    {
        public Dictionary<int, (short ChunkId, short Id, string Name, bool Loads)> Characters { get; } = [];

        public List<string> Calls { get; } = [];

        public bool CanSelect { get; set; } = true;

        public void Open() => Calls.Add("open");

        public void Close() => Calls.Add("close");

        public short? ReadId(int resource) => Characters.TryGetValue(resource, out var c) ? c.ChunkId : null;

        public bool Load(int slot, int resource)
        {
            Calls.Add($"load {slot} {resource}");
            if (!Characters.TryGetValue(resource, out var c) || !c.Loads)
            {
                return false;
            }
            var record = rig.Combat.AsSpan(slot * ChampionRig.CombatStride, ChampionRig.CombatStride);
            BinaryPrimitives.WriteInt16LittleEndian(record[6..], c.Id);
            Encoding.Latin1.GetBytes(c.Name).CopyTo(record[0x28..]);
            record[0x28 + c.Name.Length] = 0;
            return true;
        }

        public bool Select()
        {
            Calls.Add("select");
            return CanSelect;
        }

        public void DeleteChunk(int resource) => Calls.Add($"delete {resource}");

        public void WriteId(int resource, short value) => Calls.Add($"write {resource} {value}");
    }

    private static (CharacterRoster Roster, Screen Screen, File File, ChampionRig Rig) Make()
    {
        var rig = new ChampionRig();
        rig.World.Inventory.State.SelectedActor = Spare;
        var screen = new Screen();
        var file = new File(rig);
        file.Characters[2] = (1, 77, "Aldo", true);
        file.Characters[5] = (0, 55, "Ghost", true);
        file.Characters[7] = (3, 66, "Lost", false);
        file.Characters[9] = (4, 91, "Brin", true);
        return (new CharacterRoster(rig.World, screen, file), screen, file, rig);
    }

    private static void PartyIds(ChampionRig rig, params short[] ids)
    {
        for (var member = 0; member < ids.Length; member++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(rig.Characters.AsSpan(member * ChampionRig.CharacterStride + 16), ids[member]);
        }
    }

    [Fact]
    public void BuildListsTheCharactersWhoseChunkHasAnIdAndLoads()
    {
        var (roster, _, file, _) = Make();
        roster.Build(CharacterRoster.Capacity);
        Assert.Equal(2, roster.Count);
        Assert.Equal(new RosterEntry(77, 2, "Aldo"), roster.Entries[0]);
        Assert.Equal(new RosterEntry(91, 9, "Brin"), roster.Entries[1]);
        Assert.Equal(RosterEntry.Empty, roster.Entries[2]);
        // the file is opened once; a chunk with no id is not tried, one that fails to load is
        Assert.Equal(["open", "load 5 2", "load 5 7", "load 5 9", "close"], file.Calls);
    }

    [Fact]
    public void BuildEmptiesTheEntriesItIsToldToAndNoMore()
    {
        var (roster, _, file, _) = Make();
        roster.Build(CharacterRoster.Capacity);
        file.Characters.Clear();
        roster.Build(1);
        Assert.Equal(0, roster.Count);
        Assert.Equal(RosterEntry.Empty, roster.Entries[0]);
        // the second entry is left as it was
        Assert.Equal("Brin", roster.Entries[1].Name);
    }

    [Fact]
    public void ACharacterIsInThePartyWhenOneOfTheFourMembersHasItsId()
    {
        var (roster, _, _, rig) = Make();
        roster.Build(CharacterRoster.Capacity);
        PartyIds(rig, 1, 2, 91, 3);
        Assert.False(roster.IsInParty(0));
        Assert.True(roster.IsInParty(1));
        // the fifth record is not a member
        rig.Characters[4 * ChampionRig.CharacterStride + 16] = 77;
        Assert.False(roster.IsInParty(0));
    }

    [Fact]
    public void ARowIsReadFromTheScrollPosition()
    {
        var (roster, _, _, _) = Make();
        roster.Build(CharacterRoster.Capacity);
        roster.Top = 1;
        Assert.Equal("Brin", roster.Entry(0).Name);
        Assert.Equal(RosterEntry.Empty, roster.Entry(1));
        // past the twenty entries
        Assert.Equal(RosterEntry.Empty, roster.Entry(40));
    }

    [Fact]
    public void ShowRowSetsTheTextAndThenTheStatesAndDimsAMemberOfTheParty()
    {
        var (roster, screen, _, rig) = Make();
        roster.Build(CharacterRoster.Capacity);
        PartyIds(rig, 1, 2, 3, 4);
        roster.ShowRow(1);
        Assert.Equal(["text 80C Brin", "state 80C 2", "state 80C 0", "state 80C 5"], screen.Calls);
        screen.Calls.Clear();
        PartyIds(rig, 91, 0, 0, 0);
        roster.ShowRow(1);
        Assert.Equal(["text 80C Brin", "state 80C 2", "state 80C 0", "state 80C 5", "state 80C 1"], screen.Calls);
    }

    [Fact]
    public void ChooseEnablesTheRowAndPutsItsNameInTheNameField()
    {
        var (roster, screen, _, _) = Make();
        roster.Build(CharacterRoster.Capacity);
        roster.Choose(0);
        Assert.Equal(["state 80B 0", "name Aldo"], screen.Calls);
    }

    [Fact]
    public void TheFirstSelectionIsTheFirstCharacterWhoIsNotInTheParty()
    {
        var (roster, screen, _, rig) = Make();
        roster.Build(CharacterRoster.Capacity);
        PartyIds(rig, 77, 0, 0, 0);
        screen.Calls.Clear();
        roster.SelectFirstOutsideParty();
        Assert.Equal(1, roster.Selected);
        Assert.Equal(["hold", "state 80C 0", "name Brin", "state 80C 4", "refresh 0"], screen.Calls);
    }

    [Fact]
    public void WithEveryoneInThePartyTheSelectionIsMinusOneAfterAGoOverFromTheTop()
    {
        var (roster, screen, _, rig) = Make();
        roster.Build(CharacterRoster.Capacity);
        PartyIds(rig, 77, 91, 0, 0);
        roster.Selected = 1;
        roster.Top = 1;
        screen.Calls.Clear();
        roster.SelectFirstOutsideParty();
        Assert.Equal(-1, roster.Selected);
        Assert.Equal(0, roster.Top);
        Assert.Equal(["hold", "refresh 0"], screen.Calls);
    }

    [Fact]
    public void ASelectionPastTheVisibleRowsIsRetriedFromTheTop()
    {
        var (roster, screen, _, rig) = Make();
        roster.Build(CharacterRoster.Capacity);
        PartyIds(rig, 91, 0, 0, 0);
        roster.Selected = 10;
        roster.Top = 1;
        screen.Calls.Clear();
        roster.SelectFirstOutsideParty();
        Assert.Equal(0, roster.Selected);
        Assert.Equal(["hold", "state 80B 0", "name Aldo", "state 80B 4", "refresh 0"], screen.Calls);
    }

    [Fact]
    public void ThePaintCallbackDrawsThePictureAtTheWindowsCornerAndReturnsZero()
    {
        var (roster, screen, _, _) = Make();
        Assert.Equal(0, roster.Paint(60, 40));
        Assert.Equal(["bitmap 17 60 40"], screen.Calls);
    }

    [Fact]
    public void WithoutAFileOrAScreenTheRosterIsEmptyAndQuiet()
    {
        var rig = new ChampionRig();
        var roster = new CharacterRoster(rig.World);
        roster.Build(CharacterRoster.Capacity);
        roster.SelectFirstOutsideParty();
        roster.ShowRow(0);
        Assert.Equal(0, roster.Count);
        Assert.Equal(-1, roster.Selected);
    }

    [Fact]
    public void DeleteSavedEmptiesTheFirstChunkThatHoldsTheSelectedEntrysId()
    {
        var (roster, _, file, _) = Make();
        roster.Build(CharacterRoster.Capacity);
        // the file's chunks hold the words 1, 0, 3 and 4 (resources 2, 5, 7 and 9); an entry with the id 1 is the one of chunk 2
        roster.Entries[0] = new RosterEntry(1, 2, "Aldo");
        roster.Selected = 0;
        file.Calls.Clear();
        roster.DeleteSaved();
        Assert.Equal(["open", "select", "delete 2", "write 2 0", "close"], file.Calls);
    }

    [Fact]
    public void DeleteSavedFindsTheChunkByTheWordItHolds()
    {
        var (roster, _, file, _) = Make();
        roster.Build(CharacterRoster.Capacity);
        // an entry with the id 3 is the one of chunk 7
        roster.Entries[0] = new RosterEntry(3, 7, "Lost");
        roster.Selected = 0;
        file.Calls.Clear();
        roster.DeleteSaved();
        Assert.Equal(["open", "select", "delete 7", "write 7 0", "close"], file.Calls);
    }

    [Fact]
    public void DeleteSavedWritesNothingWhenTheFileCannotBeSelectedButStillCloses()
    {
        var (roster, _, file, _) = Make();
        roster.Build(CharacterRoster.Capacity);
        roster.Entries[0] = new RosterEntry(4, 9, "Brin");
        roster.Selected = 0;
        file.CanSelect = false;
        file.Calls.Clear();
        roster.DeleteSaved();
        Assert.Equal(["open", "select", "close"], file.Calls);
    }

    [Fact]
    public void DeleteSavedLeavesTheFileOpenWhenNoChunkHoldsTheId()
    {
        var (roster, _, file, _) = Make();
        roster.Build(CharacterRoster.Capacity);
        roster.Entries[0] = new RosterEntry(1234, 2, "None");
        roster.Selected = 0;
        file.Calls.Clear();
        roster.DeleteSaved();
        Assert.Equal(["open"], file.Calls);
    }

    [Fact]
    public void DeleteSavedTakesTheIdFromTheCombatRecordOfTheChunkNumberInTheOtherMode()
    {
        var (roster, _, file, rig) = Make();
        roster.Build(CharacterRoster.Capacity);
        roster.Mode = 0;
        // the entry's chunk number 3 names the combat record whose word +6 is 4: chunk 9 holds it
        roster.Entries[0] = new RosterEntry(999, 3, "Other");
        BinaryPrimitives.WriteInt16LittleEndian(rig.Combat.AsSpan(3 * ChampionRig.CombatStride + 6), 4);
        roster.Selected = 0;
        file.Calls.Clear();
        roster.DeleteSaved();
        Assert.Equal(["open", "select", "delete 9", "write 9 0", "close"], file.Calls);
    }

    [Fact]
    public void DeleteSavedUsesTheSelectedRowWithoutTheScrollPosition()
    {
        var (roster, _, file, _) = Make();
        roster.Build(CharacterRoster.Capacity);
        roster.Entries[1] = new RosterEntry(3, 7, "Lost");
        roster.Selected = 1;
        roster.Top = 1;
        file.Calls.Clear();
        roster.DeleteSaved();
        // the visible entry is entry 2, but entry 1 is the one deleted
        Assert.Equal(["open", "select", "delete 7", "write 7 0", "close"], file.Calls);
    }
}
