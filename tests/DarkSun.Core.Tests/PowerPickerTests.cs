using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>
/// The psionic power picker's list and label (overlay 196, sub_8D8B7 and sub_8D479), from the original's symbolic assembly, and the class window's closing
/// (sub_8E3CF, matched C) and the command bar's help line (sub_6BB1A, matched C). The original has no captured case for them.
/// </summary>
public sealed class PowerPickerTests
{
    private const int Member = 1;
    private const int Left = 100;
    private const int Top = 50;
    private const int DataSegment = 297312;

    private sealed class Rig
    {
        public GameWorld World { get; }

        public RecordingPartyPresentation Draws { get; } = new();

        public PartsCanvas Window { get; } = new() { Left = Left, Top = Top };

        public List<string> Log { get; } = [];

        public Rig(ExecutablePowerTable? table = null)
        {
            World = PartyScreenRulesTests.PartyWorld(table);
            World.PartyPresentation = Draws;
            World.Inventory.State.SelectedActor = Member;
            World.ScreenWindow.Frames = new NamedBitmap("frames", 20, 20, Log);
            // the picker's 21 list buttons, 20 by 20 pixels in a row of 30
            Window.Controls = new GuiControls(Enumerable.Range(0, PowerPicker.Buttons)
                .Select(i => new GuiControlRecord("APFM", PowerPicker.FirstControl + i, 10 + 30 * i, 5, 20, 20, UserData: 1)));
            World.PowerPicker.Window = Window;
            var exe = new byte[DataSegment + 0x3600];
            Encoding.Latin1.GetBytes("%C%C%C%s").CopyTo(exe, DataSegment + 0x3018);
            World.InterfaceData = PartsData.FromExecutable(exe);
        }

        public GuiControlRecord Button(int index) => Window.Controls.Find("APFM", PowerPicker.FirstControl + index)!;

        public NamedBitmap Icon(int power)
        {
            var icon = new NamedBitmap($"power{power}", 16, 16, Log);
            Draws.Icons[PowerPicker.FirstPowerIcon + power] = icon;
            return icon;
        }
    }

    // powers 0, 5 and 7 are in the group 1, power 3 in the group 2
    private static ExecutablePowerTable Table() => PartyScreenRulesTests.Table((0, 1), (3, 2), (5, 1), (7, 1));

    private static string Frame(int index) => $"draw frames {Left + 10 + 30 * index} {Top + 5} 5 shown";

    private static string Icon(int index, int power) => $"draw power{power} {Left + 11 + 30 * index} {Top + 6} 0 quiet";

    [Fact]
    public void TheListHoldsThePowersOfTheGroupTheMemberLacksOrHoldsBelowTheTopLevel()
    {
        var rig = new Rig(Table());
        // power 0 is held at level 3 (listed again), power 5 at the top level 0x1E (not listed), power 7 is not held (listed)
        rig.World.CombatState.PowerFlags[Member * 0x22 + 0] = 3 << 3;
        rig.World.CombatState.PowerFlags[Member * 0x22 + 5] = 0x1E << 3;
        rig.World.SpellScreenState.PowerGroup[Member] = 1;
        rig.Icon(0);
        rig.Icon(7);

        Assert.Equal(0, rig.World.PowerPicker.RedrawList());

        Assert.Equal([0, 7, 0], rig.World.SpellScreenState.Entries[..3]);
        Assert.Equal(["load icon BB8", Icon(0, 0), Frame(0), "load icon BBF", Icon(1, 7), Frame(1)], rig.Draws.Calls);
    }

    [Fact]
    public void EveryListedButtonTakesTheCallbackAndTheRestLoseIt()
    {
        var rig = new Rig(Table());
        rig.World.SpellScreenState.PowerGroup[Member] = 1;

        rig.World.PowerPicker.RedrawList();

        // powers 0, 5 and 7 are all listed (none is held)
        Assert.Equal([PowerPicker.ButtonCallback, PowerPicker.ButtonCallback, PowerPicker.ButtonCallback], Enumerable.Range(0, 3).Select(i => rig.Button(i).UserData));
        Assert.Equal((ushort)0x66, rig.Button(0).Status);
        Assert.All(Enumerable.Range(3, PowerPicker.Buttons - 3), i => Assert.Equal(0u, rig.Button(i).UserData));
    }

    [Fact]
    public void AnEmptyListClearsEveryButton()
    {
        var rig = new Rig(Table());
        rig.World.SpellScreenState.PowerGroup[Member] = 3;

        rig.World.PowerPicker.RedrawList();

        Assert.Equal(0, rig.World.SpellScreenState.Entries[0]);
        Assert.All(Enumerable.Range(0, PowerPicker.Buttons), i => Assert.Equal(0u, rig.Button(i).UserData));
        Assert.Empty(rig.Draws.Calls);
    }

    [Fact]
    public void AnIconThatCannotBeReadLeavesTheFrameAtTheLastRectangle()
    {
        var rig = new Rig(Table());
        rig.World.SpellScreenState.PowerGroup[Member] = 1;
        rig.Icon(0);

        rig.World.PowerPicker.RedrawList();

        // power 5 has no icon: its frame is drawn where the last icon's rectangle was; power 7 as well
        Assert.Equal(["load icon BB8", Icon(0, 0), Frame(0), "load icon BBD", Frame(0), "load icon BBF", Frame(0)], rig.Draws.Calls);
    }

