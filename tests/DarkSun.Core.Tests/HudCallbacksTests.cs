using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Audio;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>
/// The interface's common callbacks (overlay 176): the portrait callback (sub_79821), the party strip's (sub_7929B) and the main one (sub_79E43), all symbolic assembly. The original has
/// no captured case; the expectations are worked out from the code.
/// </summary>
public sealed class HudCallbacksTests
{
    private sealed class Rig
    {
        public Rig(short partyMode = 0, short sceneMode = 1)
        {
            Base = new EffectScreenOpenerTests.Rig(sceneMode);
            World = Base.World;
            var texts = new List<(int, string)>
            {
                (0x1AA3, OriginalText.Get(OriginalMessage.IsLeaderFormat)), (0x1AF5, "NOT YOUR TURN"), (0x1B13, "FIXED"), (0x1B2E, "CONTROL OFF"), (0x1B46, "CONTROL ON"), (0x1B5D, "EDITING"), (0x1AC1, "INACTIVE"),
                (0x1B77, "NEW"), (0x1B7B, "ADD"), (0x1B7F, "CANCEL"), (0x1B86, "FULL"), (0x1B9A, "OK"), (0x1BA7, "RENAME"), (0x1BB1, "EDIT"), (0x1BB6, "DROP"), (0x1BBB, "LVL"),
                (0x1BC0, "LAST"), (0x1BD5, "NOPE"), (0x1BDA, "REMOVE?"), (0x1BEF, "YES"), (0x1BF3, "NO"), (0x1BFF, "%d %d %d %d %d"), (0x1C12, "MEMORY"), (0x1C30, "FREE %ld"),
                (0x1C43, OriginalText.Get(OriginalMessage.GuardsFormat)), (0x1C4E, "%Fs WAITS"), (0x1C58, "NO SAVE"), (0x1C71, "MUSIC ON"), (0x1C7A, "MUSIC OFF"), (0x1C84, "EFFECTS"), (0x1C95, "SOUND OFF"),
                (0x1CA7, "ANIM ON"), (0x1CB5, "ANIM OFF"), (0x1CC4, "QUITC"), (0x1CCF, "QUIT?"), (0x1CE0, "SAVE"), (0x1CE5, "QUIT"), (0x0C7D, string.Empty),
            };
            World.InterfaceData = ExecutableRig.Data([.. texts]);
            World.CombatHost = new RecordingMenuHost();
            World.HudText.Window = Base.Canvas;
            Window = Bar();
            Base.Canvas.Controls = Window.Controls;
            Window.Controls.StateChanged = (id, state) => States.Add($"{id:X}={state}");
            Music = new MusicState();
            var engine = new SoundEngine(new SoundTable(), new SoundEngineTests.RecordingDevice(), Music.Driver);
            Audio = new AudioSettings(engine, Music);
            var screen = Base.Services with { PartyMode = () => partyMode };
            var actions = new HudActions(
                slot => Log.Add($"spells {slot}"), slot => Log.Add($"effects {slot}"), slot => Log.Add($"classes {slot}"), slot => Log.Add($"create {slot}"), slot => Log.Add($"edit {slot}"),
                slot => Log.Add($"roster {slot}"), () => RosterComplete, () => Log.Add("remove"), () => Log.Add("bar"), flag => Log.Add($"title {flag}"), () => Log.Add("save"),
                () => Log.Add("load"), () => Log.Add("options"), () => Log.Add("stop"), () => Log.Add("levels"), slot => Log.Add($"highlight {slot}"), () => 123456, () => Pointer,
                message => Forward("statistics", message), message => Forward("spells", message), message => Forward("effects", message), message => Forward("inventory", message));
            Hud = new HudCallbacks(World, new HudServices(screen, () => Active, (x, y, title, cancel, labels) =>
            {
                Menus.Add($"{x},{y} {title} {cancel} [{string.Join("|", labels.Select(label => label ?? "-"))}]");
                return Answers.Count > 0 ? Answers.Dequeue() : 0;
            }, Audio, Music, engine, actions));
            Active = Window;
            for (var member = 0; member < 4; member++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(World.CombatRecords.Character(member)[0x10..], 1);
                World.CombatRecords.Combatant(member)[CombatRecords.Status] = 1;
                Encoding.Latin1.GetBytes($"Member{member}").CopyTo(World.CombatRecords.Combatant(member)[0x28..]);
            }
        }

        public EffectScreenOpenerTests.Rig Base { get; }

        public GameWorld World { get; }

        public GuiOpenWindow Window { get; }

        public GuiOpenWindow? Active { get; set; }

        public HudCallbacks Hud { get; }

        public MusicState Music { get; }

        public AudioSettings Audio { get; }

        public bool RosterComplete { get; set; }

        public (int X, int Y) Pointer { get; set; } = (40, 24);

        public List<string> Log { get; } = [];

        public List<string> States { get; } = [];

        public List<string> Menus { get; } = [];

        public Queue<int> Answers { get; } = new();

        public int Closed { get; set; }

        public Action Close => () => Closed++;

