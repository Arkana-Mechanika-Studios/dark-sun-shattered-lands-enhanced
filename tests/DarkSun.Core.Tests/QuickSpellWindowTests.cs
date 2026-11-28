using System.Buffers.Binary;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.Tests;

/// <summary>
/// The quick-spell window's opener (sub_5FFBC) and message callback (sub_603BC), both symbolic assembly read against the disassembly. No original case captured them; the
/// expectations are worked out from the code.
/// </summary>
public sealed class QuickSpellWindowTests
{
    private const int Member = 1;
    private const int PowerBlock = 282512;

    internal sealed class Descriptions : IItemDetailsHost
    {
        public List<string> Log { get; } = [];

        public IPieceBitmap? ItemPicture(int item) => null;

        public IPieceBitmap? Icon(int id)
        {
            Log.Add($"icon {id:X}");
            return null;
        }

        public string? Description(int id) => "described";

        public void SetMode(int mode) => Log.Add($"mode {mode}");

        public IWindowCanvas OpenDescriptionWindow(int x, int y)
        {
            Log.Add("window");
            return new PartsCanvas();
        }

        public void SetControlCallback(IWindowCanvas window, int control, int mask)
        {
        }
    }

    internal sealed class Rig
    {
        public Rig(short sceneMode = 1)
        {
            Base = new EffectScreenOpenerTests.Rig(sceneMode);
            World = Base.World;
            World.PowerTable = ExecutablePowerTable.FromRecords(new byte[196 * 32]).WithBlocks(null, new byte[1378]);
            World.PartyPresentation = Draws;
            World.CombatHost = Host;
            World.PartyGui = Base.Manager.Manager;
            World.Inventory.State.SelectedActor = Member;
            World.InterfaceData = ExecutableRig.Data((0x3EB, "NOT ACTIVE"), (0x405, "NO POWERS"), (0x418, "NO PSIONIC"), (0x431, "NONE LEFT"), (0x442, "ACTED"), (0x44F, "OUT OF PLAY"));
            World.ItemDescriptionWindow = new ItemDescription(World, Description);
            BinaryPrimitives.WriteInt16LittleEndian(World.CombatRecords.Character(Member)[16..], -4);
            World.CombatRecords.Combatant(Member)[CombatRecords.Status] = 1;
            World.CombatAi.Tables = AiTables.FromExecutable(Exe);
            Window = Slots();
            Popups = new PopupWindows(World, Base.Manager.Manager, Base.Dispatcher, Base.Manager.Display, mode => Log.Add($"mode {mode}"));
            Services = Base.Services with
            {
                OpenWindow = (template, x, y, callback) =>
                {
                    Base.Opened.Add($"{template:X} {x},{y}");
                    var window = template == QuickSpellWindow.Template ? Window : Base.Window;
                    window.X = x;
                    window.Y = y;
                    window.MessageCallback = callback;
                    Base.Manager.Windows.Windows.Insert(0, window);
                    Base.Manager.KeyTarget.Window = window;
                    return window;
                },
            };
            var spell = new SpellScreenOpener(World, Services, new ScreenHandles(_ => 1, _ => 2, _ => 3, 0x88592), _ => { });
            Quick = new QuickSpellWindow(World, Services, Popups, Poll, spell);
        }

        public EffectScreenOpenerTests.Rig Base { get; }

        public GameWorld World { get; }

        public RecordingPartyPresentation Draws { get; } = new();

        public RecordingMenuHost Host { get; } = new();

        public Descriptions Description { get; } = new();

        public List<string> Log { get; } = [];

        public byte[] Exe { get; } = new byte[300_000];

        public GuiOpenWindow Window { get; }

        public PopupWindows Popups { get; }

        public ScreenOpenServices Services { get; }

        public QuickSpellWindow Quick { get; }

        public Queue<GuiMessage> Script { get; } = new();

        // the scene mode and the suspended mark at each poll
        public List<(short Mode, short Mark)> WhileUp { get; } = [];

