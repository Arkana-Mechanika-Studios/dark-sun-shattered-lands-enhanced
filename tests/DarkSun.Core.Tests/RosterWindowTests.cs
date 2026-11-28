using DarkSun.Core.Text;
using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using CharacterRoster = DarkSun.Core.Frontend.CharacterRoster;

namespace DarkSun.Core.Tests;

/// <summary>
/// The roster window (the opener sub_5E7C7 as matched C, the message handler sub_5EA68 and the add sub_5F142 as named assembly) over <see cref="PartsWorld"/>, a
/// fake saved-character file and a screen that logs every call. The expectations are worked out from the code and the jump tables of the handler; the original
/// has no captured case for the roster.
/// </summary>
public sealed class RosterWindowTests
{
    private const int Slot = 2;

    private sealed class Screen(List<string> log) : IRosterScreen
    {
        public int MenuAnswer { get; set; }

        public void ControlState(int control, int state) => log.Add($"state {control:X} {state}");

        public void ButtonText(int control, string text) => log.Add($"text {control:X} {text}");

        public void SetNameField(string text) => log.Add($"name {text}");

        public void Hold() => log.Add("hold");

        public void Refresh(int force) => log.Add($"refresh {force}");

        public void DrawBitmap(int bitmap, int x, int y) => log.Add($"bitmap {bitmap}");

        public void Delay(int frames) => log.Add($"delay {frames}");

        public void RedrawWindow() => log.Add("redraw window");

        public void OpenWindow() => log.Add("window opened");

        public void SetControlIcon(int control, int icon) => log.Add($"icon {control:X} {icon:X}");

        public void SetPaintCallback() => log.Add("paint callback");

        public int ButtonMenu(int x, int y, bool cancelAllowed, string title, string[] labels)
        {
            log.Add($"menu {x:X} {y:X} {cancelAllowed} {title} {string.Join("/", labels)}");
            return MenuAnswer;
        }

        public void Leave() => log.Add("leave");
    }

    // chunk n of the file holds an id word and a character that loads into the party slot the roster works on
    private sealed class File(PartsWorld w, List<string> log) : ISavedCharacterFile
    {
        public Dictionary<int, (short Id, string Name)> Characters { get; } = [];

        public void Open() => log.Add("file open");

        public void Close() => log.Add("file close");

        public short? ReadId(int resource) => Characters.TryGetValue(resource, out var c) ? c.Id : null;

        public bool Load(int slot, int resource)
        {
            log.Add($"load {slot} {resource}");
            if (!Characters.TryGetValue(resource, out var c))
            {
                return false;
            }
            var record = w.Combat.AsSpan(slot * 58, 58);
            BinaryPrimitives.WriteInt16LittleEndian(record[6..], c.Id);
            record[0x28..0x38].Clear();
            Encoding.Latin1.GetBytes(c.Name).CopyTo(record[0x28..]);
            return true;
        }

        public bool Select() => true;

        public void DeleteChunk(int resource)
        {
            log.Add($"delete {resource}");
            Characters.Remove(resource);
        }

        public void WriteId(int resource, short value) => log.Add($"write {resource} {value}");
    }

    private sealed class Chunks : ICharacterChunks
    {
        public byte[]? Read(uint tag, int id) => tag == SlotSpellChunks.SpellTag ? Enumerable.Repeat((byte)0x31, 0x8A).ToArray() : null;

        public void Delete(uint tag, int id)
        {
        }

        public bool Write(uint tag, int id, ReadOnlySpan<byte> bytes) => true;
    }

    private sealed class Rig
    {
        public Rig(params (int Chunk, short Id, string Name)[] characters)
        {
            World = new PartsWorld();
            World.World.InterfaceData = SheetExecutable.Data();
            World.World.CombatHost = new LogHost(Log);
            Screen = new Screen(Log);
            File = new File(World, Log);
            foreach (var (chunk, id, name) in characters)
            {
                File.Characters[chunk] = (id, name);
            }
            Roster = new CharacterRoster(World.World, Screen, File);
            Add = new RosterMemberAdd(World.World, Roster, Screen, File, new SlotSpellChunks(World.World, new Chunks()));
            Window = new RosterWindow(World.World, Roster, Screen, Add);
            // the slot the roster works on holds no character yet (a vacated party slot): its handle names no object
            World.Handle(Slot, ObjectKind.None, 0);
            // the party's four character records name nobody the file lists
            for (var member = 0; member < 4; member++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(World.Characters.AsSpan(member * 71 + 16), (short)(1000 + member));
            }
        }

        public PartsWorld World { get; }
        public List<string> Log { get; } = [];
        public Screen Screen { get; }
        public File File { get; }
        public CharacterRoster Roster { get; }
        public RosterMemberAdd Add { get; }
        public RosterWindow Window { get; }