        public RecordingMenuHost Host => (RecordingMenuHost)World.CombatHost;

        private int Forward(string screen, GuiMessage message)
        {
            Log.Add($"{screen} {message[0]}/{message[1]:X}/{message[9]}");
            return 0;
        }

        private static GuiOpenWindow Bar()
        {
            var controls = new List<GuiControlRecord>();
            foreach (var id in new[] { 0x283C, 0x283E, 0x2841, 0x2C28, 0x2C29, 0x2C2A, 0x2C06 }.Concat(Enumerable.Range(0x2C24, 4)).Concat(Enumerable.Range(0x2C2D, 4)).Concat(Enumerable.Range(0x2C31, 4)))
            {
                controls.Add(new GuiControlRecord("BUTN", id, 0, 0, 10, 10, Label: new string('\0', 8)));
            }
            var window = new GuiOpenWindow(new GuiControls(controls)) { Id = 6, Frame = new GuiRectangle(0, 0, 99, 59), Body = new GuiControlRecord("WIND", 0, 0, 0, 100, 60) };
            window.Clip.SetToRectangle(new GuiRectangle(0, 0, 319, 199));
            return window;
        }

        public Span<byte> Combat(int member) => World.CombatRecords.Combatant(member);

        public Span<byte> Character(int member) => World.CombatRecords.Character(member);

        public static GuiMessage Click(int control, int buttons = 0) => GuiMessage.Of(GuiEvent.Control, control, 0, 2, 14, 0, 0, 0, 0, buttons);

        public static GuiMessage Key(int key) => GuiMessage.KeyPressed(key);
    }

    private static string Expected(int x, int y, string title, string labels) => $"{x},{y} {title} 1 [{labels}]";

    // ---- the portrait callback (sub_79821)

    [Fact]
    public void ALeftClickSelectsThePortraitAndOnlyExchangesTheDisplay()
    {
        var rig = new Rig();
        var presents = rig.Base.Manager.Log.Count(entry => entry == "present");

        rig.Hud.Portrait(Rig.Click(0x2C26), rig.Close);

        Assert.Equal(2, rig.World.Inventory.State.SelectedActor);
        Assert.Empty(rig.Menus);
        Assert.Equal(presents + 1, rig.Base.Manager.Log.Count(entry => entry == "present"));
    }

    [Theory]
    [InlineData(0, 0x36, 0x1E + 0x28)]
    [InlineData(1, 0x69, 0x1E + 0x28)]
    [InlineData(2, 0x36, 0x5A + 0x28)]
    [InlineData(3, 0x69, 0x5A + 0x28)]
    public void TheMenuOpensAtAPlaceChosenFromTheSlot(int member, int x, int y)
    {
        var rig = new Rig();
        BinaryPrimitives.WriteInt16LittleEndian(rig.Character(member)[0x10..], 0);

        rig.Hud.Portrait(Rig.Click(0x2C24 + member, 8), rig.Close);

        Assert.Equal([Expected(PopupPlacement.Horizontal(x, 0x22, 0x92), PopupPlacement.Vertical(y, 0, 0x44), "INACTIVE", "NEW|ADD|CANCEL")], rig.Menus);
    }

    [Fact]
    public void WithTheInventoryOpenTheMenuStandsInItsColumnAtARowForTheMember()
    {
        var rig = new Rig();
        rig.World.Screens.OpenInventory(2);
        BinaryPrimitives.WriteInt16LittleEndian(rig.Character(2)[0x10..], 0);

        rig.Hud.Portrait(Rig.Click(0x2C26, 8), rig.Close);

        Assert.Equal([Expected(PopupPlacement.Horizontal(0x0D, 0x22, 0x92), PopupPlacement.Vertical(2 * 0x30 + 0x27, 0, 0x44), "INACTIVE", "NEW|ADD|CANCEL")], rig.Menus);
    }

    [Fact]
    public void AnEmptySlotInThePartyModeGivesTheNoticeAndNoMenu()
    {
        var rig = new Rig(partyMode: 1);
        BinaryPrimitives.WriteInt16LittleEndian(rig.Character(1)[0x10..], 0);
        var presents = rig.Base.Manager.Log.Count(entry => entry == "present");

        rig.Hud.Portrait(Rig.Click(0x2C25, 8), rig.Close);

        Assert.Contains("message EDITING", rig.Host.Calls);
        Assert.Empty(rig.Menus);
        Assert.Equal(presents, rig.Base.Manager.Log.Count(entry => entry == "present"));
    }

    [Fact]
    public void NewOnAnEmptySlotClosesTheWindowAndOpensTheCreationWhenTheRosterIsNotComplete()
    {
        var rig = new Rig();
        BinaryPrimitives.WriteInt16LittleEndian(rig.Character(1)[0x10..], 0);
        rig.Answers.Enqueue(1);

        rig.Hud.Portrait(Rig.Click(0x2C25, 8), rig.Close);

        Assert.Equal(1, rig.Closed);
        Assert.Equal(["create 1"], rig.Log);
    }