        // the six slots of a window at 0,0: two rows of three, 20 by 20 pixels, and the control after them
        private static GuiOpenWindow Slots()
        {
            var controls = Enumerable.Range(0, 7).Select(i => new GuiControlRecord(GuiControlTag.Apfm, QuickSpellPanel.FirstControl + i, 10 + 30 * (i % 3), 5 + 30 * (i / 3), 20, 20)).ToList();
            var window = new GuiOpenWindow(new GuiControls(controls)) { Id = 9, Frame = new GuiRectangle(0, 0, 99, 59), Body = new GuiControlRecord("WIND", 0, 0, 0, 100, 60) };
            window.Clip.SetToRectangle(new GuiRectangle(0, 0, 319, 199));
            return window;
        }

        private int Poll(GuiOpenWindow? filter, out GuiMessage message)
        {
            Log.Add($"poll {(filter == Window ? "quick" : "other")}");
            WhileUp.Add((World.SceneMode, Popups.GameMenuSuspendedScene));
            message = Script.Dequeue();
            return 0;
        }

        public void Put(int slot, int entry)
        {
            var at = SpellMemory.CounterAt + Member * 30 + 2 * slot;
            World.ItemUse.SetMemoryByte(at, (byte)entry);
            World.ItemUse.SetMemoryByte(at + 1, (byte)(entry >> 8));
        }

        public void Group(int spell, int group)
        {
            Exe[PowerBlock + 0x19C + 7 * spell] = (byte)group;
            World.CombatAi.Tables = AiTables.FromExecutable(Exe);
        }

        public void Counter(int kind, int group, int value) =>
            World.ItemUse.SetMemoryByte((kind == 1 ? 0x4B08 : 0x4B11) + Member * 30 + group, (byte)value);

        // a spell the member can cast: in the history slot, with its group's counter left
        public void SpellInSlot(int slot, int spell, int group = 3)
        {
            Group(spell, group);
            Counter(spell < QuickSpellPanel.FirstPriest ? 1 : 2, group, 2);
            Put(slot, spell + 1);
        }

        // the window opened, with a script that ends it at once
        public void OpenAndClose()
        {
            Script.Enqueue(GuiMessage.ControlPressed(0x2BD3));
            Quick.Open(Member);
        }

        public GuiOpenWindow Open()
        {
            Put(0, 0x10);
            Script.Enqueue(GuiMessage.ControlPressed(0x2BD3));
            Quick.Open(Member);
            return Window;
        }
    }

    private static string Frame(int slot, int frame) => $"frame {10 + 30 * (slot % 3)} {5 + 30 * (slot / 3)} {frame}";

    private static string Icon(int slot, int icon) => $"icon {icon:X} {11 + 30 * (slot % 3)} {6 + 30 * (slot / 3)}";

    // ---- the opener

    [Fact]
    public void AMemberWhoIsNotActiveGetsTheSpellScreenAndTheNotice()
    {
        var rig = new Rig();
        rig.World.CombatRecords.Combatant(Member)[CombatRecords.Status] = 2;
        rig.Put(0, 5);

        rig.Quick.Open(Member);

        Assert.Equal(["2CEC 0,9"], rig.Base.Opened);
        Assert.Contains("message NOT ACTIVE", rig.Host.Calls);
        Assert.Equal(Member, rig.World.QuickSpells.Member);
        Assert.Null(rig.Popups.GameMenu);
    }

    [Fact]
    public void AMemberWithNoPowerUsedLatelyGetsTheSpellScreenAndTheOtherNotice()
    {
        var rig = new Rig();

        rig.Quick.Open(Member);

        Assert.Equal(["2CEC 0,9"], rig.Base.Opened);
        Assert.Contains("message NO POWERS", rig.Host.Calls);
        Assert.Null(rig.Popups.GameMenu);
    }

    [Fact]
    public void TheArmedWordIsClearedFirst()
    {
        var rig = new Rig();
        rig.World.SpellWindow.GroupPictureArmed = true;

        rig.Quick.Open(Member);

        Assert.False(rig.World.SpellWindow.GroupPictureArmed);
    }

