using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The three window callback setters (src/DarkSun.Core/Frontend/GuiWindowCallbacks.cs): sub_36BA7, sub_36BD7 and sub_36C07.</summary>
public sealed class GuiWindowCallbackTests
{
    private static GuiOpenWindow Window() => new(new GuiControls([]));

    [Fact]
    public void TheMessageCallbackIsStoredInItsOwnSlot()
    {
        var window = Window();
        Func<GuiMessage, int> callback = _ => 5;
        Assert.Equal(0, GuiWindowCallbacks.SetMessageCallback(window, callback));
        Assert.Same(callback, window.MessageCallback);
        Assert.Null(window.AfterControlsCallback);
        Assert.Null(window.BeforeControlsCallback);
    }

    [Fact]
    public void TheAfterControlsCallbackIsStoredInItsOwnSlot()
    {
        var window = Window();
        Func<GuiOpenWindow, int> callback = _ => 5;
        Assert.Equal(0, GuiWindowCallbacks.SetAfterControlsCallback(window, callback));
        Assert.Same(callback, window.AfterControlsCallback);
        Assert.Null(window.MessageCallback);
        Assert.Null(window.BeforeControlsCallback);
    }

    [Fact]
    public void TheBeforeControlsCallbackIsStoredInItsOwnSlot()
    {
        var window = Window();
        Func<GuiOpenWindow, int> callback = _ => 5;
        Assert.Equal(0, GuiWindowCallbacks.SetBeforeControlsCallback(window, callback));
        Assert.Same(callback, window.BeforeControlsCallback);
        Assert.Null(window.MessageCallback);
        Assert.Null(window.AfterControlsCallback);
    }

    [Fact]
    public void NullRemovesACallback()
    {
        var window = Window();
        GuiWindowCallbacks.SetMessageCallback(window, _ => 1);
        GuiWindowCallbacks.SetAfterControlsCallback(window, _ => 1);
        GuiWindowCallbacks.SetBeforeControlsCallback(window, _ => 1);
        Assert.Equal(0, GuiWindowCallbacks.SetMessageCallback(window, null));
        Assert.Equal(0, GuiWindowCallbacks.SetAfterControlsCallback(window, null));
        Assert.Equal(0, GuiWindowCallbacks.SetBeforeControlsCallback(window, null));
        Assert.Null(window.MessageCallback);
        Assert.Null(window.AfterControlsCallback);
        Assert.Null(window.BeforeControlsCallback);
    }

    [Fact]
    public void ANullWindowChangesNothingAndAnswersZero()
    {
        Assert.Equal(0, GuiWindowCallbacks.SetMessageCallback(null, _ => 1));
        Assert.Equal(0, GuiWindowCallbacks.SetAfterControlsCallback(null, _ => 1));
        Assert.Equal(0, GuiWindowCallbacks.SetBeforeControlsCallback(null, _ => 1));
    }
}
