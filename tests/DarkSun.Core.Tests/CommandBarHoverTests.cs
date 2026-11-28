using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>The help line of the command bar (overlay 165): sub_6BB32 (cleared once) and sub_6B91D (the hover callback) from the original's matched C. The original has no captured case.</summary>
public sealed class CommandBarHoverTests
{
    private const int DataSegment = 297312;
    private const int Left = 10;
    private const int Top = 20;

    private sealed class Rig
    {
        public Rig()
        {
            World = PartyScreenRulesTests.PartyWorld();
            var exe = new byte[DataSegment + 0x3600];
            Put(exe, 0x0C7D, "");
            // the first row's table at DS:0C46 (the control 0x27D9 first) and the second row's at DS:3272
            for (var i = 0; i < 11; i++)
            {
                Pointer(exe, 0x0C46 + 4 * i, 0x3400 + 0x10 * i);
                Put(exe, 0x3400 + 0x10 * i, $"FIRST{i}");
            }
            for (var i = 0; i < 7; i++)
            {
                Pointer(exe, 0x3272 + 4 * i, 0x3500 + 0x10 * i);
                Put(exe, 0x3500 + 0x10 * i, $"SECOND{i}");
            }
            World.InterfaceData = PartsData.FromExecutable(exe);
            // the bar covers x 0..119 and y 0..19 of the window; the first row's buttons are 10 wide from x 0, the second row's from x 50
            var controls = new List<GuiControlRecord> { new("APFM", CommandBarWindow.BarControl, 0, 0, 120, 20) };
            for (var i = 0; i < 10; i++)
            {
                controls.Add(new GuiControlRecord("APFM", CommandBarWindow.FirstButton + i, 10 * i, 0, 10, 10));
            }
            for (var i = 0; i < 7; i++)
            {
                controls.Add(new GuiControlRecord("APFM", CommandBarWindow.FirstSecondButton + i, 50 + 10 * i, 10, 10, 10));
            }
            Window = new PartsCanvas { Left = Left, Top = Top, Controls = new GuiControls(controls) };
            World.CommandBar.Window = Window;
        }

        public GameWorld World { get; }

        public PartsCanvas Window { get; }

        // the notification of a pointer at a window point
        public int Move(int x, int y) => World.CommandBar.Hover(GuiMessage.Of(GuiNotifications.NotifyEvent, CommandBarWindow.BarControl, GuiPointerAction.Leave, 0, 0, 0, Left + x, Top + y));

        public static void Put(byte[] exe, int offset, string text) => Encoding.Latin1.GetBytes(text).CopyTo(exe, DataSegment + offset);

