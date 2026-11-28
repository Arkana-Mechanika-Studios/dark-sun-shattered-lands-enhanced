using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The button label and icon setters (src/DarkSun.Core/Frontend/GuiOpenWindow.Buttons.cs): sub_3A9CA and sub_3AB5C from their assembly.</summary>
public sealed class GuiButtonSetterTests
{
    private static GuiRectangle R(int left, int top, int right, int bottom) => new(left, top, right, bottom);

    // a button with a 6-character label in a window at (10, 20) whose clip is the screen
    private static (GuiOpenWindow Window, GuiControlRecord Button, DrawRig Rig) Make(ushort windowFlags = 8, string label = "Cancel")
    {
        var rig = new DrawRig();
        var button = new GuiControlRecord("BUTN", 3, 0, 0, 40, 20, Label: label, LabelX: 30, LabelY: 40);
        var controls = new GuiControls([button]);
        var window = new GuiOpenWindow(controls) { X = 10, Y = 20, Flags = windowFlags };
        window.Clip.SetToRectangle(R(0, 0, 319, 199));
        button = controls.Update(button, b => b with { Callback = window });
        return (window, button, rig);
    }

    [Fact]
    public void TheNewTextIsCopiedOverTheOldLabelAndTheButtonIsDrawnInTheHoverMode()
    {
        var (window, _, rig) = Make();
        Assert.Equal(0, window.SetButtonLabel(3, "Accept", rig.Services, null, new GuiErrorState()));
        Assert.Equal("Accept", window.Controls.Button(3)!.Label);
        // the outer save and clip, the button's own draw (save, clip, origin, cursor around the frame in the hover mode, the label), the outer restore
        Assert.Equal(
        [
            "save", "load-clip", "origin 10,20",
            "save", "load-clip", "origin 10,20", "cursor-erase-agree",
        ], rig.Log[..7]);
        Assert.Contains("text 30,40 ink 253=105 \"Accept\"", rig.Log);
        Assert.Equal("restore", rig.Log[^1]);
    }

    [Fact]
    public void ALongerTextIsCutToTheOldLength()
    {
        var (window, _, rig) = Make();
        window.SetButtonLabel(3, "Accept it", rig.Services, null, new GuiErrorState());
        Assert.Equal("Accept", window.Controls.Button(3)!.Label);
    }

    [Fact]
    public void AShorterTextKeepsTheLengthOfTheLabelWithTheEndOfTheStringBehindIt()
    {
        var (window, _, rig) = Make();
        window.SetButtonLabel(3, "OK", rig.Services, null, new GuiErrorState());
        Assert.Equal("OK\0\0\0\0", window.Controls.Button(3)!.Label);
        window.SetButtonLabel(3, "Longer", rig.Services, null, new GuiErrorState());
        Assert.Equal("Longer", window.Controls.Button(3)!.Label);      // the label can grow back to its first length
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(7, false)]
    [InlineData(8, true)]
    [InlineData(0x10, true)]
    [InlineData(0x18, true)]
    public void TheButtonIsDrawnOnlyWhenTheWindowStateHoldsEightOrSixteen(int flags, bool drawn)
    {
        var (window, _, rig) = Make((ushort)flags);
        Assert.Equal(0, window.SetButtonLabel(3, "Accept", rig.Services, null, new GuiErrorState()));
        Assert.Equal(drawn, rig.Log.Contains("cursor-erase-agree"));
        Assert.Equal("Accept", window.Controls.Button(3)!.Label);
        Assert.Equal("restore", rig.Log[^1]);
    }

    [Fact]
    public void AMissingButtonIsReportedAndTheContextIsLeftSet()
    {
        var (window, _, rig) = Make();
        var errors = new GuiErrorState();
        Assert.Equal(-1, window.SetButtonLabel(9, "x", rig.Services, null, errors));
        Assert.Equal(GuiErrorState.MissingControlCode, errors.Code);
        Assert.Equal("BUTN 9", errors.Message);
        Assert.Equal(["save", "load-clip", "origin 10,20"], rig.Log);
    }

    [Fact]
    public void AnIconIsLoadedGatedStoredWithItsIdAndDrawn()
    {
        var (window, _, rig) = Make();
        var resources = new GuiMenuLayoutTests.Rig();
        Assert.Equal(0, window.SetButtonIcon(3, 9, resources, rig.Services, null, new GuiErrorState()));
        var button = window.Controls.Button(3)!;
        Assert.Equal(("pencil", 9u), (button.Icon, button.IconId));
        Assert.Equal(["load ICON#9", "prepare pencil"], resources.Calls);
        Assert.Contains("bitmap 0,0 mode 0 pencil frame 0", rig.Log.Concat(rig.Recorder.Calls));
        Assert.Equal((0, 0), (button.IconX, button.IconY));            // the icon is not placed again: it is drawn where the record keeps the old one
    }

    [Fact]
    public void TheIconIdZeroDoesNothingAndAMissingButtonIsStillReported()
    {
        var (window, _, rig) = Make();
        var resources = new GuiMenuLayoutTests.Rig();
        Assert.Equal(0, window.SetButtonIcon(3, 0, resources, rig.Services, null, new GuiErrorState()));
        Assert.Equal(0, window.SetButtonIcon(3, 0x10000, resources, rig.Services, null, new GuiErrorState()));
        Assert.Empty(resources.Calls);
        Assert.Empty(rig.Log);
        var errors = new GuiErrorState();
        Assert.Equal(-1, window.SetButtonIcon(8, 0, resources, rig.Services, null, errors));
        Assert.Equal("BUTN 8", errors.Message);
    }

    [Fact]
    public void AnIconThatDoesNotLoadLeavesTheMessageButNoErrorCode()
    {
        var (window, _, rig) = Make();
        var errors = new GuiErrorState();
        Assert.Equal(-1, window.SetButtonIcon(3, 77, new GuiMenuLayoutTests.Rig(), rig.Services, null, errors));
        Assert.Equal("ICON 77", errors.Message);
        Assert.Equal(0, errors.Code);
        Assert.Equal(0u, window.Controls.Button(3)!.IconId);
    }

    [Fact]
    public void AnIconTheGateRefusesIsNotStored()
    {
        var (window, _, rig) = Make();
        var resources = new GuiMenuLayoutTests.Rig { GateAnswer = -1 };
        Assert.Equal(-1, window.SetButtonIcon(3, 9, resources, rig.Services, null, new GuiErrorState()));
        Assert.Equal(0u, window.Controls.Button(3)!.IconId);
        Assert.Empty(rig.Log);
    }

    [Fact]
    public void AnIconInAWindowBelowTheShownStateIsStoredButNotDrawn()
    {
        var (window, _, rig) = Make(windowFlags: 2);
        Assert.Equal(0, window.SetButtonIcon(3, 9, new GuiMenuLayoutTests.Rig(), rig.Services, null, new GuiErrorState()));
        Assert.Equal(9u, window.Controls.Button(3)!.IconId);
        Assert.Empty(rig.Log);
    }
}
