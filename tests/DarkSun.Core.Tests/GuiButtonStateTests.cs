using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The button state getter (src/DarkSun.Core/Frontend/GuiControls.State.cs): sub_3AAE6 from its C.</summary>
public sealed class GuiButtonStateTests
{
    private static GuiControlRecord Button(int id, ushort flags = 0) => new("BUTN", id, 0, 0, 10, 10, Flags: flags);

    [Fact]
    public void AButtonWithFlag8000SetReportsState2()
    {
        var controls = new GuiControls([Button(5, 0x8000)]);
        var state = 99;
        Assert.Equal(0, controls.GetButtonState(5, ref state, new GuiErrorState()));
        Assert.Equal(2, state);
    }

    [Fact]
    public void AButtonWithFlag8000ClearReportsState3()
    {
        var controls = new GuiControls([Button(5, 0x4001)]);
        var state = 99;
        Assert.Equal(0, controls.GetButtonState(5, ref state, new GuiErrorState()));
        Assert.Equal(3, state);
    }

    [Fact]
    public void OnlyFlag8000DecidesTheState()
    {
        var controls = new GuiControls([Button(1, 0x7FFF), Button(2, 0xFFFF)]);
        var state = 0;
        controls.GetButtonState(1, ref state, new GuiErrorState());
        Assert.Equal(3, state);
        controls.GetButtonState(2, ref state, new GuiErrorState());
        Assert.Equal(2, state);
    }

    [Fact]
    public void ItReadsBackWhatSetStateWrote()
    {
        var controls = new GuiControls([Button(7)]);
        var state = 0;
        controls.SetState(7, 2);
        controls.GetButtonState(7, ref state, new GuiErrorState());
        Assert.Equal(2, state);
        controls.SetState(7, 3);
        controls.GetButtonState(7, ref state, new GuiErrorState());
        Assert.Equal(3, state);
        controls.SetState(7, 0);
        controls.GetButtonState(7, ref state, new GuiErrorState());
        Assert.Equal(3, state);
    }

    [Fact]
    public void AMissingButtonAnswersMinusOneLeavesTheStateAndReportsTheError()
    {
        var controls = new GuiControls([Button(5), new GuiControlRecord("EBOX", 6, 0, 0, 1, 1, Flags: 0x8000)]);
        var errors = new GuiErrorState();
        var state = 42;
        Assert.Equal(-1, controls.GetButtonState(6, ref state, errors));
        Assert.Equal(42, state);
        errors.Take(out var code, out var message);
        Assert.Equal(0x10, code);
        Assert.Equal("BUTN 6", message);
    }

    [Fact]
    public void TheMissingIdIsPrintedAsAnUnsignedWord()
    {
        var errors = new GuiErrorState();
        var state = 0;
        new GuiControls([]).GetButtonState(-1, ref state, errors);
        Assert.Equal("BUTN 65535", errors.Message);
    }

    [Fact]
    public void ASuccessLeavesTheErrorStateAlone()
    {
        var errors = new GuiErrorState { Code = 3, Message = "earlier" };
        var state = 0;
        new GuiControls([Button(1)]).GetButtonState(1, ref state, errors);
        Assert.Equal(3, errors.Code);
        Assert.Equal("earlier", errors.Message);
    }
}