        public static void Pointer(byte[] exe, int at, int target) => BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(DataSegment + at), (ushort)target);
    }

    // ---- sub_6BB32

    [Fact]
    public void TheHelpLineIsClearedOnceAndMarkedAsCleared()
    {
        var rig = new Rig();

        rig.World.CommandBar.ClearHelp(rig.Window, 0x2843);
        rig.World.CommandBar.ClearHelp(rig.Window, 0x2843);

        Assert.Equal(["control 2843 ''", "refresh"], rig.Window.Log);
        Assert.True(rig.World.HudText.DescriptionIsDefault);
    }

    [Fact]
    public void TheDescriptionLineIsClearedThroughTheDescriptionDraw()
    {
        var rig = new Rig();
        rig.Window.Controls = new GuiControls([new GuiControlRecord("APFM", HudText.DescriptionControl, 20, 30, 150, 8)]);
        rig.World.HudText.DescriptionSum = 77;
        rig.World.HudText.DescriptionWidth = 16;

        rig.World.CommandBar.ClearHelp(rig.Window, HudText.DescriptionControl);

        // the empty text sums to 0, which differs from the last drawn one: the caption bar is cleared and nothing is written
        Assert.Equal((short)0, rig.World.HudText.DescriptionSum);
        Assert.Contains(rig.Window.Log, l => l.StartsWith("fill ", StringComparison.Ordinal));
        Assert.Equal("refresh", rig.Window.Log[^1]);
        Assert.True(rig.World.HudText.DescriptionIsDefault);
    }

    [Fact]
    public void AnEmptyDescriptionThatIsAlreadyShownDrawsNothing()
    {
        var rig = new Rig();
        rig.Window.Controls = new GuiControls([new GuiControlRecord("APFM", HudText.DescriptionControl, 20, 30, 150, 8)]);

        rig.World.CommandBar.ClearHelp(rig.Window, HudText.DescriptionControl);

        Assert.Equal(["refresh"], rig.Window.Log);
    }

    // ---- sub_6B91D

    [Fact]
    public void ThePointerEnteringTheBarClearsTheHelpAndSetsTheInputMode()
    {
        var rig = new Rig();

        var answer = rig.World.CommandBar.Hover(GuiMessage.Of(GuiNotifications.NotifyEvent, CommandBarWindow.BarControl, GuiPointerAction.Enter));

        Assert.Equal(0, answer);
        Assert.Equal(["control 2843 ''", "refresh"], rig.Window.Log);
        Assert.Equal(0x177A, rig.World.Engine.Input.CursorResource);
    }

    [Fact]
    public void ThePointerEnteringAnotherControlDoesNothing()
    {
        var rig = new Rig();

        rig.World.CommandBar.Hover(GuiMessage.Of(GuiNotifications.NotifyEvent, CommandBarWindow.FirstButton, GuiPointerAction.Enter));

        Assert.Empty(rig.Window.Log);
    }

    [Theory]
    [InlineData(5, 5, "FIRST1")]
    [InlineData(25, 3, "FIRST3")]
    [InlineData(95, 9, "FIRST10")]
    public void AMovingPointerOverAFirstRowButtonShowsItsText(int x, int y, string text)
    {
        var rig = new Rig();

        Assert.Equal(0, rig.Move(x, y));

        Assert.Contains(rig.Window.Log, l => l.Contains(text, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(55, 15, "SECOND0")]
    [InlineData(105, 12, "SECOND5")]
    [InlineData(119, 19, "SECOND6")]
    public void AMovingPointerOverASecondRowButtonShowsItsText(int x, int y, string text)
    {
        var rig = new Rig();

        Assert.Equal(0, rig.Move(x, y));

        Assert.Contains(rig.Window.Log, l => l.Contains(text, StringComparison.Ordinal));
    }

    [Fact]
    public void WhenSeveralSecondRowButtonsContainThePointerTheLastWins()
    {
        var rig = new Rig();
        // the second row's buttons 2 (x 70..79) and 3 (moved to x 70..79) overlap at y 10..19
        var shifted = rig.Window.Controls.All.Select(c => c.Id == CommandBarWindow.FirstSecondButton + 3 ? c with { Left = 70 } : c);
        rig.Window.Controls = new GuiControls(shifted);

        rig.Move(75, 15);

        Assert.Contains(rig.Window.Log, l => l.Contains("SECOND3", StringComparison.Ordinal));
        Assert.DoesNotContain(rig.Window.Log, l => l.Contains("SECOND2", StringComparison.Ordinal));
    }

    [Fact]
    public void ThePointerOverTheBarButNoButtonClearsTheHelp()
    {
        var rig = new Rig();
        // the buttons are away from the point
        rig.Window.Controls = new GuiControls(rig.Window.Controls.All.Select(c => c.Id == CommandBarWindow.BarControl ? c : c with { Left = 500 }));

        rig.Move(5, 5);

        Assert.Equal(["control 2843 ''", "refresh"], rig.Window.Log);
    }

    [Fact]
    public void ThePointerOutsideTheBarClearsTheHelp()
    {
        var rig = new Rig();

        rig.Move(150, 5);

        Assert.Equal(["control 2843 ''", "refresh"], rig.Window.Log);
    }

    [Fact]
    public void AnotherActionDoesNothing()
    {
        var rig = new Rig();

        Assert.Equal(0, rig.World.CommandBar.Hover(GuiMessage.Of(GuiNotifications.NotifyEvent, CommandBarWindow.BarControl, 0x20)));

        Assert.Empty(rig.Window.Log);
    }

    [Fact]
    public void AControlTheWindowLacksLeavesTheLastRectangleSoTheFirstButtonIsTaken()
    {
        var rig = new Rig();
        rig.Window.Controls = new GuiControls(rig.Window.Controls.All.Where(c => c.Id == CommandBarWindow.BarControl));

        rig.Move(5, 5);

        // the buttons' queries fail and leave the bar's rectangle in the local, which contains the point: the first button is the one found
        Assert.Contains(rig.Window.Log, l => l.Contains("FIRST1", StringComparison.Ordinal));
    }
}