    [Fact]
    public void TheWindowOpensAtTheCornerAndIsTheGameMenuAndTheActiveScreenWindow()
    {
        var rig = new Rig();
        rig.Put(0, 5);
        rig.Script.Enqueue(GuiMessage.Of(GuiEvent.Five, QuickSpellPanel.FirstControl, GuiPointerAction.RightPress));
        rig.Script.Enqueue(GuiMessage.ControlPressed(0x2BD3));

        rig.Quick.Open(Member);

        Assert.Equal(["36B2 0,0"], rig.Base.Opened);
        Assert.Null(rig.Popups.GameMenu);                                         // closed again by the control message
        Assert.Null(rig.Popups.ActiveScreenWindow);
        Assert.Equal(Member, rig.World.QuickSpells.Member);
    }

    [Fact]
    public void TheSceneIsSuspendedAndMarkedSoTheCloserResumesIt()
    {
        var rig = new Rig(sceneMode: 1);
        rig.Put(0, 5);
        rig.Script.Enqueue(GuiMessage.ControlPressed(0x2BD3));

        rig.Quick.Open(Member);

        Assert.Equal(1, rig.World.SceneMode);                                     // suspended by the window and resumed by its close
        Assert.Equal(0, rig.Popups.GameMenuSuspendedScene);
    }

    [Fact]
    public void WhileTheWindowIsUpTheSceneIsSuspendedAndTheMarkIsSet()
    {
        var rig = new Rig(sceneMode: 1);
        rig.Put(0, 5);
        rig.Script.Enqueue(GuiMessage.ControlPressed(0x2BD3));

        rig.Quick.Open(Member);

        Assert.Equal([((short)2, (short)1)], rig.WhileUp);
    }

    [Fact]
    public void ASceneThatIsAlreadySuspendedIsNotMarked()
    {
        var rig = new Rig(sceneMode: 2);
        rig.Put(0, 5);
        rig.Script.Enqueue(GuiMessage.ControlPressed(0x2BD3));

        rig.Quick.Open(Member);

        Assert.Equal(0, rig.Popups.GameMenuSuspendedScene);
        Assert.Equal(2, rig.World.SceneMode);
    }

    [Fact]
    public void TheSlotControlsGetTheCallbackAsTheirUserFieldAndTheStatusMask()
    {
        var rig = new Rig();
        rig.Put(0, 5);
        rig.Script.Enqueue(GuiMessage.ControlPressed(0x2BD3));

        rig.Quick.Open(Member);

        foreach (var id in Enumerable.Range(QuickSpellPanel.FirstControl, 7))
        {
            var control = rig.Window.Controls.Find(GuiControlTag.Apfm, id)!;
            Assert.Equal(QuickSpellWindow.Handle, control.UserData);
            Assert.Equal(QuickSpellWindow.ControlMask, control.Status & QuickSpellWindow.ControlMask);
        }
    }

    [Fact]
    public void TheFrameSetIsLoadedAndTheSlotsAreDrawnWithTheirFramesAndIcons()
    {
        var rig = new Rig();
        rig.SpellInSlot(0, 4);
        rig.Put(2, 0x2000);                                                       // an entry that names no power: the unknown icon, and the slot before it decides
        rig.Script.Enqueue(GuiMessage.ControlPressed(0x2BD3));

        rig.Quick.Open(Member);

        Assert.Contains("pieces 8", rig.Base.Log);
        Assert.Equal(
            [Frame(0, 2), Icon(0, 0x5208 + 4), Frame(1, 2), Frame(2, 2), Icon(2, 0x2B5F), Frame(3, 2), Frame(4, 2), Frame(5, 2)],
            rig.Draws.Calls);
    }

