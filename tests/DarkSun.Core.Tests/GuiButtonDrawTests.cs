using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The button draw routine (src/DarkSun.Core/Frontend/GuiControls.Button.cs): sub_3A5F6 from its assembly.</summary>
public sealed class GuiButtonDrawTests
{
    private static GuiRectangle R(int left, int top, int right, int bottom) => new(left, top, right, bottom);

    // a button in a window at (10, 20) in state 8 whose clip is the screen; the label is at (30, 40), the icon at (5, 6); the colours are 100 + slot
    private static (GuiControls Controls, GuiControlRecord Button, DrawRig Rig, GuiOpenWindow Window) Make(ushort status = 0, ushort flags = 0, ushort drawFlags = 0, string label = "Hi", uint icon = 0, ushort state = 8)
    {
        var rig = new DrawRig();
        var button = new GuiControlRecord("BUTN", 1, 0, 0, 40, 20, Flags: flags, Status: status, DrawFlags: drawFlags, Label: label, IconId: icon, Icon: icon == 0 ? null : "pencil",
            LabelX: 30, LabelY: 40, IconX: 5, IconY: 6);
        var controls = new GuiControls([button]);
        var window = new GuiOpenWindow(controls) { X = 10, Y = 20, Flags = state };
        window.Clip.SetToRectangle(R(0, 0, 319, 199));
        button = controls.Update(button, b => b with { Callback = window });
        return (controls, button, rig, window);
    }

    [Fact]
    public void AWindowBelowTheShownStateDrawsNothing()
    {
        var (controls, button, rig, _) = Make(state: 7);
        Assert.Equal(0, controls.DrawButton(button, 0, null, rig.Services));
        Assert.Empty(rig.Log);
    }

    [Fact]
    public void ALabelIsDrawnInTheNormalInkBetweenTheSavedContextAndItsRestore()
    {
        var (controls, button, rig, _) = Make();
        Assert.Equal(0, controls.DrawButton(button, 0, null, rig.Services));
        Assert.Equal(["save", "load-clip", "origin 10,20", "text 30,40 ink 253=105 \"Hi\"", "restore"], rig.Log);
        Assert.Equal([R(0, 0, 319, 199)], rig.Context.LoadedClips[0]);
    }

    [Fact]
    public void AButtonWithoutALabelOrIconDrawsOnlyTheContext()
    {
        var (controls, button, rig, _) = Make(label: "");
        controls.DrawButton(button, 0, null, rig.Services);
        Assert.Equal(["save", "load-clip", "origin 10,20", "restore"], rig.Log);
    }

    [Fact]
    public void ThePressedModeUsesTheSelectedInkAndFrameOne()
    {
        var (controls, button, rig, _) = Make(icon: 9);
        controls.DrawButton(button, 1, null, rig.Services);
        Assert.Contains("bitmap 5,6 mode 0 pencil frame 1", rig.Log);
        Assert.Contains("text 30,40 ink 253=104 \"Hi\"", rig.Log);
    }

    [Fact]
    public void TheInsetFlagMakesTheNormalInkSlotZeroAndTheAlternateColoursFlagSlotSix()
    {
        var (inset, insetButton, insetRig, _) = Make(drawFlags: GuiControls.InsetFlag);
        inset.DrawButton(insetButton, 0, null, insetRig.Services);
        Assert.Contains("text 30,40 ink 253=100 \"Hi\"", insetRig.Log);
        var (alternate, alternateButton, alternateRig, _) = Make(flags: GuiControls.AltColorsFlag);
        alternate.DrawButton(alternateButton, 0, null, alternateRig.Services);
        Assert.Contains("text 30,40 ink 253=106 \"Hi\"", alternateRig.Log);
        var (both, bothButton, bothRig, _) = Make(drawFlags: GuiControls.InsetFlag, flags: GuiControls.AltColorsFlag);
        both.DrawButton(bothButton, 0, null, bothRig.Services);
        Assert.Contains("text 30,40 ink 253=100 \"Hi\"", bothRig.Log);
    }