        public void Party(int member, short id) =>
            BinaryPrimitives.WriteInt16LittleEndian(World.Characters.AsSpan(member * 71 + 16), id);

        public int Press(int control)
        {
            Log.Clear();
            return Window.Handle(GuiMessage.ControlPressed(control));
        }

        public int Key(int key)
        {
            Log.Clear();
            return Window.Handle(GuiMessage.KeyPressed(key));
        }
    }

    // ---- the opener sub_5E7C7

    [Fact]
    public void OpeningListsTheCharactersMakesTheWindowAndSelectsTheFirstOneOutsideTheParty()
    {
        var rig = new Rig((2, 77, "Aldo"), (5, 91, "Brin"));
        rig.Party(0, 77);
        rig.Window.Open(Slot);
        Assert.Equal(Slot, rig.World.World.Inventory.State.SelectedActor);
        Assert.Equal(1, rig.Roster.Mode);
        Assert.Equal(1, rig.Roster.Selected);                                       // Aldo is in the party: the selection goes on to Brin
        var log = string.Join("|", rig.Log);
        Assert.StartsWith("file open|", log);
        // the order of the window work: hold, the window, its two icons, the ten rows, the selection, the paint callback, the redraw, the refresh
        var order = new[] { "hold", "window opened", "icon 808 1794", "icon 809 1795", "text 80B Aldo", "text 814 ", "paint callback", "redraw window", "refresh 1" };
        var at = -1;
        foreach (var step in order)
        {
            var next = rig.Log.IndexOf(step, at + 1);
            Assert.True(next > at, $"{step} comes after the step before it");
            at = next;
        }
        Assert.Contains("state 80C 4", rig.Log);                                    // Brin's row is pressed
        Assert.Contains("name Brin", rig.Log);
        Assert.Contains("prompt 1771 1", rig.World.Host.Log);
        Assert.DoesNotContain("leave", rig.Log);
    }

    [Fact]
    public void OpeningWithNoCharactersTellsSoAndLeaves()
    {

        var rig = new Rig();
        rig.Window.Open(Slot);
        Assert.Equal(-1, rig.Roster.Selected);
        Assert.Equal([("message " + OriginalText.Get(OriginalMessage.NoCharacters)), "leave"], rig.Log.Skip(rig.Log.IndexOf("refresh 1") + 1).ToArray());
    }

    // ---- the handler sub_5EA68

    [Fact]
    public void AMessageThatIsNeitherAKeyNorAControlIsNotTheRosters()
    {
        var rig = new Rig((2, 77, "Aldo"));
        rig.Window.Open(Slot);
        rig.Log.Clear();
        Assert.Equal(-1, rig.Window.Handle(GuiMessage.Of(GuiEvent.Close)));
        Assert.Equal(0, rig.Window.Handle(GuiMessage.KeyPressed(0x3920)));
        Assert.Equal(0, rig.Window.Handle(GuiMessage.ControlPressed(0x2222)));
        Assert.Empty(rig.Log);
    }

    private static Rig ThreeCharacters()
    {
        var rig = new Rig((2, 77, "Aldo"), (5, 91, "Brin"), (7, 55, "Cara"));
        rig.Window.Open(Slot);
        return rig;
    }

    [Fact]
    public void TheDownKeyMovesToTheNextRowAndPassesOverACharacterInTheParty()
    {
        var rig = ThreeCharacters();
        rig.Party(1, 91);
        rig.Roster.ShowRow(1);
        Assert.Equal(0, rig.Key(BiosKey.Down));
        // Brin is in the party: the selection goes on to Cara; the old row is released, the new one pressed and chosen
        Assert.Equal(2, rig.Roster.Selected);
        Assert.Equal(["state 80B 5", "state 80D 4", "state 80D 0", "name Cara", "refresh 1"], rig.Log);
    }

    [Fact]
    public void TheDownKeyAtTheLastCharacterWrapsToTheTop()
    {
        var rig = ThreeCharacters();
        rig.Key(BiosKey.Down);
        rig.Key(BiosKey.Down);
        Assert.Equal(2, rig.Roster.Selected);
        rig.Key(BiosKey.Down);
        Assert.Equal(0, rig.Roster.Selected);
        Assert.Equal(0, rig.Roster.Top);
        Assert.Equal("refresh 1", rig.Log[^1]);
    }