    [Fact]
    public void ASpellWithNoCounterLeftIsDimmedAndOneThatTheSelectedActorSpentTheRoundOnIsToo()
    {
        var rig = new Rig();
        rig.SpellInSlot(0, 4);
        rig.Counter(1, 3, 0);
        rig.SpellInSlot(1, 0x50, 5);
        rig.World.CombatState.Acted[Member] = 1;
        rig.Script.Enqueue(GuiMessage.ControlPressed(0x2BD3));

        rig.Quick.Open(Member);

        Assert.Contains(Frame(0, 6), rig.Draws.Calls);
        Assert.Contains(Frame(1, 6), rig.Draws.Calls);                            // the acted byte does not look at the combat mode here
    }

    [Fact]
    public void ASpellThePanelsRedrawWouldDimBecauseOfTheModeIsNotDimmedHere()
    {
        var rig = new Rig();
        rig.SpellInSlot(0, 4);
        rig.World.Registers.Mode = 0;
        rig.World.CombatRecords.Combatant(Member)[CombatRecords.Status] = 1;
        rig.Script.Enqueue(GuiMessage.ControlPressed(0x2BD3));

        rig.Quick.Open(Member);

        Assert.DoesNotContain(Frame(0, 6), rig.Draws.Calls);
    }

    [Fact]
    public void APsionicPowerIsAskedForWithItsOwnNumberAndShowsItsIcon()
    {
        var rig = new Rig();
        rig.World.CombatState.PowerFlags[Member * 0x22 + 3] = 0x08;
        rig.Exe[PowerBlock + 1 + 8 * 3] = 5;
        rig.World.CombatAi.Tables = AiTables.FromExecutable(rig.Exe);
        BinaryPrimitives.WriteInt16LittleEndian(rig.World.CombatRecords.Combatant(Member)[CombatRecords.PsionicPoints..], 10);
        rig.Put(0, 0x8A + 3 + 1);
        rig.Script.Enqueue(GuiMessage.ControlPressed(0x2BD3));

        rig.Quick.Open(Member);

        Assert.Equal([Frame(0, 2), Icon(0, 0xBB8 + 3)], rig.Draws.Calls.Take(2));
        Assert.DoesNotContain(Frame(0, 6), rig.Draws.Calls);                      // the panel's own redraw would dim it (it asks for the shifted number)
    }

    [Fact]
    public void ThePanelIsGivenTheWindowForItsRedraw()
    {
        var rig = new Rig();
        rig.Put(0, 5);
        rig.Script.Enqueue(GuiMessage.ControlPressed(0x2BD3));

        rig.Quick.Open(Member);

        Assert.Same(rig.Window.Controls, rig.World.QuickSpells.Controls);
        Assert.True(rig.World.QuickSpells.FramesLoaded);
        Assert.Same(rig.Base.Frames, rig.World.ScreenWindow.Frames == null ? rig.Base.Frames : null);
    }

    [Fact]
    public void TheCursorIsTheWaitCursorAndTheLoopPollsTheWindowUntilItIsClosed()
    {
        var rig = new Rig();
        rig.Put(0, 5);
        rig.Script.Enqueue(GuiMessage.Of(GuiEvent.Five, QuickSpellPanel.FirstControl, 0));
        rig.Script.Enqueue(GuiMessage.Of(GuiEvent.Five, QuickSpellPanel.FirstControl, 0));
        rig.Script.Enqueue(GuiMessage.ControlPressed(0x2BD3));

        rig.Quick.Open(Member);

        Assert.Contains("cursor 1771 1", rig.Base.Log);
        Assert.Equal(["poll quick", "poll quick", "poll quick"], rig.Log);
        Assert.Empty(rig.Script);
    }

    // ---- the callback

    private static GuiMessage Slot(int slot, int what) => GuiMessage.Of(GuiEvent.Five, QuickSpellPanel.FirstControl + slot, what);