    [Fact]
    public void StatusBitTwoSelectsFrameTwoAndTheDisabledInkAndIgnoresStatusBitZero()
    {
        var (controls, button, rig, _) = Make(status: GuiControls.InertStatus | 1, icon: 9);
        controls.DrawButton(button, 0, null, rig.Services);
        Assert.Contains("bitmap 5,6 mode 0 pencil frame 2", rig.Log);
        Assert.Contains("text 30,40 ink 253=106 \"Hi\"", rig.Log);
        var (alt, altButton, altRig, _) = Make(status: GuiControls.InertStatus, flags: GuiControls.AltColorsFlag);
        alt.DrawButton(altButton, 0, null, altRig.Services);
        Assert.Contains("text 30,40 ink 253=100 \"Hi\"", altRig.Log);
    }

    [Fact]
    public void StatusBitZeroSelectsFrameThreeAndTheLastInk()
    {
        var (controls, button, rig, _) = Make(status: 1, icon: 9);
        controls.DrawButton(button, 1, null, rig.Services);
        Assert.Contains("bitmap 5,6 mode 0 pencil frame 3", rig.Log);
        Assert.Contains("text 30,40 ink 253=109 \"Hi\"", rig.Log);
    }

    [Fact]
    public void AFrameNumberAboveTheFrameCountIsCutToZeroButOneEqualToItIsAccepted()
    {
        var (controls, button, rig, _) = Make(status: 1, icon: 9);
        rig.Recorder.Frames = 3;
        controls.DrawButton(button, 0, null, rig.Services);
        Assert.Contains("bitmap 5,6 mode 0 pencil frame 3", rig.Log);
        rig.Log.Clear();
        rig.Recorder.Frames = 2;
        controls.DrawButton(button, 0, null, rig.Services);
        Assert.Contains("bitmap 5,6 mode 0 pencil frame 0", rig.Log);
    }

    [Fact]
    public void AnyOtherModeIsDrawnLikeTheNormalModeWhereTheOriginalLeavesTheLookUnset()
    {
        var (controls, button, rig, _) = Make(icon: 9);
        controls.DrawButton(button, 3, null, rig.Services);
        Assert.Contains("bitmap 5,6 mode 0 pencil frame 0", rig.Log);
        Assert.Contains("text 30,40 ink 253=105 \"Hi\"", rig.Log);
    }

    [Fact]
    public void ARoundButtonIsDrawnThroughTheFrameRoutineFirst()
    {
        var (controls, button, rig, _) = Make(drawFlags: GuiControls.RoundButtonFlag, label: "");
        controls.DrawButton(button, 0, null, rig.Services);
        Assert.Contains(rig.Log, c => c.StartsWith("line", StringComparison.Ordinal));
        Assert.Equal("save", rig.Log[0]);
        Assert.DoesNotContain("cursor-erase-agree", rig.Log);
    }

    [Fact]
    public void TheHoverModeHidesTheCursorAroundTheFrameTheIconAndTheLabel()
    {
        var (controls, button, rig, _) = Make(icon: 9);
        controls.DrawButton(button, 2, button, rig.Services);
        Assert.Equal(
        [
            "save", "load-clip", "origin 10,20",
            "cursor-erase-agree", "cursor-draw-agree",
            "cursor-erase-agree", "bitmap 5,6 mode 0 pencil frame 1", "cursor-draw-agree",
            "cursor-erase-agree", "text 30,40 ink 253=104 \"Hi\"", "cursor-draw-agree",
            "restore",
        ], rig.Log);
    }

    [Fact]
    public void TheHoverModeIsTheNormalLookWhenAnotherControlIsUnderTheMouse()
    {
        var (controls, button, rig, _) = Make();
        controls.DrawButton(button, 2, new GuiControlRecord("BUTN", 2, 0, 0, 1, 1), rig.Services);
        Assert.Contains("text 30,40 ink 253=105 \"Hi\"", rig.Log);
        rig.Log.Clear();
        controls.DrawButton(button, 2, null, rig.Services);
        Assert.Contains("text 30,40 ink 253=105 \"Hi\"", rig.Log);
    }

    [Fact]
    public void AButtonWithoutAWindowCannotBeDrawn()
    {
        var button = new GuiControlRecord("BUTN", 1, 0, 0, 4, 4);
        var controls = new GuiControls([button]);
        Assert.Throws<InvalidOperationException>(() => controls.DrawButton(button, 0, null, new DrawRig().Services));
    }
}