    [Fact]
    public void NewOnAnEmptySlotWithACompleteRosterAsksAgainAndOpensTheRosterOnYes()
    {
        var rig = new Rig { RosterComplete = true };
        BinaryPrimitives.WriteInt16LittleEndian(rig.Character(1)[0x10..], 0);
        rig.Answers.Enqueue(1);
        rig.Answers.Enqueue(1);

        rig.Hud.Portrait(Rig.Click(0x2C25, 8), rig.Close);

        Assert.Equal(2, rig.Menus.Count);
        Assert.Equal("92,71 FULL 1 [OK|CANCEL|-]", rig.Menus[1]);
        Assert.Equal(["roster 1"], rig.Log);
        Assert.Equal(1, rig.Closed);
    }

    [Fact]
    public void ACompleteRosterRefusedTheSecondQuestionLeavesTheWindowAlone()
    {
        var rig = new Rig { RosterComplete = true };
        BinaryPrimitives.WriteInt16LittleEndian(rig.Character(1)[0x10..], 0);
        rig.Answers.Enqueue(1);
        rig.Answers.Enqueue(2);

        rig.Hud.Portrait(Rig.Click(0x2C25, 8), rig.Close);

        Assert.Empty(rig.Log);
        Assert.Equal(0, rig.Closed);
    }

    [Fact]
    public void AddOnAnEmptySlotClosesTheWindowAndOpensTheRoster()
    {
        var rig = new Rig();
        BinaryPrimitives.WriteInt16LittleEndian(rig.Character(1)[0x10..], 0);
        rig.Answers.Enqueue(2);

        rig.Hud.Portrait(Rig.Click(0x2C25, 8), rig.Close);

        Assert.Equal(["roster 1"], rig.Log);
    }

    [Fact]
    public void CancelOnAnEmptySlotRestoresTheScreen()
    {
        var rig = new Rig();
        BinaryPrimitives.WriteInt16LittleEndian(rig.Character(1)[0x10..], 0);
        rig.Answers.Enqueue(3);

        rig.Hud.Portrait(Rig.Click(0x2C25, 8), rig.Close);

        Assert.Empty(rig.Log);
        Assert.Contains("mode 4", rig.Base.Log);
        Assert.NotNull(rig.Base.Dispatcher.IdleCallback);
    }

    [Fact]
    public void TheMemberMenuHasTheNameForTitleAndLabelsByStatusPartyModeAndClass()
    {
        var rig = new Rig();
        rig.Character(0)[0x24] = 2;
        rig.Character(0)[0x18] = 1;

        rig.Hud.Portrait(Rig.Click(0x2C24, 8), rig.Close);

        Assert.Equal([Expected(PopupPlacement.Horizontal(0x36, 0x22, 0x92), PopupPlacement.Vertical(0x1E + 0x28, 0, 0x44), "Member0", "RENAME|DROP|LVL")], rig.Menus);

        var plain = new Rig(partyMode: 1);
        plain.Combat(1)[CombatRecords.Status] = 0;
        plain.Hud.Portrait(Rig.Click(0x2C25, 8), plain.Close);
        Assert.Contains("Member1 1 [EDIT|-|CANCEL]", plain.Menus[0]);
    }

    [Fact]
    public void EditOnAMemberWhoseStatusIsZeroClosesTheWindowAndOpensTheEditing()
    {
        var rig = new Rig();
        rig.Combat(1)[CombatRecords.Status] = 0;
        rig.Answers.Enqueue(1);

        rig.Hud.Portrait(Rig.Click(0x2C25, 8), rig.Close);

        Assert.Equal(["edit 1"], rig.Log);
        Assert.Equal(1, rig.Closed);
    }

    [Fact]
    public void RenameOnAnotherMemberPutsTheNameInTheNameBoxAndExchangesTheDisplayTwice()
    {
        var rig = new Rig();
        var (box, window) = GuiEboxDrawTests.Make(string.Empty);
        box.Flags = GuiEbox.SelectableFlag;
        window.Entries.Add(new GuiWindowEntry("EBOX", 0xFA3) { Resource = box });
        rig.Active = window;
        rig.Answers.Enqueue(1);
        var presents = rig.Base.Manager.Log.Count(entry => entry == "present");

        rig.Hud.Portrait(Rig.Click(0x2C25, 8), rig.Close);

        var buffer = new byte[16];
        rig.Base.Manager.Manager.GetEditText(window, 0xFA3, buffer, 15);
        Assert.Equal("Member1", Encoding.ASCII.GetString(buffer, 0, 7));
        Assert.Equal(presents + 2, rig.Base.Manager.Log.Count(entry => entry == "present"));
        Assert.NotEqual(0, box.Flags & GuiEbox.ActiveFlag);
    }

    [Fact]
    public void ClassesNeedsAHumanOfLevelTwoAndOtherwiseTheThirdLabelIsCancel()
    {
        var rig = new Rig();
        rig.Character(1)[0x24] = 3;
        rig.Character(1)[0x18] = 1;
        rig.Answers.Enqueue(3);
        rig.Hud.Portrait(Rig.Click(0x2C25, 8), rig.Close);
        Assert.Equal(["classes 1"], rig.Log);

        var other = new Rig();
        other.Answers.Enqueue(3);
        other.Hud.Portrait(Rig.Click(0x2C25, 8), other.Close);
        Assert.Empty(other.Log);
        Assert.Contains("[RENAME|DROP|CANCEL]", other.Menus[0]);
    }

