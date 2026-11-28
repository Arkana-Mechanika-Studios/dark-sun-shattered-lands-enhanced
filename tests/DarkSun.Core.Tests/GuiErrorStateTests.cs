using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The GUI error state (src/DarkSun.Core/Frontend/GuiErrorState.cs): sub_35772 from its C.</summary>
public sealed class GuiErrorStateTests
{
    [Fact]
    public void TakingTheErrorReturnsItAndClearsIt()
    {
        var state = new GuiErrorState { Code = 12, Message = "no such control" };
        state.Take(out var code, out var message);
        Assert.Equal(12, code);
        Assert.Equal("no such control", message);
        Assert.Equal(0, state.Code);
        Assert.Equal(GuiErrorState.DefaultMessage, state.Message);
    }

    [Fact]
    public void TakingTwiceReturnsNothingTheSecondTime()
    {
        var state = new GuiErrorState { Code = 3, Message = "x" };
        state.Take(out _, out _);
        state.Take(out var code, out var message);
        Assert.Equal(0, code);
        Assert.Equal("", message);
    }

    [Fact]
    public void ANewStateHasNoError()
    {
        new GuiErrorState().Take(out var code, out var message);
        Assert.Equal(0, code);
        Assert.Equal("", message);
    }
}
