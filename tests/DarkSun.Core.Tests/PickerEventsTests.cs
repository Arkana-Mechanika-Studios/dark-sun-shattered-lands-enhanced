using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>
/// The events of the power and spell pickers (overlay 196) from the original's symbolic assembly: sub_8D3FA and sub_8DA5D (the taking down), sub_8DA66 and sub_8DB29 (the
/// power picker's window and buttons), sub_8D2F5 and sub_8D0D0 (the spell picker's), and sub_8E2EF (the class window). The original has no captured case for them.
/// </summary>
public sealed class PickerEventsTests
{
    private const int Member = 1;
    private const int Left = 100;
    private const int Top = 50;
    private const int DataSegment = 297312;
    private const int PowerBlock = 282512;

    // the texts the events read, at the data-segment offsets the original uses
    private static readonly (int Offset, string Text)[] Texts =
    [
        (0x3018, "%C%C%C%s"), (0x2FE7, "LEARN"), (0x2FED, OriginalText.Get(OriginalMessage.IsLearnedMark)), (0x2FD7, OriginalText.Get(OriginalMessage.ChooseSpell)), (0x2FCE, "LEVEL %d"), (0x2FF9, OriginalText.Get(OriginalMessage.NotChosen)),
        (0x300C, "EXIT"), (0x3011, "CANCEL"), (0x303C, OriginalText.Get(OriginalMessage.HaveMorePicks)), (0x304A, OriginalText.Get(OriginalMessage.EnhanceToLevelFormat)), (0x305E, OriginalText.Get(OriginalMessage.IsEnhanced)), (0x306A, OriginalText.Get(OriginalMessage.IsLearned)),
        (0x3026, OriginalText.Get(OriginalMessage.PickPower)), (0x3021, "  %d"), (0x30A5, OriginalText.Get(OriginalMessage.SphereAir)), (0x30B1, "EARTH"), (0x30B7, "FIRE"), (0x30BC, "WATER"),
        (0x3200, "Kinetics"), (0x3210, "Metabolic"), (0x3220, "Telepath"), (0x3300, "Fireball"), (0x3310, "Mind Thrust"),
    ];

    private sealed class Rig
    {
        public GameWorld World { get; }

        public RecordingPartyPresentation Draws { get; } = new();

        public RecordingMenuHost Menus { get; } = new();

        public PartsCanvas Window { get; } = new() { Left = Left, Top = Top };

        public ManagerRig Manager { get; } = new();