    [Fact]
    public void RemovingAMemberWhoIsNotTheLeaderAsksAndTakesItOutOnYes()
    {
        var rig = new Rig();
        rig.World.Registers.SelectedActor = 0;
        rig.Answers.Enqueue(2);
        rig.Answers.Enqueue(1);

        rig.Hud.Portrait(Rig.Click(0x2C25, 8), rig.Close);

        Assert.Equal("92,71 REMOVE? 1 [YES|NO|CANCEL]".Replace("92,71", rig.Menus[1].Split(' ')[0]), rig.Menus[1]);
        Assert.Equal(["remove"], rig.Log);
        Assert.False(rig.World.Screens.Refresh);
    }

    [Fact]
    public void RemovingAMemberAnswerNoLeavesThePartyAlone()
    {
        var rig = new Rig();
        rig.World.Registers.SelectedActor = 0;
        rig.Answers.Enqueue(2);
        rig.Answers.Enqueue(2);

        rig.Hud.Portrait(Rig.Click(0x2C25, 8), rig.Close);

        Assert.Empty(rig.Log);
    }

    [Fact]
    public void RemovingTheLeaderMakesAnotherMemberTheLeaderFirst()
    {
        var rig = new Rig();
        rig.World.Registers.SelectedActor = 1;
        rig.Answers.Enqueue(2);
        rig.Answers.Enqueue(1);

        rig.Hud.Portrait(Rig.Click(0x2C25, 8), rig.Close);

        Assert.NotEqual(1, rig.World.Registers.SelectedActor);
        Assert.Equal(["remove"], rig.Log);
    }

    [Fact]
    public void RemovingTheOnlyMemberGivesTheInformationMenuInsteadOfAskingAndRemovesNothing()
    {
        var rig = new Rig();
        foreach (var other in new[] { 0, 2, 3 })
        {
            BinaryPrimitives.WriteInt16LittleEndian(rig.Character(other)[0x10..], 0);
        }
        rig.World.Registers.SelectedActor = 1;
        rig.Answers.Enqueue(2);

        rig.Hud.Portrait(Rig.Click(0x2C25, 8), rig.Close);

        Assert.Equal(2, rig.Menus.Count);
        Assert.Equal(Expected(rig.Menus[1].Split(' ')[0].Split(',').Select(int.Parse).First(), rig.Menus[1].Split(' ')[0].Split(',').Select(int.Parse).Last(), "LAST", "NOPE|-|-"), rig.Menus[1]);
        Assert.Empty(rig.Log);
    }

    // ---- the party strip's callback (sub_7929B)

    [Fact]
    public void AnUnknownControlDoesNothing()
    {
        var rig = new Rig();

        Assert.Equal(0, rig.Hud.Strip(Rig.Click(0x1234), rig.Close));

        Assert.Equal(0, rig.Closed);
        Assert.Empty(rig.Log);
    }

    [Fact]
    public void ThePortraitOfTheLowerRowSelectsTheLeaderAndNamesItOnTheDescriptionLine()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var rig = new Rig();
        rig.World.Registers.SelectedActor = 0;

        rig.Hud.Strip(Rig.Click(0x2C2E), rig.Close);

