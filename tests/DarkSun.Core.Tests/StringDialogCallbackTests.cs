using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>
/// The callback of the string dialog's window (sub_857B7, named assembly) over a world and a window that logs what it is asked to do. The expectations are worked out
/// from the assembly, not from a captured case.
/// </summary>
public sealed class StringDialogCallbackTests
{
    private sealed class Window(List<string> log) : IStringDialogWindow
    {
        public bool HasForwardHandler { get; set; } = true;

        public void SetInputMode(int mode) => log.Add($"mode {mode}");

        public void Forward(GuiMessage message) => log.Add($"forward {message.Event} {message.ControlId:X} {message.KeyWord:X}");

        public void RedrawEdit(int control) => log.Add($"edit {control:X}");

        public void RedrawWindow() => log.Add("window");

        public void Refresh(int force) => log.Add($"refresh {force}");
    }

    private static (StringDialogCallback Callback, PartsWorld World, Window Window, List<string> Log) Make()
    {
        var log = new List<string>();
        var window = new Window(log);
        var w = new PartsWorld();
        return (new StringDialogCallback(w.World, window), w, window, log);
    }

    private static readonly string[] Redraws = ["edit 1194", "window", "refresh 1"];

    [Theory]
    [InlineData(0x011B)]
    [InlineData(0x1C0D)]
    [InlineData(0x3920)]
    public void EscapeEnterAndSpaceAcceptTheLineAndDrawNothing(int key)
    {
        // the accept jumps to the routine's own return (link 0BBE), past the redraw tail (differential callbacks-v1)
        var (callback, w, _, log) = Make();
        Assert.Equal(0, callback.Handle(GuiMessage.KeyPressed(key)));
        Assert.True(w.World.StringReady);
        Assert.Empty(log);
    }

    [Fact]
    public void AnotherKeySetsTheModePassesTheKeyOnAndRedraws()
    {
        var (callback, w, _, log) = Make();
        callback.Handle(GuiMessage.KeyPressed(0x1E61));
        Assert.False(w.World.StringReady);
        Assert.Equal(["mode 1", "forward 6 0 1E61", .. Redraws], log);
    }

    [Fact]
    public void WithoutATextWindowHandlerTheKeyIsNotPassedOn()
    {
        var (callback, _, window, log) = Make();
        window.HasForwardHandler = false;
        callback.Handle(GuiMessage.KeyPressed(0x1E61));
        Assert.Equal(["mode 1", .. Redraws], log);
    }

    [Fact]
    public void APressOfTheEditControlAcceptsTheLineAndDrawsNothing()
    {
        var (callback, w, _, log) = Make();
        Assert.Equal(0, callback.Handle(GuiMessage.ControlPressed(StringDialogCallback.EditControl)));
        Assert.True(w.World.StringReady);
        Assert.Empty(log);
    }

    [Fact]
    public void TheControl300CAndNoOtherOnlySetsTheModeAndRedraws()
    {
        var (callback, w, _, log) = Make();
        callback.Handle(GuiMessage.ControlPressed(StringDialogCallback.RedrawControl));
        Assert.False(w.World.StringReady);
        Assert.Equal(["mode 1", .. Redraws], log);
    }

    [Fact]
    public void AnotherControlSetsTheModePassesTheMessageOnAndRedraws()
    {
        var (callback, w, _, log) = Make();
        callback.Handle(GuiMessage.ControlPressed(0x2222));
        Assert.False(w.World.StringReady);
        Assert.Equal(["mode 1", "forward 2 2222 0", .. Redraws], log);
    }

    [Fact]
    public void TheControlZeroIsNotForTheDialogAndDrawsNothing()
    {
        var (callback, _, _, log) = Make();
        Assert.Equal(0, callback.Handle(GuiMessage.ControlPressed(0)));
        Assert.Empty(log);
    }

    [Fact]
    public void AnyOtherEventDoesNothing()
    {
        // any event but 2 and 6 jumps to the routine's own return (differential callbacks-v1)
        var (callback, w, _, log) = Make();
        Assert.Equal(0, callback.Handle(GuiMessage.Of(GuiEvent.Close)));
        Assert.Equal(0, callback.Handle(GuiMessage.Of(GuiEvent.Idle)));
        Assert.False(w.World.StringReady);
        Assert.Empty(log);
    }
}
