using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The button initialiser (src/DarkSun.Core/Frontend/GuiControls.Button.cs): sub_3A1D3 from its assembly.</summary>
public sealed class GuiButtonInitTests
{
    // a font whose glyphs are 6 wide and 8 high (GuiMenuLayoutTests.Rig); icons: "pencil" 16 x 12 (id 9), "odd" 15 x 11 (id 10)
    private static GuiMenuLayoutTests.Rig NewRig()
    {
        var rig = new GuiMenuLayoutTests.Rig();
        rig.Icons["odd"] = (15, 11);
        rig.IconIds[10] = "odd";
        return rig;
    }

    private static (GuiControls Controls, GuiOpenWindow Window, GuiControlRecord Button) Make(GuiControlRecord button)
    {
        var controls = new GuiControls([button]);
        return (controls, new GuiOpenWindow(controls), button);
    }

    private static GuiControlRecord Plain(ushort status = 0, ushort drawFlags = 0, string label = "Hi", uint icon = 0) =>
        new("BUTN", 1, 0, 0, 40, 20, Status: status, DrawFlags: drawFlags, Label: label, IconId: icon);

    private static GuiControlRecord Init(GuiControlRecord button, GuiMenuLayoutTests.Rig? rig = null, GuiErrorState? errors = null, int left = 10, int top = 20)
    {
        var (controls, window, _) = Make(button);
        rig ??= NewRig();
        Assert.Equal(0, controls.InitializeButton(button, window, left, top, rig, rig, errors ?? new GuiErrorState()));
        return controls.Find("BUTN", 1)!;
    }

    [Fact]
    public void TheButtonTakesItsWindowAndPositionAndKeepsItsSize()
    {
        var (controls, window, button) = Make(Plain());
        Assert.Equal(0, controls.InitializeButton(button, window, 10, 20, NewRig(), NewRig(), new GuiErrorState()));
        var placed = controls.Find("BUTN", 1)!;
        Assert.Same(window, placed.Callback);
        Assert.Equal((10, 20, 40, 20), (placed.Left, placed.Top, placed.Width, placed.Height));
    }

    [Theory]
    [InlineData(0, 10, 20)]       // the outer edge
    [InlineData(1, 12, 22)]       // the inner edge
    [InlineData(3, 36, 30)]       // flush with the inner right and bottom edges: 47 - 12 + 1 and 37 - 8 + 1
    [InlineData(2, 21, 25)]       // centred: column 27 less half the text, row 29 less half the font
    public void TheLabelIsPlacedByTheAlignmentBitsOfTheStatusWord(int align, int expectedX, int expectedY)
    {
        var placed = Init(Plain(status: (ushort)((align << 4) | (align << 6))));
        Assert.Equal((expectedX, expectedY), (placed.LabelX, placed.LabelY));
    }

    [Fact]
    public void TheFrameAndTheInsetPanelPullTheInnerEdgesIn()
    {
        Assert.Equal(13, Init(Plain(status: 0x10, drawFlags: GuiControls.FrameFlag)).LabelX);
        Assert.Equal(13, Init(Plain(status: 0x10, drawFlags: GuiControls.InsetFlag)).LabelX);
        Assert.Equal(16, Init(Plain(status: 0x10, drawFlags: GuiControls.FrameFlag | GuiControls.InsetFlag)).LabelX);
    }

    [Theory]
    [InlineData(0, 10, 20)]
    [InlineData(1, 12, 22)]
    [InlineData(3, 32, 26)]       // 47 - 16 + 1 and 37 - 12 + 1
    [InlineData(2, 19, 23)]       // centre 27 less 8 and centre 29 less 6
    public void TheIconIsPlacedByTheOtherAlignmentBits(int align, int expectedX, int expectedY)
    {
        var placed = Init(Plain(status: (ushort)((align << 8) | (align << 10)), label: "", icon: 9));
        Assert.Equal((expectedX, expectedY), (placed.IconX, placed.IconY));
        Assert.Equal("pencil", placed.Icon);
    }

    [Fact]
    public void AnIconOfOddSizeIsCentredOnePixelLeftAndUp()
    {
        var placed = Init(Plain(status: 0xA00, label: "", icon: 10));
        Assert.Equal((19, 23), (placed.IconX, placed.IconY));        // 27 - 7 - 1 and 29 - 5 - 1
    }

    [Fact]
    public void ARoundButtonIsSevenSquarePlusItsLabelAndTheLabelSitsNextToTheMark()
    {
        var placed = Init(Plain(drawFlags: GuiControls.RoundButtonFlag));
        // right = 10 + 6 + two spaces (12) + the text (12) = 40, bottom = 26
        Assert.Equal((31, 7), (placed.Width, placed.Height));
        Assert.Equal((20, 19), (placed.LabelX, placed.LabelY));      // 10 + 6 + min(12, 4) and 20 + 3 - 4
        var empty = Init(Plain(drawFlags: GuiControls.SquareButtonFlag, label: ""));
        Assert.Equal((7, 7), (empty.Width, empty.Height));
    }

    [Fact]
    public void AnOddWidthMovesTheCentreColumnOneLeft()
    {
        var placed = Init(new GuiControlRecord("BUTN", 1, 0, 0, 41, 20, Status: 0x20, Label: "Hi"), left: 10);
        // width 41: right 50, span 40 even: column 10 + 20 - 1 = 29; label 12 wide: 29 - 6
        Assert.Equal(23, placed.LabelX);
    }

    [Fact]
    public void ALabelIsOnlyPlacedWhenItHasText()
    {
        var placed = Init(Plain(status: 0xFF, label: ""));
        Assert.Equal((0, 0), (placed.LabelX, placed.LabelY));
        Assert.Equal((0, 0), (placed.IconX, placed.IconY));
    }

    [Fact]
    public void AnIconThatCannotBeLoadedLeavesTheMessageAndTheNullIcon()
    {
        var (controls, window, button) = Make(Plain(icon: 99));
        var errors = new GuiErrorState();
        Assert.Equal(-1, controls.InitializeButton(button, window, 10, 20, NewRig(), NewRig(), errors));
        Assert.Equal("ICON 99", errors.Message);
        var kept = controls.Find("BUTN", 1)!;
        Assert.Null(kept.Icon);
        Assert.Equal(10, kept.Left);                                  // the placement is kept
    }

    [Fact]
    public void AnIconTheGateRefusesEndsTheInitialisation()
    {
        var rig = NewRig();
        rig.GateAnswer = -1;
        var (controls, window, button) = Make(Plain(icon: 9));
        Assert.Equal(-1, controls.InitializeButton(button, window, 10, 20, rig, rig, new GuiErrorState()));
        Assert.Equal((0, 0), (controls.Find("BUTN", 1)!.IconX, controls.Find("BUTN", 1)!.IconY));
    }

    [Fact]
    public void ABackgroundPictureIsLoadedBeforeTheIcon()
    {
        var rig = NewRig();
        rig.IconIds[20] = "pencil";
        var (controls, window, button) = Make(Plain(icon: 9) with { BitmapId = 20 });
        Assert.Equal(0, controls.InitializeButton(button, window, 10, 20, rig, rig, new GuiErrorState()));
        Assert.Equal(["load BMP #20", "prepare pencil", "load ICON#9", "prepare pencil"], rig.Calls);
    }
}