        Assert.Equal(["2C2D=5", "2C2E=4"], rig.States);
        Assert.Equal(1, rig.World.Registers.SelectedActor);
        Assert.Contains(rig.Base.Canvas.Log, entry => entry.Contains("MEMBER1 IS LEADER", StringComparison.Ordinal));
    }

    [Fact]
    public void InCombatOnlyTheActiveActorsPortraitCanBeChosen()
    {
        var rig = new Rig();
        rig.World.Registers.Mode = 1;
        rig.World.Engine.Input.CursorSource = 2;

        rig.Hud.Strip(Rig.Click(0x2C2D), rig.Close);
        Assert.Contains("message NOT YOUR TURN", rig.Host.Calls);
        Assert.Empty(rig.States);

        rig.Hud.Strip(Rig.Click(0x2C2F), rig.Close);
        Assert.Equal(2, rig.World.Registers.SelectedActor);
    }

    [Fact]
    public void AMemberWithoutACharacterOrNotInConditionCannotBeChosen()
    {
        var rig = new Rig();
        rig.World.Registers.SelectedActor = 0;
        BinaryPrimitives.WriteInt16LittleEndian(rig.Character(1)[0x10..], 0);
        rig.Combat(2)[CombatRecords.Status] = 2;

        rig.Hud.Strip(Rig.Click(0x2C2E), rig.Close);
        rig.Hud.Strip(Rig.Click(0x2C2F), rig.Close);

        Assert.Equal(0, rig.World.Registers.SelectedActor);
        Assert.Empty(rig.States);
    }

    [Fact]
    public void TheTogglesSwitchTheComputerControlAndTellSo()
    {
        var rig = new Rig();

        rig.Hud.Strip(Rig.Click(0x2C32), rig.Close);
        Assert.Equal(0x20, rig.Combat(1)[0x21] & 0x20);
        Assert.Equal(["2C32=4"], rig.States);
        Assert.Contains(rig.Base.Canvas.Log, entry => entry.Contains("CONTROL ON", StringComparison.Ordinal));

        rig.Hud.Strip(Rig.Click(0x2C32), rig.Close);
        Assert.Equal(0, rig.Combat(1)[0x21] & 0x20);
        Assert.Equal(["2C32=4", "2C32=5"], rig.States);
        Assert.Contains(rig.Base.Canvas.Log, entry => entry.Contains("CONTROL OFF", StringComparison.Ordinal));
    }

    [Fact]
    public void AFixedMemberSaysSoAndIsNotChanged()
    {
        var rig = new Rig();
        rig.Combat(1)[0x21] = 0x40;

        rig.Hud.Strip(Rig.Click(0x2C32), rig.Close);

        Assert.Equal(0x40, rig.Combat(1)[0x21]);
        Assert.Contains(rig.Base.Canvas.Log, entry => entry.Contains("FIXED", StringComparison.Ordinal));
        Assert.Empty(rig.States);
    }

    [Fact]
    public void ThePartyButtonClosesTheWindowRevivesTheMembersAndOpensTheCommandBar()
    {
        var rig = new Rig();
        rig.Combat(1)[CombatRecords.Status] = 0;
        CombatRecords.SetWord(rig.Combat(1), 6, 5);
        rig.Combat(2)[CombatRecords.Status] = 0;                                    // no template word: not revived

        rig.Hud.Strip(Rig.Click(0x2C2C), rig.Close);

        Assert.Equal(1, rig.Closed);
        Assert.Equal(1, rig.Combat(1)[CombatRecords.Status]);
        Assert.Equal(0, rig.Combat(2)[CombatRecords.Status]);
        Assert.Equal(["bar"], rig.Log);
    }

    [Fact]
    public void TheExitButtonOpensTheTitleWhenNoSceneIsUpElseResumesTheScene()
    {
        var rig = new Rig(sceneMode: 0);
        rig.Hud.Strip(Rig.Click(0x2844), rig.Close);
        Assert.Equal(["title 0"], rig.Log);

        var scene = new Rig(sceneMode: 2);
        scene.Hud.Strip(Rig.Click(0x2844), scene.Close);
        Assert.Empty(scene.Log);
        Assert.NotEqual(2, scene.World.SceneMode);
    }

    [Fact]
    public void AScreenButtonReleasesTheScreenThatIsUpPressesItsOwnClosesAndOpensTheNewScreen()
    {
        var rig = new Rig();
        rig.World.Inventory.State.SelectedActor = 3;
        rig.World.Screens.OpenStatistics(3);

        rig.Hud.Strip(Rig.Click(0x2C29), rig.Close);

        Assert.Equal(["283C=5", "2C29=4"], rig.States);
        Assert.Equal(1, rig.Closed);
        Assert.Equal(["spells 3"], rig.Log);
    }

    [Theory]
    [InlineData(0x283C, "statistics")]
    [InlineData(0x2C28, "inventory")]
    public void TheStatisticsAndInventoryButtonsOpenTheirScreensForTheSelectedMember(int control, string screen)
    {
        var rig = new Rig();
        rig.World.Inventory.State.SelectedActor = 2;

        rig.Hud.Strip(Rig.Click(control), rig.Close);

        Assert.Equal(screen == "statistics" ? CharacterScreen.Statistics : CharacterScreen.Inventory, rig.World.Screens.Open);
        Assert.Equal(2, rig.World.Screens.Actor);
    }

    [Fact]
    public void TheEffectsButtonOpensTheEffectScreen()
    {
        var rig = new Rig();
        rig.World.Inventory.State.SelectedActor = 1;

        rig.Hud.Strip(Rig.Click(0x2C2A), rig.Close);

        Assert.Equal(["effects 1"], rig.Log);
    }

    [Fact]
    public void WithoutAnActiveWindowTheButtonsAreNotPressedButTheScreenIsStillSwitched()
    {
        var rig = new Rig();
        rig.Active = null;

        rig.Hud.Strip(Rig.Click(0x2C2A), rig.Close);

        Assert.Empty(rig.States);
        Assert.Equal(1, rig.Closed);
        Assert.Equal(["effects 0"], rig.Log);
    }

    [Fact]
    public void TheNameBoxCommitsAChangedNameAndShowsItInTheHeader()
    {
        var rig = new Rig();
        var (box, window) = GuiEboxDrawTests.Make("Rikus");
        box.Flags = GuiEbox.SelectableFlag;
        window.Entries.Add(new GuiWindowEntry("EBOX", 0xFA3) { Resource = box });
        rig.Active = window;
        rig.World.Inventory.State.SelectedActor = 1;

        rig.Hud.Strip(Rig.Click(0xFA3), rig.Close);

        Assert.Equal("Rikus", Encoding.Latin1.GetString(rig.Combat(1).Slice(0x28, 5)));
        Assert.Equal(0, rig.Combat(1)[0x28 + 5]);
        Assert.Contains("control 2C36 'RIKUS'", rig.Base.Canvas.Log);
    }

    [Fact]
    public void TheNameBoxDoesNothingForAMemberWithoutACharacterOrWithoutAWindow()
    {
        var rig = new Rig();
        BinaryPrimitives.WriteInt16LittleEndian(rig.Character(1)[0x10..], 0);
        rig.World.Inventory.State.SelectedActor = 1;
        rig.Hud.Strip(Rig.Click(0xFA3), rig.Close);

        var none = new Rig();
        none.Active = null;
        none.Hud.Strip(Rig.Click(0xFA3), none.Close);

        Assert.DoesNotContain(rig.Base.Canvas.Log, entry => entry.Contains("control 2C36", StringComparison.Ordinal));
        Assert.DoesNotContain(none.Base.Canvas.Log, entry => entry.Contains("control 2C36", StringComparison.Ordinal));
    }

    // ---- the main callback (sub_79E43)

    [Fact]
    public void TabClosesTheWindowAndOpensTheCommandBar()
    {
        var rig = new Rig();

        rig.Hud.Main(Rig.Key(0x0F09), rig.Close);

        Assert.Equal(1, rig.Closed);
        Assert.Equal(["bar"], rig.Log);
    }

    [Fact]
    public void EscapeWithACloserClosesTheScreenRevivesTheMembersAndResumesTheScene()
    {
        var rig = new Rig(sceneMode: 2);
        rig.Combat(1)[CombatRecords.Status] = 0;
        CombatRecords.SetWord(rig.Combat(1), 6, 5);

        rig.Hud.Main(Rig.Key(0x011B), rig.Close);

        Assert.Equal(1, rig.Closed);
        Assert.Equal(1, rig.Combat(1)[CombatRecords.Status]);
        Assert.Empty(rig.Menus);
        Assert.NotEqual(2, rig.World.SceneMode);
    }

    [Fact]
    public void EscapeWithoutACloserAsksWhetherToLeave()
    {
        var rig = new Rig();
        rig.Answers.Enqueue(2);
        rig.World.Screens.Dialog = true;

        rig.Hud.Main(Rig.Key(0x011B), null);

        Assert.Equal(["92,71 QUIT? 1 [SAVE|QUIT|CANCEL]"], rig.Menus);
        Assert.False(rig.World.Screens.Dialog);
    }

    [Theory]
    [InlineData(0x2D00)]
    [InlineData(0x2E03)]
    [InlineData(0x3D00)]
    public void AltXControlCAndF3AskEvenWithACloser(int key)
    {
        var rig = new Rig();
        rig.Answers.Enqueue(1);

        rig.Hud.Main(Rig.Key(key), rig.Close);

        Assert.Equal(1, rig.Closed);
        Assert.Equal(["stop", "save"], rig.Log);
    }

    [Fact]
    public void InCombatTheQuitMenuHasItsOwnTitleAndNoSaveLabelAndCancelShowsTheWindowAgain()
    {
        var rig = new Rig();
        rig.World.Registers.Mode = 1;
        rig.Answers.Enqueue(3);
        var shown = rig.Base.Manager.Log.Count;

        rig.Hud.Main(Rig.Key(0x2D00), rig.Close);

        Assert.Equal(["92,71 QUITC 1 [-|QUIT|CANCEL]"], rig.Menus);
        Assert.Equal(0, rig.Closed);
        Assert.True(rig.Base.Manager.Log.Count > shown);
    }

    [Fact]
    public void ANumberKeyForwardsAPressOfThePortraitToTheScreenThatIsUp()
    {
        var rig = new Rig();
        rig.World.Screens.OpenStatistics(0);

        rig.Hud.Main(Rig.Key(0x0433), rig.Close);

        Assert.Equal(["statistics 2/2C26/7"], rig.Log);
    }

    [Fact]
    public void SpaceForwardsAPressOfTheSelectedMembersPortraitWithTheRightButtonToTheSpellScreen()
    {
        var rig = new Rig();
        rig.World.SpellWindow.Window = rig.Base.Canvas;
        rig.World.Inventory.State.SelectedActor = 3;

        rig.Hud.Main(Rig.Key(0x3920), rig.Close);

        Assert.Equal(["spells 2/2C27/8"], rig.Log);
    }

    [Fact]
    public void ANumberKeyWithoutAnActiveWindowOrAScreenDoesNothing()
    {
        var rig = new Rig();
        rig.Hud.Main(Rig.Key(0x0231), rig.Close);
        rig.Active = null;
        rig.World.Screens.OpenStatistics(0);
        rig.Hud.Main(Rig.Key(0x0231), rig.Close);

        Assert.Empty(rig.Log);
    }

    [Fact]
    public void TheEffectScreenAndTheInventoryGetTheirForwardedPresses()
    {
        var rig = new Rig();
        rig.World.EffectScreen.Window = rig.Base.Canvas;
        rig.Hud.Main(Rig.Key(0x0231), rig.Close);
        rig.World.EffectScreen.Window = null;
        rig.World.Screens.OpenInventory(0);
        rig.Hud.Main(Rig.Key(0x0231), rig.Close);

        Assert.Equal(["effects 2/2C24/7", "inventory 2/2C24/7"], rig.Log);
    }

    [Fact]
    public void TheMemoryKeyGivesTwoNotices()
    {
        var rig = new Rig();

        rig.Hud.Main(Rig.Key(0x0D3D), rig.Close);

        Assert.Equal(["message MEMORY", "message FREE 123456"], rig.Host.Calls);
    }

    [Fact]
    public void QOpensTheCommandMenuOnlyInCombatForAPartyActor()
    {
        var rig = new Rig();
        rig.Hud.Main(Rig.Key(0x1071), rig.Close);
        Assert.Equal(1, rig.Closed);
        Assert.Empty(rig.Menus);
    }

    [Fact]
    public void QWithAnActorBeyondThePartyDoesNothing()
    {
        var rig = new Rig();
        rig.World.Engine.Input.CursorSource = 4;
        rig.Hud.Main(Rig.Key(0x1071), rig.Close);
        Assert.Equal(0, rig.Closed);
    }

    [Fact]
    public void GAndWTellTheActiveActorsCommandInCombatOnly()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var rig = new Rig();
        rig.Hud.Main(Rig.Key(0x2267), rig.Close);
        Assert.Empty(rig.Host.Calls);

        rig.World.Registers.Mode = 1;
        rig.World.Engine.Input.CursorSource = 1;
        rig.Hud.Main(Rig.Key(0x2267), rig.Close);
        rig.Hud.Main(Rig.Key(0x1157), rig.Close);

        Assert.Equal(["message Member1 GUARDS", "message Member1 WAITS"], rig.Host.Calls);
    }

    [Fact]
    public void HCentresTheViewOnTheActiveActorAndHighlightsTheSelectedMemberThreeTimes()
    {
        var rig = new Rig();
        rig.World.Registers.SelectedActor = 2;

        rig.Hud.Main(Rig.Key(0x2368), rig.Close);

        Assert.Equal(["highlight 2", "highlight 2", "highlight 2"], rig.Log);
    }

    [Fact]
    public void HDoesNothingWhileTheSceneIsSuspended()
    {
        var rig = new Rig(sceneMode: 2);

        rig.Hud.Main(Rig.Key(0x2368), rig.Close);

        Assert.Empty(rig.Log);
    }

    [Fact]
    public void AToggleAnimationsAndTellsSo()
    {
        var rig = new Rig();
        rig.World.CombatState.AnimationMode = 1;

        rig.Hud.Main(Rig.Key(0x1E61), rig.Close);
        Assert.Equal(0, rig.World.CombatState.AnimationMode);
        Assert.Contains("message ANIM OFF", rig.Host.Calls);

        rig.Hud.Main(Rig.Key(0x4000), rig.Close);
        Assert.Equal(1, rig.World.CombatState.AnimationMode);
        Assert.Contains("message ANIM ON", rig.Host.Calls);
    }

    [Fact]
    public void F1SavesAfterTheCloserAndPressesTheCommandBarsButtonWhenTheBarIsUp()
    {
        var rig = new Rig();
        rig.World.CommandBar.IsOpen = true;

        rig.Hud.Main(Rig.Key(0x3B00), rig.Close);

        Assert.Equal(["283E=4"], rig.States);
        Assert.Equal(1, rig.Closed);
        Assert.Equal(["save"], rig.Log);
    }

    [Fact]
    public void F1InCombatGivesTheNoticeAndSavesNothing()
    {
        var rig = new Rig();
        rig.World.Registers.Mode = 1;

        rig.Hud.Main(Rig.Key(0x3B00), rig.Close);

        Assert.Contains("message NO SAVE", rig.Host.Calls);
        Assert.Empty(rig.Log);
        Assert.Equal(0, rig.Closed);
    }

    [Fact]
    public void F2LoadsEvenInCombat()
    {
        var rig = new Rig();
        rig.World.Registers.Mode = 1;

        rig.Hud.Main(Rig.Key(0x3C00), rig.Close);

        Assert.Equal(["load"], rig.Log);
    }

    [Fact]
    public void F4SwitchesTheMusicAndTellsWhichWay()
    {
        var rig = new Rig();
        rig.Audio.MusicSetting = 0;

        rig.Hud.Main(Rig.Key(0x3E00), rig.Close);
        Assert.Equal(1, rig.Audio.MusicSetting);
        Assert.Contains("message MUSIC ON", rig.Host.Calls);
    }

    [Fact]
    public void F5TellsTheEffectsWhenTheSoundGateIsOnAndSoundOffWhenItIsNot()
    {
        var rig = new Rig();
        rig.Hud.Main(Rig.Key(0x3F00), rig.Close);
        Assert.Contains("message EFFECTS", rig.Host.Calls);

        var off = new Rig();
        off.Music.Enabled = false;
        off.Hud.Main(Rig.Key(0x3F00), off.Close);
        Assert.Contains("message SOUND OFF", off.Host.Calls);
    }

    [Fact]
    public void ThePlainTestKeysDoNothingWithoutTheOption()
    {
        var rig = new Rig();
        var time = rig.World.Registers.Time;

        foreach (var key in new[] { 0x1F73, 0x1474, 0x1454, 0x326D, 0x353F })
        {
            rig.Hud.Main(Rig.Key(key), rig.Close);
        }

        Assert.Equal(time, rig.World.Registers.Time);
        Assert.Equal(0, rig.Closed);
        Assert.Empty(rig.Log);
    }

    [Fact]
    public void WithTheOptionSAddsTimeTLevelsUpAndShiftTGivesExperience()
    {
        var rig = new Rig();
        rig.World.CombatInput.Lenient = true;
        var time = rig.World.Registers.Time;

        rig.Hud.Main(Rig.Key(0x1F73), rig.Close);
        Assert.Equal(time + 1000, rig.World.Registers.Time);

        rig.Hud.Main(Rig.Key(0x1474), rig.Close);
        Assert.Equal(["levels"], rig.Log);
        Assert.Equal(1, rig.Closed);

        rig.Hud.Main(Rig.Key(0x1454), rig.Close);
        Assert.Equal(10_000_000, BinaryPrimitives.ReadInt32LittleEndian(rig.World.CombatRecords.CharacterOf(0)));
    }

    [Fact]
    public void WithTheOptionTheQuestionMarkGivesTheTilesInANotice()
    {
        var rig = new Rig();
        rig.World.CombatInput.Lenient = true;
        rig.World.Region = 42;
        rig.World.Registers.SelectedActor = 1;
        rig.World.Actors.SetCachedPosition(1, 0x30, 0x50);
        rig.Pointer = (40, 24);

        rig.Hud.Main(Rig.Key(0x353F), rig.Close);

        Assert.Equal(["message 42 3 5 2 1"], rig.Host.Calls);
    }

    [Fact]
    public void ALetterKeyOpensItsScreenForTheSelectedMemberWhenNoScreenIsUp()
    {
        var rig = new Rig();
        rig.Active = null;
        rig.World.Registers.SelectedActor = 2;

        rig.Hud.Main(Rig.Key(0x2F76), rig.Close);
        Assert.Equal(CharacterScreen.Statistics, rig.World.Screens.Open);
        Assert.Equal(2, rig.World.Screens.Actor);

        rig.Hud.Main(Rig.Key(0x2E63), rig.Close);
        rig.Hud.Main(Rig.Key(0x1275), rig.Close);
        rig.Hud.Main(Rig.Key(0x1265), rig.Close);
        Assert.Equal(["spells 2", "spells 2", "effects 2"], rig.Log);
    }

    [Fact]
    public void ALetterKeyWithAScreenUpReleasesItsButtonPressesTheNewOneAndUsesTheScreensMember()
    {
        var rig = new Rig();
        rig.World.Registers.SelectedActor = 0;
        rig.World.Inventory.State.SelectedActor = 3;
        rig.World.Screens.OpenStatistics(3);

        rig.Hud.Main(Rig.Key(0x1769), rig.Close);

        Assert.Equal(["283C=5", "2C28=4"], rig.States);
        Assert.Equal(1, rig.Closed);
        Assert.Equal(CharacterScreen.Inventory, rig.World.Screens.Open);
        Assert.Equal(3, rig.World.Screens.Actor);
    }

    [Fact]
    public void TheMapAndOptionsKeysNeedASceneAndThePartyActor()
    {
        var rig = new Rig(sceneMode: 0);
        rig.Hud.Main(Rig.Key(0x186F), rig.Close);
        rig.Hud.Main(Rig.Key(0x1970), rig.Close);
        Assert.Empty(rig.Log);
        Assert.False(rig.World.Automap.IsOpen);

        var scene = new Rig();
        scene.Hud.Main(Rig.Key(0x186F), scene.Close);
        scene.Hud.Main(Rig.Key(0x1970), scene.Close);
        Assert.Equal(["options"], scene.Log);
        Assert.True(scene.World.Automap.IsOpen);
    }

    [Fact]
    public void LetterKeysDoNothingForAnActorBeyondTheParty()
    {
        var rig = new Rig();
        rig.World.Engine.Input.CursorSource = 4;

        rig.Hud.Main(Rig.Key(0x2F76), rig.Close);

        Assert.Equal(0, rig.Closed);
        Assert.Equal(CharacterScreen.None, rig.World.Screens.Open);
    }

    [Fact]
    public void AKeyNobodyKnowsDoesNothing()
    {
        var rig = new Rig();

        Assert.Equal(0, rig.Hud.Main(Rig.Key(0x1E7A), rig.Close));

        Assert.Equal(0, rig.Closed);
        Assert.Empty(rig.Log);
    }
}
