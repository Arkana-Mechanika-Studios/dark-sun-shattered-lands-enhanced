using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The GUI dispatcher and its callback slots (src/DarkSun.Core/Frontend/GuiDispatcher.cs): sub_3572A, sub_35742, sub_3575A and sub_35A4A from its assembly.</summary>
public sealed class GuiDispatcherTests
{
    private readonly GuiWindowList _windows = new();
    private readonly GuiKeyTarget _target = new();
    private readonly GuiDispatcher _dispatcher;
    private readonly List<string> _calls = [];

    public GuiDispatcherTests() => _dispatcher = new GuiDispatcher(_windows, _target);

    private GuiOpenWindow OpenWindow(Func<GuiMessage, int>? callback = null)
    {
        var window = new GuiOpenWindow(new GuiControls([])) { MessageCallback = callback };
        _windows.Windows.Add(window);
        return window;
    }

    private Func<GuiMessage, int> Callback(string name, int answer) => message =>
    {
        _calls.Add($"{name}:{message[0]}");
        return answer;
    };

    [Fact]
    public void TheSlotsStartEmpty()
    {
        Assert.Null(_dispatcher.GlobalHandler);
        Assert.Null(_dispatcher.IdleCallback);
        Assert.Null(_dispatcher.SceneCallback);
    }

    [Fact]
    public void TheSettersStoreAndClearEachSlot()
    {
        var handler = Callback("g", 1);
        var idle = Callback("i", 2);
        var scene = new object();
        _dispatcher.SetGlobalHandler(handler);
        _dispatcher.SetIdleCallback(idle);
        _dispatcher.SetSceneCallback(scene);
        Assert.Same(handler, _dispatcher.GlobalHandler);
        Assert.Same(idle, _dispatcher.IdleCallback);
        Assert.Same(scene, _dispatcher.SceneCallback);
        _dispatcher.SetGlobalHandler(null);
        _dispatcher.SetIdleCallback(null);
        _dispatcher.SetSceneCallback(null);
        Assert.Null(_dispatcher.GlobalHandler);
        Assert.Null(_dispatcher.IdleCallback);
        Assert.Null(_dispatcher.SceneCallback);
    }

    [Fact]
    public void KindThreeGoesToTheIdleCallbackAndAnswersItsResult()
    {
        _dispatcher.SetIdleCallback(Callback("idle", 9));
        _dispatcher.SetGlobalHandler(Callback("global", 4));
        Assert.Equal(9, _dispatcher.Dispatch(GuiMessage.Of(3)));
        Assert.Equal(["idle:3"], _calls);
    }

    [Fact]
    public void KindThreeAnswersAZeroIdleResultAsZero()
    {
        _dispatcher.SetIdleCallback(Callback("idle", 0));
        Assert.Equal(0, _dispatcher.Dispatch(GuiMessage.Of(3)));
        Assert.Equal(["idle:3"], _calls);
    }

    [Fact]
    public void KindThreeWithNoIdleCallbackAnswersZero()
    {
        _dispatcher.SetGlobalHandler(Callback("global", 4));
        Assert.Equal(0, _dispatcher.Dispatch(GuiMessage.Of(3)));
        Assert.Empty(_calls);
    }

    [Fact]
    public void KindOneAnswersMinusOneAndCallsNothing()
    {
        var window = OpenWindow(Callback("window", 7));
        _target.Window = window;
        _dispatcher.SetGlobalHandler(Callback("global", 4));
        _dispatcher.SetIdleCallback(Callback("idle", 4));
        Assert.Equal(-1, _dispatcher.Dispatch(GuiMessage.CloseRequest()));
        Assert.Empty(_calls);
        Assert.Same(window, _target.Window);
    }

    [Fact]
    public void WithNoOpenWindowTheGlobalHandlerGetsTheMessageAsKindThree()
    {
        _dispatcher.SetGlobalHandler(Callback("global", 6));
        Assert.Equal(6, _dispatcher.Dispatch(GuiMessage.KeyPressed(0x1C0D)));
        Assert.Equal(["global:3"], _calls);
    }

    [Fact]
    public void WithNoOpenWindowAndNoGlobalHandlerTheAnswerIsZero()
    {
        Assert.Equal(0, _dispatcher.Dispatch(GuiMessage.KeyPressed(0x1C0D)));
    }

    [Fact]
    public void TheKeyTargetWindowTakesTheMessageWithAllItsWords()
    {
        GuiMessage? seen = null;
        var window = OpenWindow(message =>
        {
            seen = message;
            return 5;
        });
        _target.Window = window;
        _dispatcher.SetGlobalHandler(Callback("global", 4));
        var message = GuiMessage.ControlPressed(2099, 159, 99);
        Assert.Equal(5, _dispatcher.Dispatch(message));
        Assert.Equal(message, seen);
        Assert.Empty(_calls);
        Assert.Same(window, _target.Window);
    }

    [Fact]
    public void AWindowCallbackThatAnswersZeroEndsTheDispatchWithoutTheGlobalHandler()
    {
        var window = OpenWindow(Callback("window", 0));
        _target.Window = window;
        _dispatcher.SetGlobalHandler(Callback("global", 4));
        Assert.Equal(0, _dispatcher.Dispatch(GuiMessage.KeyPressed(65)));
        Assert.Equal(["window:6"], _calls);
        Assert.Same(window, _target.Window);
    }

    [Fact]
    public void AWindowWithoutACallbackIsClearedAndTheGlobalHandlerGetsTheMessageUnchanged()
    {
        var window = OpenWindow();
        _target.Window = window;
        _dispatcher.SetGlobalHandler(Callback("global", 4));
        Assert.Equal(4, _dispatcher.Dispatch(GuiMessage.KeyPressed(65)));
        Assert.Equal(["global:6"], _calls);
        Assert.Null(_target.Window);
    }

    [Fact]
    public void WithOpenWindowsButNoTargetTheGlobalHandlerGetsTheMessageUnchanged()
    {
        OpenWindow(Callback("window", 7));
        _dispatcher.SetGlobalHandler(Callback("global", 4));
        Assert.Equal(4, _dispatcher.Dispatch(GuiMessage.KeyPressed(65)));
        Assert.Equal(["global:6"], _calls);
    }

    [Fact]
    public void WithOpenWindowsButNoTargetAndNoGlobalHandlerTheAnswerIsZero()
    {
        OpenWindow(Callback("window", 7));
        Assert.Equal(0, _dispatcher.Dispatch(GuiMessage.KeyPressed(65)));
        Assert.Empty(_calls);
    }

    [Fact]
    public void TheCallbackGetsACopyOfTheMessage()
    {
        _dispatcher.SetGlobalHandler(message => message.WithWord(1, 99)[1]);
        var original = GuiMessage.KeyPressed(65);
        Assert.Equal(99, _dispatcher.Dispatch(original));
        Assert.Equal(0, original[1]);
    }
}