        public Rig(byte abilityByte = 0)
        {
            // the psionic records of 8 bytes: the ability byte at +0, the group at +3
            var psionic = new byte[1378];
            psionic[3 * 8] = abilityByte;
            World = PartyScreenRulesTests.PartyWorld(ExecutablePowerTable.FromRecords(new byte[196 * 32]).WithBlocks(null, psionic));
            World.PartyPresentation = Draws;
            World.CombatHost = Menus;
            World.PartyGui = Manager.Manager;
            World.Inventory.State.SelectedActor = Member;
            World.ScreenWindow.Frames = new NamedBitmap("frames", 20, 20, []);
            Window.Controls = new GuiControls(Enumerable.Range(0, PowerPicker.Buttons)
                .Select(i => new GuiControlRecord("APFM", PowerPicker.FirstControl + i, 10 + 30 * i, 5, 20, 20, UserData: 1)));
            World.PowerPicker.Window = Window;
            var exe = new byte[DataSegment + 0x3600];
            foreach (var (offset, text) in Texts)
            {
                Encoding.Latin1.GetBytes(text).CopyTo(exe, DataSegment + offset);
            }
            // the table of the group titles: three far pointers
            foreach (var (index, at) in new[] { (0, 0x3200), (1, 0x3210), (2, 0x3220) })
            {
                BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(DataSegment + 0x30FA + 4 * index), (ushort)at);
            }
            // the names of the psionic powers 3 and 4, and of the spells 0 and 5 (the spell record's near pointer at 3FB9:01A1 + 7 * spell)
            BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(PowerBlock + 6 + 8 * 3), 0x3300);
            BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(PowerBlock + 6 + 8 * 4), 0x3310);
            BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(PowerBlock + 0x19C + 5 + 7 * 0), 0x3300);
            BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(PowerBlock + 0x19C + 5 + 7 * 5), 0x3310);
            World.InterfaceData = PartsData.FromExecutable(exe);
            World.Spells.LoadTables(exe);
            World.SpellLists.LoadTables(exe);
            // the combat record's name of the member
            Encoding.Latin1.GetBytes("Rikus").CopyTo(World.CombatRecords.Combatant(Member)[40..]);
        }

        public GuiControlRecord Button(int index) => Window.Controls.Find("APFM", PowerPicker.FirstControl + index)!;

        public static GuiMessage Event(int kind, int control = 0, int action = 0) => GuiMessage.Of(kind, control, action);

        public int Presents => Manager.Log.Count(c => c == "present");
    }

    // ---- the taking down (sub_8D3FA, sub_8DA5D)

    [Fact]
    public void TheTakingDownClosesTheWindowGivesUpTheFramesResumesTheSceneAndRefreshes()
    {
        var rig = new Rig();
        rig.World.SceneMode = 2;

        rig.World.PowerPicker.Close();

        Assert.Equal(["close picker"], rig.Draws.Calls);
        Assert.Null(rig.World.PowerPicker.Window);
        Assert.Null(rig.World.ScreenWindow.Frames);
        Assert.Equal(1, rig.World.SceneMode);
        Assert.Equal(1, rig.Presents);
    }

    [Fact]
    public void TheTakingDownClosesTheOpenItemDetailsFirst()
    {
        var w = new PartsWorld();
        w.Describe(3, 120, 4, 14);
        w.World.ItemUse.OpenDetails(3, 10, 10, 0);
        w.World.PartyPresentation = new RecordingPartyPresentation();
        w.World.PowerPicker.Window = new PartsCanvas();

        w.World.PowerPicker.Close();

        Assert.False(w.World.ItemUse.DetailsOpen);
    }

    [Fact]
    public void WithoutAWindowTheTakingDownStillResumesTheSceneAndClosesNothing()
    {
        var rig = new Rig();
        rig.World.PowerPicker.Window = null;

        rig.World.PowerPicker.CloseWindow();

        Assert.Empty(rig.Draws.Calls);
        Assert.Equal(1, rig.Presents);
    }

    // ---- the power picker's window (sub_8DA66)

    [Fact]
    public void ACloseRequestTakesThePickerDownAndAnswersMinusOne()
    {
        var rig = new Rig();

        Assert.Equal(-1, rig.World.PowerPicker.WindowEvent(Rig.Event(GuiEvent.Close)));

        Assert.Equal(["close picker"], rig.Draws.Calls);
    }

    [Theory]
    [InlineData(0, 1, "Metabolic")]
    [InlineData(1, 2, "Telepath")]
    [InlineData(2, 0, "Kinetics")]
    [InlineData(5, 0, "Kinetics")]
    public void TheGroupButtonShowsTheNextGroupAndDrawsTheWindowAgain(int before, int after, string title)
    {
        var rig = new Rig();
        rig.World.SpellScreenState.PowerGroup[Member] = (byte)before;

        Assert.Equal(0, rig.World.PowerPicker.WindowEvent(Rig.Event(GuiEvent.Control, PowerPicker.GroupControl)));

        Assert.Equal((byte)after, rig.World.SpellScreenState.PowerGroup[Member]);
        Assert.Equal([$"control 2C38 '{title}'", "redraw"], rig.Window.Log);
    }

    [Fact]
    public void TheExitButtonAsksAndTheFirstAnswerClosesThePicker()
    {
        var rig = new Rig();
        rig.Menus.Answers.Enqueue(1);

        Assert.Equal(0, rig.World.PowerPicker.WindowEvent(Rig.Event(GuiEvent.Control, PowerPicker.ExitControl)));

        Assert.Equal([("menu '" + OriginalText.Get(OriginalMessage.HaveMorePicks) + "' [EXIT|CANCEL]")], rig.Menus.Calls);
        Assert.Equal(["close picker"], rig.Draws.Calls);
        Assert.Empty(rig.Window.Log);
    }

    [Fact]
    public void AnyOtherAnswerOfTheExitMenuDrawsTheWindowAgain()
    {
        var rig = new Rig();
        rig.Menus.Answers.Enqueue(2);

        rig.World.PowerPicker.WindowEvent(Rig.Event(GuiEvent.Control, PowerPicker.ExitControl));

        Assert.Equal(["redraw"], rig.Window.Log);
        Assert.Single(rig.Menus.Calls);
        Assert.Empty(rig.Draws.Calls);
    }

    [Fact]
    public void KeysAndOtherControlsDoNothing()
    {
        var rig = new Rig();

        Assert.Equal(0, rig.World.PowerPicker.WindowEvent(Rig.Event(GuiEvent.Key, 0, 0)));
        Assert.Equal(0, rig.World.PowerPicker.WindowEvent(Rig.Event(GuiEvent.Control, 0x1234)));

        Assert.Empty(rig.Window.Log);
        Assert.Empty(rig.Draws.Calls);
    }

    // ---- the power buttons (sub_8DB29)

    private static GuiMessage Button(int index, int action) => Rig.Event(GuiNotifications.NotifyEvent, PowerPicker.FirstControl + index, action);

    private static string FrameCall(int index, int frame) => $"draw frames {Left + 10 + 30 * index} {Top + 5} {frame} shown";

    [Fact]
    public void ThePointerEnteringAnUnknownPowerDrawsTheHoverFrameAndLearn()
    {
        var rig = new Rig();
        rig.World.SpellScreenState.Entries[2] = 3;

        Assert.Equal(0, rig.World.PowerPicker.ButtonEvent(Button(2, GuiPointerAction.Enter)));

        Assert.Equal([FrameCall(2, 8)], rig.Draws.Calls);
        Assert.Contains(rig.Window.Log, l => l.EndsWith("[0,255,254,211,20,254,LEARN]", StringComparison.Ordinal));
        Assert.Contains(rig.Window.Log, l => l.EndsWith("[0,255,254,211,20,254,Fireball]", StringComparison.Ordinal));
    }

    [Fact]
    public void ThePointerEnteringAKnownPowerNamesTheLevelItWouldReach()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }

        // the record byte 0xD1: the ability 1, the adjustment 0xD1 >> 3 as a signed byte (-6); the ability score 17, the level 3
        var rig = new Rig(0xD1);
        rig.World.SpellScreenState.Entries[0] = 3;
        rig.World.CombatRecords.Combatant(Member)[CombatRecords.Abilities + 1] = 17;
        rig.World.CombatState.PowerFlags[Member * 0x22 + 3] = 3 << 3;

        rig.World.PowerPicker.ButtonEvent(Button(0, GuiPointerAction.Enter));

        Assert.Contains(rig.Window.Log, l => l.EndsWith("[0,255,254,211,20,254,ENHANCE TO LEVEL 14]", StringComparison.Ordinal));
        Assert.Contains(rig.Window.Log, l => l.EndsWith("[0,255,254,211,20,254,Fireball]", StringComparison.Ordinal));
    }

    [Fact]
    public void ThePointerLeavingDrawsThePlainFrameAndThePromptWithTheMembersName()
    {

        var rig = new Rig();
        rig.World.SpellScreenState.Entries[1] = 3;

        Assert.Equal(0, rig.World.PowerPicker.ButtonEvent(Button(1, GuiPointerAction.Leave)));

        Assert.Equal([FrameCall(1, 5)], rig.Draws.Calls);
        Assert.Contains(rig.Window.Log, l => l.EndsWith(("[0,255,254,211,20,254," + OriginalText.Get(OriginalMessage.PickPower) + "]"), StringComparison.Ordinal));
        Assert.Contains(rig.Window.Log, l => l.EndsWith("[0,255,254,211,20,254,Rikus]", StringComparison.Ordinal));
    }

    [Fact]
    public void WithoutTheFrameSetTheButtonsDrawOnlyTheLabel()
    {
        var rig = new Rig();
        rig.World.ScreenWindow.Frames = null;
        rig.World.SpellScreenState.Entries[0] = 3;

        rig.World.PowerPicker.ButtonEvent(Button(0, GuiPointerAction.Enter));

        Assert.Empty(rig.Draws.Calls);
        Assert.NotEmpty(rig.Window.Log);
    }

    [Fact]
    public void APressLearnsAnUnknownPowerCountsAPickOffAndShowsThePicksLeft()
    {

        var rig = new Rig();
        rig.World.SpellScreenState.Entries[0] = 3;
        rig.World.HudText.LevelOrPicks = 2;

        Assert.Equal(0, rig.World.PowerPicker.ButtonEvent(Button(0, GuiPointerAction.Release)));

        Assert.Equal(1, rig.World.Spells.Level(Member, 3));
        Assert.Equal(1, rig.World.HudText.LevelOrPicks);
        Assert.Contains(rig.Window.Log, l => l.EndsWith(("[0,255,254,211,20,254," + OriginalText.Get(OriginalMessage.IsLearned) + "]"), StringComparison.Ordinal));
        Assert.Contains("control 2C37 '  1'", rig.Window.Log);
        Assert.Contains("redraw", rig.Window.Log);
        Assert.Contains(rig.Window.Log, l => l.EndsWith(("[0,255,254,211,20,254," + OriginalText.Get(OriginalMessage.PickPower) + "]"), StringComparison.Ordinal));
        Assert.DoesNotContain("close picker", rig.Draws.Calls);
    }

    [Fact]
    public void APressOnAKnownPowerEnhancesIt()
    {
        var rig = new Rig();
        rig.World.SpellScreenState.Entries[0] = 3;
        rig.World.HudText.LevelOrPicks = 5;
        rig.World.CombatState.PowerFlags[Member * 0x22 + 3] = 4 << 3;

        rig.World.PowerPicker.ButtonEvent(Button(0, GuiPointerAction.Release));

        Assert.Equal(5, rig.World.Spells.Level(Member, 3));
        Assert.Contains(rig.Window.Log, l => l.EndsWith(("[0,255,254,211,20,254," + OriginalText.Get(OriginalMessage.IsEnhanced) + "]"), StringComparison.Ordinal));
    }

    [Fact]
    public void TheLastPickClosesThePickerAndAnswersMinusOne()
    {
        var rig = new Rig();
        rig.World.SpellScreenState.Entries[0] = 3;
        rig.World.HudText.LevelOrPicks = 1;

        Assert.Equal(-1, rig.World.PowerPicker.ButtonEvent(Button(0, GuiPointerAction.Release)));

        Assert.Equal(0, rig.World.HudText.LevelOrPicks);
        Assert.Contains("close picker", rig.Draws.Calls);
        Assert.DoesNotContain("control 2C37", string.Join('\n', rig.Window.Log));
    }

    [Fact]
    public void TheRightButtonShowsTheDescriptionAndGivesTheButtonsTheirStatusBack()
    {
        var rig = new Rig();
        var description = new DescriptionHost();
        rig.World.ItemDescriptionWindow = new ItemDescription(rig.World, description);
        rig.World.SpellScreenState.Entries[0] = 3;

        Assert.Equal(0, rig.World.PowerPicker.ButtonEvent(Button(0, GuiPointerAction.RightRelease)));

        Assert.Equal(["mode 6", "open 86 56", "icon 5208+3+0x8B"], description.Log.Take(3).Select(l => l.StartsWith("icon", StringComparison.Ordinal) ? "icon 5208+3+0x8B" : l));
        Assert.All(Enumerable.Range(0, PowerPicker.Buttons), i =>
        {
            Assert.Equal(0u, rig.Button(i).UserData);
            Assert.Equal((ushort)0x66, rig.Button(i).Status);
        });
    }

    [Fact]
    public void AnUnknownActionDoesNothing()
    {
        var rig = new Rig();
        rig.World.SpellScreenState.Entries[0] = 3;

        Assert.Equal(0, rig.World.PowerPicker.ButtonEvent(Button(0, 1)));

        Assert.Empty(rig.Draws.Calls);
        Assert.Empty(rig.Window.Log);
    }

    // ---- the spell picker's window (sub_8D2F5)

    [Fact]
    public void TheSpellPickersCloseRequestTakesThePickerDown()
    {
        var rig = new Rig();

        Assert.Equal(-1, rig.World.SpellPicker.WindowEvent(Rig.Event(GuiEvent.Close)));

        Assert.Equal(["close picker"], rig.Draws.Calls);
    }

    [Theory]
    [InlineData(0, 4, 1)]
    [InlineData(1, 4, 2)]
    [InlineData(2, 4, 1)]
    [InlineData(3, 4, 1)]
    [InlineData(4, 7, 1)]
    [InlineData(3, 7, 4)]
    [InlineData(2, 7, 3)]
    public void TheLevelButtonCyclesThroughTheLevelsTheMemberHasSpellsFor(int before, int priestLevel, int after)
    {
        var rig = new Rig();
        // the member's level in the class 0xB (the third class slot's level counts when the first slot holds it)
        rig.World.CombatRecords.Combatant(Member)[4] = Member;                         // the combat record's reference to the character record
        var character = rig.World.CombatRecords.Character(Member);
        character[CombatRecords.ClassIds] = 0xB;
        character[CombatRecords.ClassLevels] = (byte)priestLevel;
        rig.World.HudText.LevelOrPicks = (sbyte)before;

        Assert.Equal(0, rig.World.SpellPicker.WindowEvent(Rig.Event(GuiEvent.Control, SpellPicker.LevelControl)));

        Assert.Equal(after, rig.World.HudText.LevelOrPicks);
        Assert.Equal([$"control 4394 'LEVEL {after}'", "redraw"], rig.Window.Log);
    }

    [Fact]
    public void TheLevelButtonClosesTheOpenItemDetailsAndDrawsTheWindowFirst()
    {
        var w = new PartsWorld();
        w.Describe(3, 120, 4, 14);
        w.World.ItemUse.OpenDetails(3, 10, 10, 0);
        var window = new PartsCanvas();
        w.World.PartyPresentation = new RecordingPartyPresentation();
        w.World.PowerPicker.Window = window;
        w.World.InterfaceData = PartsData.FromExecutable(new byte[DataSegment + 0x3600]);

        w.World.SpellPicker.WindowEvent(GuiMessage.Of(GuiEvent.Control, SpellPicker.LevelControl));

        Assert.False(w.World.ItemUse.DetailsOpen);
        Assert.Equal("redraw", window.Log[0]);
    }

    [Fact]
    public void TheSpellPickersExitButtonAsksAndTheFirstAnswerClosesThePicker()
    {
        var rig = new Rig();
        rig.Menus.Answers.Enqueue(1);

        Assert.Equal(0, rig.World.SpellPicker.WindowEvent(Rig.Event(GuiEvent.Control, SpellPicker.ExitControl)));

        Assert.Equal([("menu '" + OriginalText.Get(OriginalMessage.NotChosen) + "' [EXIT|CANCEL]")], rig.Menus.Calls);
        Assert.Equal(["close picker"], rig.Draws.Calls);
        Assert.Empty(rig.Window.Log);
    }

    [Fact]
    public void AnotherAnswerSetsTheInterfaceModeAndDrawsTheWindowAgain()
    {
        var rig = new Rig();

        rig.World.SpellPicker.WindowEvent(Rig.Event(GuiEvent.Control, SpellPicker.ExitControl));

        Assert.Equal(["mode 6", "redraw"], rig.Window.Log);
    }

    // ---- the spell buttons (sub_8D0D0)

    [Fact]
    public void ThePointerEnteringASpellDrawsTheHoverFrameAndLearnWithTheName()
    {
        var rig = new Rig();
        rig.World.SpellPicker.Spells[1] = 0;

        Assert.Equal(0, rig.World.SpellPicker.ButtonEvent(Button(1, GuiPointerAction.Enter)));

        Assert.Equal([FrameCall(1, 1)], rig.Draws.Calls);
        Assert.Contains(rig.Window.Log, l => l.EndsWith("[0,255,254,129,20,150,LEARN]", StringComparison.Ordinal));
        Assert.Contains(rig.Window.Log, l => l.EndsWith("[0,255,254,129,20,150,Fireball]", StringComparison.Ordinal));
    }

    [Fact]
    public void ThePointerLeavingASpellDrawsThePlainFrameAndThePrompt()
    {
        var rig = new Rig();

        rig.World.SpellPicker.ButtonEvent(Button(0, GuiPointerAction.Leave));

        Assert.Equal([FrameCall(0, 0)], rig.Draws.Calls);
        Assert.Contains(rig.Window.Log, l => l.EndsWith(("[0,255,254,129,20,150," + OriginalText.Get(OriginalMessage.ChooseSpell) + "]"), StringComparison.Ordinal));
        Assert.Contains(rig.Window.Log, l => l.EndsWith("[0,255,254,129,20,150,Rikus]", StringComparison.Ordinal));
    }

    [Fact]
    public void APressLearnsTheSpellPausesAndClosesThePicker()
    {
        var rig = new Rig();
        rig.World.SpellPicker.Spells[0] = 5;

        Assert.Equal(-1, rig.World.SpellPicker.ButtonEvent(Button(0, GuiPointerAction.Release)));

        Assert.True(rig.World.Spells.Holds(Member, 5));
        Assert.Contains(rig.Window.Log, l => l.EndsWith("[0,255,254,129,20,150,Mind Thrust]", StringComparison.Ordinal));
        Assert.Contains(rig.Window.Log, l => l.EndsWith(("[0,255,254,129,20,150," + OriginalText.Get(OriginalMessage.IsLearnedMark) + "]"), StringComparison.Ordinal));
        Assert.Equal(["delay 100", "close picker"], rig.Draws.Calls);
    }

    [Fact]
    public void TheRightButtonShowsTheSpellDescription()
    {
        var rig = new Rig();
        var description = new DescriptionHost();
        rig.World.ItemDescriptionWindow = new ItemDescription(rig.World, description);
        rig.World.SpellPicker.Spells[0] = 7;

        Assert.Equal(0, rig.World.SpellPicker.ButtonEvent(Button(0, GuiPointerAction.RightRelease)));

        Assert.Equal("mode 6", description.Log[0]);
        Assert.All(Enumerable.Range(0, PowerPicker.Buttons), i => Assert.Equal(0u, rig.Button(i).UserData));
    }

    // ---- the class window (sub_8E2EF)

    private sealed class DescriptionHost : IItemDetailsHost
    {
        public List<string> Log { get; } = [];

        public IPieceBitmap? ItemPicture(int item) => null;

        public IPieceBitmap? Icon(int id)
        {
            Log.Add($"icon {id:X}");
            return null;
        }

        public string? Description(int id)
        {
            Log.Add($"text {id:X}");
            return "described";
        }

        public void SetMode(int mode) => Log.Add($"mode {mode}");

        public IWindowCanvas OpenDescriptionWindow(int x, int y)
        {
            Log.Add($"open {x} {y}");
            return new PartsCanvas();
        }

        public void SetControlCallback(IWindowCanvas window, int control, int mask) => Log.Add($"callback {control:X} {mask:X}");
    }
}