    [Fact]
    public void WithoutTheFrameSetOnlyTheIconsAreDrawn()
    {
        var rig = new Rig(Table());
        rig.World.ScreenWindow.Frames = null;
        rig.World.SpellScreenState.PowerGroup[Member] = 2;
        rig.Icon(3);

        rig.World.PowerPicker.RedrawList();

        Assert.Equal(["load icon BBB", Icon(0, 3)], rig.Draws.Calls);
    }

    // ---- the label

    [Fact]
    public void TheLabelCentresTwoLinesAndShowsTheRectangleTheyCover()
    {
        var rig = new Rig();

        rig.World.PowerPicker.DrawLabel(rig.Window, 0x46, 0x9F, 0xD3, 0xFE, 0xD0, "ABCD", "XY");

        // the width 0x9F halves to 79; the lines are 32 and 16 wide, so they start at 63 and 71; the second is 7 lower
        Assert.Equal(["format 63,70 %C%C%C%s [0,255,254,211,20,254,ABCD]", "format 71,77 %C%C%C%s [0,255,254,211,20,254,XY]",
            $"present {Left + 63},{Top + 0x46 + 2},{Left + 95},{Top + 0x46 + 16}"], rig.Window.Log);
        Assert.Equal("ABCD", rig.World.PowerPicker.LabelFirst);
        Assert.Equal("XY", rig.World.PowerPicker.LabelSecond);
    }

    [Fact]
    public void TheNextLabelErasesTheLastOneFirstInTheBackgroundColour()
    {
        var rig = new Rig();
        rig.World.PowerPicker.DrawLabel(rig.Window, 0x46, 0x9F, 0xD3, 0xFE, 0xD0, "ABCD", "XY");
        rig.Window.Log.Clear();

        rig.World.PowerPicker.DrawLabel(rig.Window, 0x46, 0x9F, 0xD3, 0xFE, 0xD0, "AB", "WXYZ");

        // the old first line, the new first line, the old second line, the new second line; the span is that of the widest of them
        Assert.Equal(["format 63,70 %C%C%C%s [0,255,254,208,20,208,ABCD]", "format 71,70 %C%C%C%s [0,255,254,211,20,254,AB]",
            "format 71,77 %C%C%C%s [0,255,254,208,20,208,XY]", "format 63,77 %C%C%C%s [0,255,254,211,20,254,WXYZ]",
            $"present {Left + 63},{Top + 0x46 + 2},{Left + 95},{Top + 0x46 + 16}"], rig.Window.Log);
        Assert.Equal("AB", rig.World.PowerPicker.LabelFirst);
    }

    [Fact]
    public void ALabelWiderThanTheCentreHalvesWithATruncatingDivision()
    {
        var rig = new Rig();

        // width 11 halves to 5; "ABCDE" is 40 wide, 20 half: the line starts at 5 - 20 = -15
        rig.World.PowerPicker.DrawLabel(rig.Window, 10, 11, 1, 2, 3, "ABCDE", "A");

        Assert.Equal("format -15,10 %C%C%C%s [0,255,254,1,20,2,ABCDE]", rig.Window.Log[0]);
        Assert.Equal($"present {Left - 15},{Top + 12},{Left + 25},{Top + 26}", rig.Window.Log[^1]);
    }

    // ---- the class window and the command bar's help

    [Fact]
    public void ClosingTheClassWindowClearsTheIdleCallbackAndTakesTheWindowAway()
    {
        var rig = new Rig();
        var dispatcher = new GuiDispatcher(new GuiWindowList(), new GuiKeyTarget());
        dispatcher.SetIdleCallback(_ => 0);
        var window = rig.World.ClassWindow;
        window.Dispatcher = dispatcher;
        window.IsOpen = true;

        window.Close();

        Assert.Null(dispatcher.IdleCallback);
        Assert.False(window.IsOpen);
        Assert.Equal(["close class"], rig.Draws.Calls);
    }

    [Fact]
    public void ClosingWhileAnotherWindowIsActiveLeavesTheScreenAndStillClearsThePointer()
    {
        var rig = new Rig();
        var window = rig.World.ClassWindow;
        window.IsOpen = true;
        window.ActiveWindowOpen = true;

        window.Close();

        Assert.False(window.IsOpen);
        Assert.Empty(rig.Draws.Calls);
    }

    [Fact]
    public void ClosingAWindowThatIsNotOpenTakesNothingAway()
    {
        var rig = new Rig();

        rig.World.ClassWindow.Close();

        Assert.Empty(rig.Draws.Calls);
    }

    [Fact]
    public void TheHelpLineIsTheDescriptionLineOfTheMainWindow()
    {
        var rig = new Rig();
        rig.Window.Controls = new GuiControls([new GuiControlRecord("APFM", HudText.DescriptionControl, 20, 30, 150, 8)]);

        rig.World.CommandBar.ShowHelp(rig.Window, 0x2843, "Map");

        // the caption bar is cleared and the text, upper-cased, is written centred 0x57 right of the control's left edge
        Assert.Contains(rig.Window.Log, line => line.Contains("MAP", StringComparison.Ordinal));
        Assert.Equal((short)('M' + 'a' + 'p'), rig.World.HudText.DescriptionSum);
    }
}