    [Fact]
    public void TheUpKeyMovesBackAndWrapsAtTheFirstRow()
    {
        var rig = ThreeCharacters();
        rig.Key(BiosKey.Down);
        Assert.Equal(1, rig.Roster.Selected);
        rig.Key(BiosKey.Up);
        Assert.Equal(0, rig.Roster.Selected);
        Assert.Equal(["state 80C 5", "state 80B 4", "state 80B 0", "name Aldo", "refresh 1"], rig.Log);
        rig.Key(BiosKey.Up);
        Assert.Equal(0, rig.Roster.Selected);                                       // the first row of the first page: the list wraps to its top
    }

    [Fact]
    public void TheDownKeyAtTheTenthRowScrollsByAPage()
    {
        var rig = new Rig(Enumerable.Range(1, 15).Select(i => (i, (short)(100 + i), $"C{i:D2}")).ToArray());
        rig.Window.Open(Slot);
        for (var i = 0; i < 9; i++)
        {
            rig.Key(BiosKey.Down);
        }
        Assert.Equal(9, rig.Roster.Selected);
        rig.Key(BiosKey.Down);
        // the page grows by 10 but is cut to the count less 10 (5): the scroll position takes it and the row is the old position less it, less one
        Assert.Equal(5, rig.Window.Page);
        Assert.Equal(5, rig.Roster.Top);
        Assert.Equal(3, rig.Roster.Selected);                                       // position 9 less 5 less 1, and then the selection of the first one outside the party
        Assert.Equal("refresh 1", rig.Log[^1]);
    }

    [Fact]
    public void TheArrowsScrollAPageWithoutARefresh()
    {
        // the list holds the chunks 1 to 19 of the file: nineteen characters
        var rig = new Rig(Enumerable.Range(1, 19).Select(i => (i, (short)(100 + i), $"C{i:D2}")).ToArray());
        rig.Window.Open(Slot);
        Assert.Equal(0, rig.Press(RosterWindow.PageDownControl));
        Assert.Equal(9, rig.Window.Page);                                           // 10 cut to the count less 10
        Assert.Equal(9, rig.Roster.Top);
        Assert.DoesNotContain("refresh 1", rig.Log);
        Assert.Contains("text 80B C10", rig.Log);
        rig.Press(RosterWindow.PageDownArrow);
        Assert.Equal(9, rig.Window.Page);
        rig.Press(RosterWindow.PageUpControl);
        Assert.Equal(0, rig.Window.Page);                                           // 9 less 10, not below 0
        rig.Press(RosterWindow.PageUpArrow);
        Assert.Equal(0, rig.Window.Page);
        Assert.Equal(0, rig.Roster.Top);
    }

    [Fact]
    public void ARowButtonReleasesTheOldRowAndChoosesTheNewOne()
    {
        var rig = ThreeCharacters();
        Assert.Equal(0, rig.Press(0x80D));
        Assert.Equal(2, rig.Roster.Selected);
        Assert.Equal(["state 80B 5", "state 80D 4", "state 80D 0", "name Cara", "refresh 1"], rig.Log);
    }

    [Fact]
    public void TheExitButtonAndTheEscapeKeyPressPauseReleaseAndLeave()
    {
        var rig = ThreeCharacters();
        string[] expected = ["state 80A 4", "refresh 1", "delay 15", "state 80A 5", "refresh 1", "leave"];
        rig.Press(RosterWindow.ExitControl);
        Assert.Equal(expected, rig.Log);
        rig.Key(BiosKey.Escape);
        Assert.Equal(expected, rig.Log);
    }

    [Fact]
    public void TheAddButtonAddsTheSelectedCharacterAndLeaves()
    {
        var rig = ThreeCharacters();
        var created = new List<string>();
        rig.Add.Create = (template, handle, x, y, z, placementClass, flags) =>
        {
            created.Add($"create {template} {handle} {x} {y} {z} {placementClass} {flags}");
            return handle;
        };
        rig.Press(RosterWindow.AddControl);
        Assert.Single(created);
        Assert.Equal(["state 809 4", "refresh 1", "file open"], rig.Log.Take(3));
        Assert.Equal(["file close", "delay 15", "state 809 5", "refresh 1", "leave"], rig.Log.Skip(rig.Log.IndexOf("file close")));
        // the enter key does the same
        rig.Key(BiosKey.Enter);
        Assert.Equal(2, created.Count);
        Assert.Equal("leave", rig.Log[^1]);
    }

    [Fact]
    public void AddWithNothingSelectedTellsSoAndLeaves()
    {

        var rig = new Rig();
        rig.Window.Open(Slot);
        rig.Press(RosterWindow.AddControl);
        Assert.Equal([("message " + OriginalText.Get(OriginalMessage.NoCharacters)), "leave"], rig.Log);
    }