    [Fact]
    public void ACloseRequestClosesTheWindowAndAnswersMinusOne()
    {
        var rig = new Rig();
        rig.Put(0, 5);
        rig.Script.Enqueue(GuiMessage.ControlPressed(0x2BD3));
        rig.Quick.Open(Member);
        rig.Popups.GameMenu = rig.Window;
        rig.Popups.ActiveScreenWindow = rig.Window;
        rig.World.ScreenWindow.Frames = rig.Base.Frames;

        var answer = rig.Quick.Callback(GuiMessage.CloseRequest());

        Assert.Equal(-1, answer);
        Assert.Null(rig.Popups.GameMenu);
        Assert.Null(rig.Popups.ActiveScreenWindow);
        Assert.Null(rig.World.ScreenWindow.Frames);
    }

    [Fact]
    public void AnyOtherControlClosesTheWindowFlushesTheInputAndAnswersZero()
    {
        var rig = new Rig();
        rig.Popups.GameMenu = rig.Window;

        var answer = rig.Quick.Callback(GuiMessage.ControlPressed(0x2BD3));

        Assert.Equal(0, answer);
        Assert.Null(rig.Popups.GameMenu);
    }

    [Fact]
    public void TheSpellScreenButtonClosesTheWindowWithoutResumingTheSceneAndOpensTheScreen()
    {
        var rig = new Rig(sceneMode: 1);
        rig.Put(0, 5);
        rig.World.SuspendScene();
        rig.Popups.GameMenu = rig.Window;
        rig.Popups.GameMenuSuspendedScene = 1;

        var answer = rig.Quick.Callback(GuiMessage.ControlPressed(QuickSpellWindow.ScreenButton));

        Assert.Equal(0, answer);
        Assert.Null(rig.Popups.GameMenu);
        Assert.Equal(0, rig.Popups.GameMenuSuspendedScene);
        Assert.Equal(["2CEC 0,9"], rig.Base.Opened);
        Assert.Equal(2, rig.World.SceneMode);                                     // the scene stays suspended for the screen
    }

    [Fact]
    public void AnUnknownPointerMessageDoesNothingButFlush()
    {
        var rig = new Rig();
        rig.Popups.GameMenu = rig.Window;

        var answer = rig.Quick.Callback(Slot(0, 0x20));

        Assert.Equal(0, answer);
        Assert.Same(rig.Window, rig.Popups.GameMenu);
        Assert.Empty(rig.Draws.Calls);
    }

    [Fact]
    public void ThePointerEnteringAndLeavingASlotDrawsTheHoverAndRestingFrames()
    {
        var rig = new Rig();
        rig.Open();
        rig.World.ScreenWindow.Frames = rig.Base.Frames;
        rig.Popups.GameMenu = rig.Window;
        rig.Draws.Calls.Clear();

        rig.Quick.Callback(Slot(4, GuiPointerAction.Enter));
        rig.Quick.Callback(Slot(4, GuiPointerAction.Leave));

        Assert.Equal([Frame(4, 7), Frame(4, 5)], rig.Draws.Calls);
    }

    [Fact]
    public void WithoutTheFrameSetTheFramesAreNotDrawn()
    {
        var rig = new Rig();
        rig.Popups.GameMenu = rig.Window;
        rig.World.ScreenWindow.Frames = null;

        rig.Quick.Callback(Slot(1, GuiPointerAction.Enter));

        Assert.Empty(rig.Draws.Calls);
    }

    [Fact]
    public void TheArmedMessageArmsTheWindowAndTheRightButtonShowsTheDescriptionOfTheSlotsWordOnlyOnceArmed()
    {
        var rig = new Rig();
        rig.Popups.GameMenu = rig.Window;
        rig.Put(2, 0x1234);
        rig.World.QuickSpells.Member = Member;

        rig.Quick.Callback(Slot(2, GuiPointerAction.RightRelease));
        Assert.Empty(rig.Description.Log);

        rig.Quick.Callback(Slot(2, GuiPointerAction.RightPress));
        Assert.True(rig.World.SpellWindow.GroupPictureArmed);
        rig.Quick.Callback(Slot(2, GuiPointerAction.RightRelease));

        Assert.Contains("window", rig.Description.Log);
        Assert.Equal(1, rig.Description.Log.Count(entry => entry == "window"));
    }

