using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using CharacterRoster = DarkSun.Core.Frontend.CharacterRoster;

namespace DarkSun.Core.Tests;

/// <summary>
/// Removing a character from the party (sub_5F38C exe 0x5487C), worked out from the matched C over <see cref="PartsWorld"/>, a roster whose entries are set by hand and
/// fakes that log the export and the name field; the original has no captured case for it.
/// </summary>
public sealed class PartyRemovalTests
{
    private sealed class Screen(List<string> log) : IRosterScreen
    {
        public void ControlState(int control, int state)
        {
        }

        public void ButtonText(int control, string text)
        {
        }

        public void SetNameField(string text) => log.Add($"name {text}");

        public void Hold()
        {
        }

        public void Refresh(int force)
        {
        }

        public void DrawBitmap(int bitmap, int x, int y)
        {
        }
    }

    private sealed class File(List<string> log) : ISavedCharacterFile
    {
        public void Open() => log.Add("open");

        public void Close() => log.Add("close");

        public short? ReadId(int resource) => null;

        public bool Load(int slot, int resource) => false;

        public bool Select() => true;

        public void DeleteChunk(int resource)
        {
        }

        public void WriteId(int resource, short value) => log.Add($"write CACT {resource} {value}");
    }

    private sealed class Chunks : ICharacterChunks
    {
        public byte[]? Read(uint tag, int id) => null;

        public void Delete(uint tag, int id)
        {
        }

        public bool Write(uint tag, int id, ReadOnlySpan<byte> bytes) => true;
    }

    private sealed class Rig
    {
        public Rig()
        {
            World = new PartsWorld();
            var w = World.World;
            Roster = new CharacterRoster(w, new Screen(Log), new File(Log));
            Removal = new PartyRemoval(w, Roster, new Screen(Log), new CharacterExport(w, new File(Log), new Chunks(), new SlotSpellChunks(w, new Chunks())));
            for (var member = 0; member < 4; member++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(World.Combat.AsSpan(member * 58 + 6), (short)(-1 - member));
                w.Actors.SetVisibleIndex(member, -1);
                w.Statuses.SetAt(member, 1);
            }
            w.PlaceFollowers = true;                                                // the selection takes over without placing the followers
        }

        public PartsWorld World { get; }
        public List<string> Log { get; } = [];
        public CharacterRoster Roster { get; }
        public PartyRemoval Removal { get; }
    }

    [Fact]
    public void WithoutTheFlagTheSelectedActorOfThePartyScreensIsExportedAndEmptied()
    {
        var rig = new Rig();
        var w = rig.World.World;
        w.Inventory.State.SelectedActor = 2;
        w.Registers.SelectedActor = 0;
        w.Spells.LearnPower(2, 5);
        w.Spells.Enhance(2, 5);
        w.Spells.Enhance(2, 5);
        for (var i = 0; i < 6; i++)
        {
            w.Spells.Spheres[2 * 7 + i] = 0x77;
        }
        w.Spells.Spheres[2 * 7 + 6] = 0x55;
        w.Spells.Spheres[3 * 7] = 0x66;                                             // the next slot's flags stay
        rig.Removal.Remove(false);
        Assert.Equal("open", rig.Log[0]);                                           // the export ran: no chunk holds the id, so the last free one (19) takes it
        Assert.Contains("write CACT 19 -3", rig.Log);
        Assert.DoesNotContain(rig.Log, line => line.StartsWith("name"));
        Assert.Equal(0, w.Registers.SelectedActor);                                 // not the leader: the leader stays
        Assert.Equal(8, w.Statuses.Get(2));
        Assert.Equal(new byte[] { 0, 0, 0, 0, 0, 0, 0x55 }, w.Spells.Spheres.AsSpan(2 * 7, 7).ToArray());
        Assert.Equal(0x66, w.Spells.Spheres[3 * 7]);
        Assert.Equal(2, w.Spells.Level(2, 5));                                      // one level of each power is taken: 3 -> 2
    }

    [Fact]
    public void WithTheFlagTheSlotIsTheChunkNumberOfTheSelectedEntryAndItsNameIsShown()
    {
        var rig = new Rig();
        var w = rig.World.World;
        rig.Roster.Entries[1] = new RosterEntry(-4, 3, "Dara");
        rig.Roster.Selected = 1;
        rig.Roster.Top = 5;                                                         // the scroll position is not added
        rig.Roster.Entries[6] = new RosterEntry(-2, 0, "Other");
        w.Inventory.State.SelectedActor = 1;
        rig.Removal.Remove(true);
        Assert.Equal("name Dara", rig.Log[0]);
        Assert.Equal(8, w.Statuses.Get(3));                                         // slot 3, the entry's chunk number
        Assert.Equal(1, w.Statuses.Get(1));                                         // slot 1, the selected actor of the screens, is not touched
    }

    [Fact]
    public void WhenTheLeaderGoesTheFirstOtherMemberInThePartyLeads()
    {
        var rig = new Rig();
        var w = rig.World.World;
        w.Inventory.State.SelectedActor = 0;
        w.Registers.SelectedActor = 0;
        rig.Removal.Remove(false);
        Assert.Equal(1, w.Registers.SelectedActor);
        Assert.Equal(8, w.Statuses.Get(0));
    }

    [Fact]
    public void WhenOnlyTheLeaderIsLeftTheLeaderStays()
    {
        var rig = new Rig();
        var w = rig.World.World;
        for (var member = 1; member < 4; member++)
        {
            rig.World.Handle(member, ObjectKind.None, 0);
        }
        w.Inventory.State.SelectedActor = 0;
        w.Registers.SelectedActor = 0;
        rig.Removal.Remove(false);
        Assert.Equal(0, w.Registers.SelectedActor);
    }

    [Fact]
    public void ASelectionOutsideTheEntriesReadsAsAnEmptyEntry()
    {
        var rig = new Rig();
        rig.Roster.Selected = -1;
        rig.World.World.Inventory.State.SelectedActor = 1;
        rig.Removal.Remove(true);
        Assert.Equal("name ", rig.Log[0]);
        Assert.Equal(8, rig.World.World.Statuses.Get(0));                           // the empty entry's chunk number 0
    }
}
