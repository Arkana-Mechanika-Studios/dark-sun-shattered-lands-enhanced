using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>
/// The party's spell and psionic screen window (overlay 198): its closing (sub_8F9D3, matched C) and the group picture's button (sub_90A02, mechanical asm), from the original's
/// code. The original has no captured case for them.
/// </summary>
public sealed class SpellScreenWindowTests
{
    private const int Member = 1;
    private const int Left = 100;
    private const int Top = 50;
    private const int DataSegment = 297312;
    private const int GroupIcon = 0xBE5;

    private sealed class Descriptions : IItemDetailsHost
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

        public IWindowCanvas OpenDescriptionWindow(int x, int y) => new PartsCanvas();

        public void SetControlCallback(IWindowCanvas window, int control, int mask)
        {
        }
    }

    private sealed class Rig
    {
        public GameWorld World { get; }

        public RecordingPartyPresentation Draws { get; } = new();

        public PartsCanvas Window { get; } = new() { Left = Left, Top = Top };

        public ManagerRig Manager { get; } = new();

        public Step6ScontainerTests.Presentation Item { get; } = new();

        public Descriptions Description { get; } = new();

        public Rig()
        {
            World = PartyScreenRulesTests.PartyWorld();
            World.PartyPresentation = Draws;
            World.PartyGui = Manager.Manager;
            World.ItemUse.Presentation = Item;
            World.Inventory.State.SelectedActor = Member;
            World.ScreenWindow.Frames = new NamedBitmap("frames", 20, 20, []);
            World.ScreenWindow.Left = Left;
            World.ScreenWindow.Top = Top;
            World.ScreenWindow.Controls = new GuiControls([new GuiControlRecord("APFM", ScreenWindow.FirstListControl + 0x22, 12, 7, 20, 20)]);
            World.SpellWindow.Window = Window;
            World.SpellScreenState.GroupIconId = GroupIcon;
            World.ItemDescriptionWindow = new ItemDescription(World, Description);
            var exe = new byte[DataSegment + 0x3600];
            Encoding.Latin1.GetBytes(OriginalText.Get(OriginalMessage.TurnUndead)).CopyTo(exe, DataSegment + 0x3262);
            Encoding.Latin1.GetBytes("%C%C%C%s").CopyTo(exe, DataSegment + 0x1CEA);
            BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(DataSegment + 0x30F8), 0x22);
            World.InterfaceData = PartsData.FromExecutable(exe);
        }

        public static GuiMessage Event(int action) => GuiMessage.Of(GuiNotifications.NotifyEvent, ScreenWindow.FirstListControl + 0x22, action);

        public string FrameCall(int frame, bool shown) => $"draw frames {Left + 12} {Top + 7} {frame} {(shown ? "shown" : "quiet")}";
    }

    // ---- the closing (sub_8F9D3)

    [Fact]
    public void ClosingRemembersTheScreenGivesUpTheResourcesAndTakesTheWindowAway()
    {
        var rig = new Rig();
        var dispatcher = new GuiDispatcher(new GuiWindowList(), new GuiKeyTarget());
        dispatcher.SetIdleCallback(_ => 0);
        rig.World.SpellWindow.Dispatcher = dispatcher;
        rig.World.HudHelp.FirstPowerHelp = "first";
        rig.World.HudHelp.SecondPowerHelp = "second";
        rig.World.SpellScreenState.GroupIcon = new NamedBitmap("group", 8, 8, []);
        rig.World.Inventory.State.PortraitTarget = 1;

        rig.World.SpellWindow.Close();

        var screens = rig.World.Screens;
        Assert.Equal(Member, screens.RememberedActor);
        Assert.Equal(RememberedScreenKind.Spells, screens.RememberedScreen[Member]);
        Assert.Null(dispatcher.IdleCallback);
        Assert.Null(rig.World.HudHelp.FirstPowerHelp);
        Assert.Null(rig.World.HudHelp.SecondPowerHelp);
        Assert.Null(rig.World.SpellScreenState.GroupIcon);
        Assert.Null(rig.World.ScreenWindow.Frames);
        Assert.Null(rig.World.ScreenWindow.Controls);
        Assert.Equal(["close spell"], rig.Draws.Calls);
        Assert.Equal(0, rig.World.Inventory.State.PortraitTarget);
    }

    [Fact]
    public void ClosingTheOpenItemDetailsFirstAndWithoutAWindowClosesNothingElse()
    {
        var w = new PartsWorld();
        w.Describe(3, 120, 4, 14);
        w.World.ItemUse.OpenDetails(3, 10, 10, 0);
        var draws = new RecordingPartyPresentation();
        w.World.PartyPresentation = draws;

        w.World.SpellWindow.Close();

        Assert.False(w.World.ItemUse.DetailsOpen);
        Assert.Empty(draws.Calls);
    }

    // orig: sub_92316 exe 0x8B236 frees the window DS:40DF holds, where sub_936D6 keeps the description too (native sweeps/windows/cr16-wind15503-w4)
    [Fact]
    public void ClosingTheDetailsClosesADescriptionInTheSameCell()
    {
        var w = new PartsWorld();
        w.Host.DescribeItem(1);
        Assert.True(w.World.ItemUse.DetailsWindowHeld);
        w.World.ItemUse.CloseDetails();
        Assert.False(w.World.ItemUse.DetailsWindowHeld);
        Assert.Equal("close description", w.Host.Log[^1]);
    }

    // orig: DS:9CDC is both the armed word and the last word of the list DS:9B86..DS:9CDD (native sweeps/windows/cr16-wind03020-w3: the action menu's press leaves it 1)
    [Fact]
    public void TheArmedWordIsTheListsLastWord()
    {
        var w = new PartsWorld();
        w.World.SpellWindow.GroupPictureArmed = true;
        Assert.Equal(1, w.World.SpellScreenState.Entries[SpellScreenState.Capacity - 1]);
        w.World.SpellScreenState.Entries[SpellScreenState.Capacity - 1] = 0;
        Assert.False(w.World.SpellWindow.GroupPictureArmed);
    }

    [Fact]
    public void ClosingTwiceClosesTheWindowOnce()
    {
        var rig = new Rig();

        rig.World.SpellWindow.Close();
        rig.World.SpellWindow.Close();

        Assert.Equal(["close spell"], rig.Draws.Calls);
    }

    // ---- the group picture's button (sub_90A02)

    [Fact]
    public void ThePointerEnteringDrawsTheHoverFrameAndTheHint()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var rig = new Rig();

        Assert.Equal(0, rig.World.SpellWindow.GroupPictureEvent(Rig.Event(GuiPointerAction.Enter)));

        Assert.Equal([rig.FrameCall(4, shown: true)], rig.Draws.Calls);
        Assert.Contains(rig.Window.Log, l => l.Contains(OriginalText.Get(OriginalMessage.TurnUndead), StringComparison.Ordinal));
    }

    [Fact]
    public void ThePointerLeavingDrawsThePlainFrameAndClearsTheHint()
    {
        var rig = new Rig();

        rig.World.SpellWindow.GroupPictureEvent(Rig.Event(GuiPointerAction.Leave));

        Assert.Equal([rig.FrameCall(5, shown: true)], rig.Draws.Calls);
        Assert.Equal(["control 2C35 ''", "refresh"], rig.Window.Log);
    }

    [Fact]
    public void WhileTheItemDetailsAreOpenTheHoverDoesNothing()
    {
        var w = new PartsWorld();
        w.Describe(3, 120, 4, 14);
        w.World.ItemUse.OpenDetails(3, 10, 10, 0);
        var window = new PartsCanvas();
        w.World.SpellWindow.Window = window;
        var draws = new RecordingPartyPresentation();
        w.World.PartyPresentation = draws;

        w.World.SpellWindow.GroupPictureEvent(Rig.Event(GuiPointerAction.Enter));
        w.World.SpellWindow.GroupPictureEvent(Rig.Event(GuiPointerAction.Leave));

        Assert.Empty(draws.Calls);
        Assert.Empty(window.Log);
    }

    [Fact]
    public void AnUnarmedPressDoesNothing()
    {
        var rig = new Rig();

        Assert.Equal(0, rig.World.SpellWindow.GroupPictureEvent(Rig.Event(GuiPointerAction.Release)));

        Assert.Empty(rig.Draws.Calls);
        Assert.Empty(rig.Item.Log);
    }

    [Fact]
    public void TheArmedActionArmsTheButton()
    {
        var rig = new Rig();

        rig.World.SpellWindow.GroupPictureEvent(Rig.Event(SpellScreenWindow.Armed));

        Assert.True(rig.World.SpellWindow.GroupPictureArmed);
    }

    [Fact]
    public void AnArmedPressClosesTheScreenAndBeginsTheTargetingOfTheTurning()
    {
        var rig = new Rig();
        rig.World.SpellWindow.GroupPictureArmed = true;
        rig.World.SceneMode = 2;
        rig.World.HudHelp.FirstPowerHelp = "first";

        Assert.Equal(0, rig.World.SpellWindow.GroupPictureEvent(Rig.Event(GuiPointerAction.Release)));

        // the pressed frame, then the screen is closed
        Assert.Equal([rig.FrameCall(5, shown: false), "close spell"], rig.Draws.Calls);
        Assert.Null(rig.World.HudHelp.FirstPowerHelp);
        Assert.Contains($"prompt {GroupIcon:X} 1", rig.Item.Log);
        Assert.Equal(0, rig.World.Inventory.State.ActivePrompt);             // the store of the icon is overwritten by the context (mode 255 has no prompt)
        Assert.Equal(1, rig.World.SceneMode);
        Assert.Equal(1, rig.Manager.Log.Count(c => c == "present"));
        Assert.Equal(Member, rig.World.ItemUse.ActiveActor);
        Assert.Equal(255, rig.World.ItemUse.ActiveMode);
        Assert.Equal(SpellScreenWindow.TurnUndead, rig.World.ItemUse.ActiveIndex);
        var targeting = rig.World.Targeting.State;
        Assert.Equal((Member, GroupIcon, SpellScreenWindow.TurnUndead, 0), (targeting.Caster, targeting.Aux, targeting.Power, targeting.Aux2));
        Assert.True(rig.World.Targeting.Active);
    }

    [Fact]
    public void ThePressEndsTheMembersTurnInCombat()
    {
        var rig = new Rig();
        rig.World.SpellWindow.GroupPictureArmed = true;
        rig.World.Registers.Mode = 1;
        rig.World.CombatState.ActionWords[Member] = 5;
        rig.World.Engine.Input.CursorSource = Member;

        rig.World.SpellWindow.GroupPictureEvent(Rig.Event(GuiPointerAction.Release));

        Assert.Equal(0, rig.World.CombatState.ActionWords[Member]);
    }

    [Fact]
    public void TheRightButtonShowsTheGroupsDescriptionAndArmsTheButton()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var rig = new Rig();

        Assert.Equal(0, rig.World.SpellWindow.GroupPictureEvent(Rig.Event(GuiPointerAction.RightRelease)));

        Assert.True(rig.World.SpellWindow.GroupPictureArmed);
        Assert.Contains(rig.Window.Log, l => l.Contains(OriginalText.Get(OriginalMessage.TurnUndead), StringComparison.Ordinal));
        // the counter is the group's icon less 0xBE4 plus 0xC5: 0xBE5 -> 0xC6, whose icon is 0x5208 + 0xC5 less ... a counter from 0xAC on is 0x2B5F
        Assert.Contains("mode 6", rig.Description.Log);
    }

    [Fact]
    public void TheRightButtonClosesTheOpenDetailsAndDrawsTheWindowFirst()
    {
        var w = new PartsWorld();
        w.Describe(3, 120, 4, 14);
        w.World.ItemUse.OpenDetails(3, 10, 10, 0);
        var window = new PartsCanvas();
        w.World.SpellWindow.Window = window;
        w.World.PartyPresentation = new RecordingPartyPresentation();
        w.World.InterfaceData = PartsData.FromExecutable(new byte[DataSegment + 0x3600]);
        w.World.ItemDescriptionWindow = new ItemDescription(w.World, new Descriptions());

        w.World.SpellWindow.GroupPictureEvent(Rig.Event(GuiPointerAction.RightRelease));

        Assert.False(w.World.ItemUse.DetailsOpen);
        Assert.Equal("redraw", window.Log[0]);
    }

    [Fact]
    public void AnotherActionDoesNothing()
    {
        var rig = new Rig();

        Assert.Equal(0, rig.World.SpellWindow.GroupPictureEvent(Rig.Event(1)));

        Assert.Empty(rig.Draws.Calls);
        Assert.Empty(rig.Window.Log);
    }
}