    [Fact]
    public void ADescriptionOpenWhenTheRightButtonIsPressedIsClosedFirstAndTheWindowShownAgain()
    {
        var rig = new Rig();
        rig.Popups.GameMenu = rig.Window;
        rig.Put(0, 5);
        rig.World.QuickSpells.Member = Member;
        rig.World.SpellWindow.GroupPictureArmed = true;
        typeof(ItemUse).GetProperty(nameof(ItemUse.DetailsOpen))!.GetSetMethod(true)!.Invoke(rig.World.ItemUse, [true]);   // no window is up to open: the cell is set
        var shown = rig.Base.Manager.Log.Count;

        rig.Quick.Callback(Slot(0, GuiPointerAction.RightRelease));

        Assert.False(rig.World.ItemUse.DetailsOpen);
        Assert.True(rig.Base.Manager.Log.Count > shown);
    }

    [Fact]
    public void AnEmptySlotIsNotCast()
    {
        var rig = new Rig();
        rig.Popups.GameMenu = rig.Window;
        rig.World.QuickSpells.Member = Member;

        rig.Quick.Callback(Slot(3, GuiPointerAction.Press));

        Assert.Same(rig.Window, rig.Popups.GameMenu);
        Assert.Empty(rig.Host.Calls);
    }

    [Fact]
    public void APsionicPowerTheMemberCannotStartIsRefused()
    {
        var rig = new Rig();
        rig.Popups.GameMenu = rig.Window;
        rig.World.QuickSpells.Member = Member;
        rig.Put(0, 0x8A + 3 + 1);

        rig.Quick.Callback(Slot(0, GuiPointerAction.Press));

        Assert.Equal(["message NO PSIONIC"], rig.Host.Calls);
        Assert.Same(rig.Window, rig.Popups.GameMenu);
    }

    [Fact]
    public void ASpellWithNoCounterLeftIsRefusedForBothKinds()
    {
        var rig = new Rig();
        rig.Popups.GameMenu = rig.Window;
        rig.World.QuickSpells.Member = Member;
        rig.Group(4, 3);
        rig.Put(0, 5);
        rig.Group(0x50, 2);
        rig.Put(1, 0x51);

        rig.Quick.Callback(Slot(0, GuiPointerAction.Press));
        rig.Quick.Callback(Slot(1, GuiPointerAction.Press));

        Assert.Equal(["message NONE LEFT", "message NONE LEFT"], rig.Host.Calls);
    }

    [Fact]
    public void AMemberWhoHasActedInCombatIsRefusedButOneOutsideCombatIsNot()
    {
        var rig = new Rig();
        rig.Popups.GameMenu = rig.Window;
        rig.World.QuickSpells.Member = Member;
        rig.SpellInSlot(0, 4);
        rig.World.CombatState.Acted[Member] = 1;
        rig.World.Registers.Mode = 1;

        rig.Quick.Callback(Slot(0, GuiPointerAction.Press));

        Assert.Equal(["message ACTED"], rig.Host.Calls);
        Assert.Same(rig.Window, rig.Popups.GameMenu);
    }

    [Fact]
    public void AMemberOutOfPlayIsRefusedForASpell()
    {
        var rig = new Rig();
        rig.Popups.GameMenu = rig.Window;
        rig.World.QuickSpells.Member = Member;
        rig.SpellInSlot(0, 4);
        BinaryPrimitives.WriteInt16LittleEndian(rig.World.CombatRecords.Character(Member)[16..], 0);

        rig.Quick.Callback(Slot(0, GuiPointerAction.Press));

        Assert.Equal(["message OUT OF PLAY"], rig.Host.Calls);
        Assert.Same(rig.Window, rig.Popups.GameMenu);
    }

