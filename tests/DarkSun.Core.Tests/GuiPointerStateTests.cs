using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The pointer selection of the focus control (src/DarkSun.Core/Frontend/GuiPointerState.cs): sub_39340 from its C.</summary>
public sealed class GuiPointerStateTests
{
    // an AFPM control whose inner rectangle is (10, 20)-(30, 40)
    private static GuiControlRecord Control(string tag = GuiControlTag.Apfm, bool handlers = false, int hoverId = 77) =>
        new(tag, 3, 0, 0, 50, 50, Inner: new GuiRectangle(10, 20, 30, 40), HoverId: hoverId, HasHandlerPair: handlers);

    [Fact]
    public void APointerInsideTheRectangleSetsTheHoverId()
    {
        var state = new GuiPointerState();
        state.SelectFocus(Control(), 15, 25);
        Assert.Equal(77, state.HoverId);
        Assert.Equal(GuiPointerState.Idle, state.PressState);
        Assert.Null(state.Remembered);
    }

    [Theory]
    [InlineData(10, 20)]
    [InlineData(30, 40)]
    [InlineData(10, 40)]
    [InlineData(30, 20)]
    public void TheEdgesAreInside(int x, int y)
    {
        var state = new GuiPointerState();
        state.SelectFocus(Control(), x, y);
        Assert.Equal(77, state.HoverId);
    }

    [Theory]
    [InlineData(9, 25)]
    [InlineData(31, 25)]
    [InlineData(15, 19)]
    [InlineData(15, 41)]
    public void APointerOutsideClearsTheHoverIdAndThePressState(int x, int y)
    {
        var remembered = Control();
        var state = new GuiPointerState { HoverId = 5, PressState = 3, Remembered = remembered };
        state.SelectFocus(Control(), x, y);
        Assert.Equal(0, state.HoverId);
        Assert.Equal(GuiPointerState.Idle, state.PressState);
        Assert.Same(remembered, state.Remembered);
    }

    [Fact]
    public void ABothHandlersControlGetsState2AndIsRemembered()
    {
        var state = new GuiPointerState();
        var control = Control(handlers: true);
        state.SelectFocus(control, 20, 30);
        Assert.Equal(GuiPointerState.HasHandlers, state.PressState);
        Assert.Same(control, state.Remembered);
    }

    [Fact]
    public void TheRememberedControlWithTheRepeatWordGetsState3()
    {
        var control = Control(handlers: true);
        var state = new GuiPointerState { RepeatWord = 1, Remembered = control };
        state.SelectFocus(control, 20, 30);
        Assert.Equal(GuiPointerState.Repeat, state.PressState);
        Assert.Same(control, state.Remembered);
    }

    [Fact]
    public void TheRepeatStateNeedsNoHandlers()
    {
        var control = Control(handlers: false);
        var state = new GuiPointerState { RepeatWord = 1, Remembered = control };
        state.SelectFocus(control, 20, 30);
        Assert.Equal(GuiPointerState.Repeat, state.PressState);
    }

    [Fact]
    public void WithoutTheRepeatWordTheRememberedControlIsNotRepeated()
    {
        var control = Control(handlers: true);
        var state = new GuiPointerState { RepeatWord = 0, Remembered = control };
        state.SelectFocus(control, 20, 30);
        Assert.Equal(GuiPointerState.HasHandlers, state.PressState);
    }

    [Fact]
    public void ADifferentRememberedControlIsNotRepeated()
    {
        var other = Control(handlers: true);
        var control = Control(handlers: true);
        var state = new GuiPointerState { RepeatWord = 1, Remembered = other };
        state.SelectFocus(control, 20, 30);
        Assert.Equal(GuiPointerState.HasHandlers, state.PressState);
        Assert.Same(control, state.Remembered);
    }

    [Fact]
    public void AControlWithoutBothHandlersKeepsTheRememberedControl()
    {
        var other = Control();
        var state = new GuiPointerState { PressState = 2, Remembered = other };
        state.SelectFocus(Control(handlers: false), 20, 30);
        Assert.Equal(GuiPointerState.Idle, state.PressState);
        Assert.Equal(77, state.HoverId);
        Assert.Same(other, state.Remembered);
    }

    [Fact]
    public void ANonAfpmControlOrNoControlIsNeverHit()
    {
        var state = new GuiPointerState { HoverId = 9, PressState = 2 };
        state.SelectFocus(Control("BUTN"), 20, 30);
        Assert.Equal(0, state.HoverId);
        Assert.Equal(GuiPointerState.Idle, state.PressState);
        state.HoverId = 9;
        state.PressState = 2;
        state.SelectFocus(null, 20, 30);
        Assert.Equal(0, state.HoverId);
        Assert.Equal(GuiPointerState.Idle, state.PressState);
    }

    [Fact]
    public void TheCoordinatesAreSigned16BitWords()
    {
        var state = new GuiPointerState();
        // 65536 + 15 wraps to 15 and 65536 + 25 to 25: inside
        state.SelectFocus(Control(), 65536 + 15, 65536 + 25);
        Assert.Equal(77, state.HoverId);
        // 0xFFF0 is -16 as a signed word: left of the rectangle
        state.SelectFocus(Control(), 0xFFF0, 25);
        Assert.Equal(0, state.HoverId);
    }
}
