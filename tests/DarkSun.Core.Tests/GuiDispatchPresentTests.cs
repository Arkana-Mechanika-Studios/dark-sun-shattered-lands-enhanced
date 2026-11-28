using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The dispatcher wrapper that exchanges the display (src/DarkSun.Core/Frontend/GuiDispatcher.cs): sub_35A17 from its matched C.</summary>
public sealed class GuiDispatchPresentTests
{
    private readonly List<string> _calls = [];
    private readonly GuiWindowList _windows = new();
    private readonly GuiKeyTarget _target = new();

    [Fact]
    public void TheCallbackRunsFirstThenTheDisplayIsExchangedAndTheCallbacksAnswerIsReturned()
    {
        var dispatcher = new GuiDispatcher(_windows, _target);
        dispatcher.SetGlobalHandler(message =>
        {
            _calls.Add($"global:{message[0]}");
            return 7;
        });
        var result = dispatcher.DispatchAndPresent(GuiMessage.Of(6, 0, 0, 0, 0, 0, 0x1C0D), new LoggingDisplay(_calls));
        Assert.Equal(7, result);
        Assert.Equal(["global:3", "present"], _calls);                  // no open window: the global handler gets the message as kind 3
    }

    [Fact]
    public void TheDisplayIsExchangedEvenWhenNothingTakesTheMessage()
    {
        var dispatcher = new GuiDispatcher(_windows, _target);
        Assert.Equal(0, dispatcher.DispatchAndPresent(GuiMessage.Of(2, 5), new LoggingDisplay(_calls)));
        Assert.Equal(["present"], _calls);
        Assert.Equal(-1, dispatcher.DispatchAndPresent(GuiMessage.Of(1), new LoggingDisplay(_calls)));
        Assert.Equal(["present", "present"], _calls);
    }

    [Fact]
    public void AWindowCallbackIsGivenTheMessageAndItsAnswerIsKept()
    {
        var dispatcher = new GuiDispatcher(_windows, _target);
        var window = new GuiOpenWindow(new GuiControls([])) { MessageCallback = message => { _calls.Add($"window:{message[1]}"); return -1; } };
        _windows.Windows.Add(window);
        _target.Window = window;
        Assert.Equal(-1, dispatcher.DispatchAndPresent(GuiMessage.Of(2, 9), new LoggingDisplay(_calls)));
        Assert.Equal(["window:9", "present"], _calls);
    }

    [Fact]
    public void ANullDisplayIsRejected() =>
        Assert.Throws<ArgumentNullException>(() => new GuiDispatcher(_windows, _target).DispatchAndPresent(GuiMessage.Of(3), null!));
}