    [Fact]
    public void TheDeleteButtonAsksAndDeletesOnYes()
    {

        var rig = ThreeCharacters();
        rig.Screen.MenuAnswer = 1;
        rig.Press(RosterWindow.DeleteControl);
        Assert.Equal("state 831 4", rig.Log[0]);
        Assert.Equal(("menu 5C 47 True " + OriginalText.Get(OriginalMessage.DeletePerson) + " YES/NO/CANCEL"), rig.Log[2]);
        Assert.Contains("delete 2", rig.Log);                                       // the selected row's character: chunk 2
        Assert.Equal(2, rig.Roster.Count);
        Assert.Equal(["state 831 5", "redraw window", "refresh 1"], rig.Log.TakeLast(3));
        Assert.DoesNotContain("leave", rig.Log);
    }

    [Fact]
    public void TheDeleteButtonDeletesNothingOnNoOrCancel()
    {
        var rig = ThreeCharacters();
        rig.Screen.MenuAnswer = 2;
        rig.Press(RosterWindow.DeleteControl);
        Assert.DoesNotContain(rig.Log, line => line.StartsWith("delete", StringComparison.Ordinal));
        Assert.Equal(3, rig.Roster.Count);
        Assert.Equal(["state 831 5", "redraw window", "refresh 1"], rig.Log.TakeLast(3));
    }

    [Fact]
    public void DeletingTheLastCharacterTellsThereAreNoneAndLeaves()
    {

        var rig = new Rig((2, 77, "Aldo"));
        rig.Window.Open(Slot);
        rig.Screen.MenuAnswer = 1;
        rig.Press(RosterWindow.DeleteControl);
        Assert.Equal(-1, rig.Roster.Selected);
        Assert.Equal([("message " + OriginalText.Get(OriginalMessage.NoCharacters)), "leave"], rig.Log.TakeLast(2));
    }

    // ---- the add sub_5F142

    [Fact]
    public void AddingLoadsTheCharacterIntoTheSlotAndPlacesItParkedWhenItDoesNotLead()
    {
        var rig = ThreeCharacters();
        PartsWorld.Word(rig.World.Combat, Slot * 58 + 0x18, 5);                    // the slot's combat record names the template 5
        rig.World.Combat[Slot * 58 + 28] = 3;                                       // and a status of 3
        var created = new List<string>();
        rig.Add.Create = (template, handle, x, y, z, placementClass, flags) =>
        {
            created.Add($"create {template} {handle} {x} {y} {z} {placementClass} {flags}");
            return handle;
        };
        rig.Log.Clear();
        rig.World.World.Registers.SelectedActor = 0;
        rig.Add.Add();
        Assert.Equal(["file open", "name Aldo", $"load {Slot} 2"], rig.Log.Take(3));
        // slot 2 is not the selected actor 0 and the followers are not placed: the parked place 0x840, 0x660 and no height; the template is 5 + 0x12C
        Assert.Equal([$"create {0x131} {Slot} {0x840} {0x660} 0 7 0"], created);
        Assert.Equal(3, rig.World.World.Statuses.Bytes[Slot]);
        Assert.Equal(0, rig.World.World.Orders.Kind(Slot));
        Assert.Equal(PathTable.NoDirection, rig.World.World.Paths.Direction(Slot));
        Assert.Equal(0x80, rig.World.World.Actors.RecordBytes(Slot)[0] & 0x80);     // hidden: it is parked
        Assert.Equal("file close", rig.Log[^1]);
    }

    [Fact]
    public void AMemberWhoLeadsIsPlacedAtThePartyPlaceAndShown()
    {
        var rig = ThreeCharacters();
        var created = new List<string>();
        rig.Add.Create = (template, handle, x, y, z, placementClass, flags) =>
        {
            created.Add($"create {template} {handle} {x} {y} {z} {placementClass} {flags}");
            return handle;
        };
        rig.World.World.Registers.SelectedActor = Slot;
        rig.World.World.Actors.SetVisibleIndex(Slot, -1);                           // not on the map yet: the party's place is used
        rig.World.World.Actors.RecordBytes(Slot)[0] = 0xFF;
        rig.Add.PartyPlace = () => (111, 222);
        rig.Add.Add();
        Assert.Equal([$"create {0x12C} {Slot} 111 222 0 7 0"], created);
        Assert.Equal(0x7F, rig.World.World.Actors.RecordBytes(Slot)[0]);
    }

    [Fact]
    public void AddingReadsTheSpellTablesOfTheSavedCharacterIntoTheSlot()
    {
        var rig = ThreeCharacters();
        rig.Add.Create = (template, handle, x, y, z, placementClass, flags) => handle;
        rig.Add.Add();
        Assert.Equal(0x31, rig.World.World.CombatAi.Book.PartyBytes[Slot * 0x8A]);
    }
}