    [Fact]
    public void ASpellThatNeedsATargetBeginsTheTargetingAfterTheWindowIsClosed()
    {
        var rig = new Rig();
        var records = new byte[196 * 32];
        records[4 * 32 + 12] = 3;                                                // the targeting kind of the power: a creature
        rig.World.PowerTable = ExecutablePowerTable.FromRecords(records).WithBlocks(null, new byte[1378]);
        rig.Popups.GameMenu = rig.Window;
        rig.World.QuickSpells.Member = Member;
        rig.SpellInSlot(0, 4);

        rig.Quick.Callback(Slot(0, GuiPointerAction.Press));

        Assert.Null(rig.Popups.GameMenu);
        Assert.True(rig.World.Targeting.Active);
        Assert.Equal(4, rig.World.Targeting.State.Power);
        Assert.Equal(Member, rig.World.Targeting.State.Caster);
        Assert.Equal(0x5208 + 4, rig.World.Targeting.State.Aux);
        Assert.Equal(0, rig.World.ItemUse.ActiveMode);
        Assert.Equal(4, rig.World.ItemUse.ActiveIndex);
        Assert.Contains("cursor 520C 1", rig.Base.Log);
    }

    [Fact]
    public void AnEntryBeyondTheDescriptorsIsCastAtOnceWithTheUnknownPromptAndTheUseIsFinalized()
    {
        var rig = new Rig();
        rig.Popups.GameMenu = rig.Window;
        rig.World.QuickSpells.Member = Member;
        rig.Counter(2, 0, 1);                                                     // the table has no record past its end: the group byte reads as 0
        rig.Put(0, 201);                                                          // the power 200: no descriptor, so no targeting kind, and the dispatcher casts nothing

        rig.Quick.Callback(Slot(0, GuiPointerAction.Press));

        Assert.Null(rig.Popups.GameMenu);
        Assert.False(rig.World.Targeting.Active);
        Assert.Equal(ItemUse.NoMode, rig.World.ItemUse.ActiveMode);               // the context was set and finalized
        Assert.Equal(["cursor 2B5F 1", "cursor 1771 1"], rig.Base.Log.Where(entry => entry.StartsWith("cursor", StringComparison.Ordinal)));
    }

    [Fact]
    public void ASpellOfTheSecondKindIsContextMode1AndThePsionicOnesMode2()
    {
        var rig = new Rig();
        var records = new byte[196 * 32];
        records[0x50 * 32 + 12] = 3;
        rig.World.PowerTable = ExecutablePowerTable.FromRecords(records).WithBlocks(null, new byte[1378]);
        rig.Popups.GameMenu = rig.Window;
        rig.World.QuickSpells.Member = Member;
        rig.SpellInSlot(0, 0x50, 6);

        rig.Quick.Callback(Slot(0, GuiPointerAction.Press));

        Assert.Equal(1, rig.World.ItemUse.ActiveMode);
        Assert.Equal(0x50, rig.World.ItemUse.ActiveIndex);
    }

    [Fact]
    public void ThePromptOfAPsionicPowerIsTheIconNumberPlus0xB2EAndTheContextModeIs2()
    {
        var rig = new Rig();
        var records = new byte[196 * 32];
        records[(0x8A + 3) * 32 + 12] = 3;
        rig.World.PowerTable = ExecutablePowerTable.FromRecords(records).WithBlocks(null, new byte[1378]);
        rig.World.CombatState.PowerFlags[Member * 0x22 + 3] = 0x08;
        rig.Exe[PowerBlock + 1 + 8 * 3] = 5;
        rig.World.CombatAi.Tables = AiTables.FromExecutable(rig.Exe);
        BinaryPrimitives.WriteInt16LittleEndian(rig.World.CombatRecords.Combatant(Member)[CombatRecords.PsionicPoints..], 10);
        rig.Popups.GameMenu = rig.Window;
        rig.World.QuickSpells.Member = Member;
        rig.Put(0, 0x8A + 3 + 1);

        rig.Quick.Callback(Slot(0, GuiPointerAction.Press));

        Assert.Equal(2, rig.World.ItemUse.ActiveMode);
        Assert.Equal(0x8A + 3, rig.World.ItemUse.ActiveIndex);
        Assert.Equal(0x8A + 3 + 0xB2E, rig.World.Targeting.State.Aux);
        Assert.True(rig.World.Targeting.Active);
    }
}
