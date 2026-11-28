using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The window opener (sub_6BCD2) and the window placement (sub_6BC5D), matched C. No original case captured them; the expectations are worked out from the code.</summary>
public sealed class WindowOpenerTests
{
    private sealed class Images : ICursorImages<string>
    {
        public List<string> Log { get; } = [];

        public long? Size(bool icon, int resource) => null;

        public string? Read(bool icon, int resource)
        {
            Log.Add($"read {(icon ? "ICON" : "BMP")} {resource:X}");
            return "wait";
        }
    }

    private sealed class Templates : IWindowTemplates
    {
        public Dictionary<int, GuiOpenWindow> Windows { get; } = [];

        public List<int> Asked { get; } = [];

        public GuiOpenWindow? Read(int id)
        {
            Asked.Add(id);
            return Windows.GetValueOrDefault(id);
        }
    }

    private sealed class Loader : IGuiWindowResources
    {
        public object? Read(string tag, uint id) => null;
    }

    private sealed class Painter : IGuiControlPainter
    {
        public bool Initialize(GuiControlRecord control) => false;

        public bool Draw(GuiControlRecord control, int mode) => false;
    }

    private sealed class Rig
    {
        public Rig()
        {
            Manager = new ManagerRig();
            var metrics = new GuiMenuLayoutTests.Rig();
            var dispatcher = new GuiDispatcher(Manager.Windows, Manager.KeyTarget);
            var services = new GuiWindowBuildServices(new Loader(), metrics, metrics, new Painter(), Manager.Errors, dispatcher, 319, 199);
            var cursorRig = new CursorRig();
            var (cursor, _) = cursorRig.Cursor();
            Cursor = cursor;
            Selector = new CursorSelector<string>(cursor, Images);
            Opener = new WindowOpener<string>(Selector, Templates, Manager.Windows, services, Manager.Manager, Manager.Errors, message => Fatal.Add(message));
        }

        public ManagerRig Manager { get; }

        public GuiCursor<string> Cursor { get; }

        public CursorSelector<string> Selector { get; }

        public Images Images { get; } = new();

        public Templates Templates { get; } = new();

        public List<int> Fatal { get; } = [];

        public WindowOpener<string> Opener { get; }

        public GuiOpenWindow Window(int width = 100, int height = 50)
        {
            var window = new GuiOpenWindow(new GuiControls([])) { Flags = 0x13, Body = new GuiControlRecord("WIND", 1, 0, 0, width, height) };
            window.Clip.SetToRectangle(new GuiRectangle(0, 0, 319, 199));
            return window;
        }
    }

    [Fact]
    public void AWindowIsBuiltAtThePositionGivenItsCallbackAndShown()
    {
        var rig = new Rig();
        var window = rig.Window();
        rig.Templates.Windows[0x2CEC] = window;
        Func<GuiMessage, int> callback = _ => 5;

        var opened = rig.Opener.Open(0x2CEC, 10, 20, callback);

        Assert.Same(window, opened);
        Assert.Equal([0x2CEC], rig.Templates.Asked);
        Assert.Equal((10, 20), (window.X, window.Y));
        Assert.Same(callback, window.MessageCallback);
        Assert.Same(window, rig.Manager.Windows.Active);
        Assert.Equal(8, window.Flags & 0x1F);                      // shown: the state 8
        Assert.Empty(rig.Fatal);
    }

    [Fact]
    public void TheWaitCursorIsChosenFirstAndOnlyReadOnce()
    {
        var rig = new Rig();
        rig.Templates.Windows[1] = rig.Window();

        rig.Opener.Open(1, 0, 0, null);
        rig.Templates.Windows[2] = rig.Window();
        rig.Opener.Open(2, 0, 0, null);

        Assert.Equal(["read ICON 177A"], rig.Images.Log);
        Assert.Equal("wait", rig.Cursor.Bitmap);
    }

    [Fact]
    public void AMissingTemplateIsTheFatalExitAndNothingIsBuilt()
    {
        var rig = new Rig();

        Assert.Null(rig.Opener.Open(0x1234, 10, 20, null));

        Assert.Equal([WindowOpener<string>.OpenFailedMessage], rig.Fatal);
        Assert.Empty(rig.Manager.Windows.Windows);
    }

    [Fact]
    public void AWindowThatDoesNotFitIsTheFatalExitAndTheGuiErrorIsTaken()
    {
        var rig = new Rig();
        var window = rig.Window(width: 200);
        rig.Templates.Windows[1] = window;

        Assert.Null(rig.Opener.Open(1, 200, 0, null));

        Assert.Equal([WindowOpener<string>.OpenFailedMessage], rig.Fatal);
        Assert.Equal(0, rig.Manager.Errors.Code);                       // the build set 0x1A and the placement took it
        Assert.Null(window.MessageCallback);
    }

    [Fact]
    public void ThePlacementOfNoWindowAnswersMinusOneAndDoesNotTouchTheError()
    {
        var rig = new Rig();
        rig.Manager.Errors.Code = 9;

        Assert.Equal(-1, rig.Opener.Place(null, 0, 0));

        Assert.Equal(9, rig.Manager.Errors.Code);
    }

    [Fact]
    public void ASuccessfulPlacementLeavesTheErrorAlone()
    {
        var rig = new Rig();
        rig.Manager.Errors.Code = 9;
        var window = rig.Window();

        Assert.Equal(0, rig.Opener.Place(window, 5, 6));

        Assert.Equal(9, rig.Manager.Errors.Code);
        Assert.Equal((5, 6), (window.X, window.Y));
    }

    [Fact]
    public void TheDefaultFatalExitThrows()
    {
        var rig = new Rig();
        var opener = new WindowOpener<string>(rig.Selector, rig.Templates, rig.Manager.Windows,
            new GuiWindowBuildServices(new Loader(), new GuiMenuLayoutTests.Rig(), new GuiMenuLayoutTests.Rig(), new Painter(), rig.Manager.Errors,
                new GuiDispatcher(rig.Manager.Windows, rig.Manager.KeyTarget), 319, 199), rig.Manager.Manager, rig.Manager.Errors);

        Assert.Throws<DarkSun.Core.Scripting.ScriptFatalException>(() => opener.Open(1, 0, 0, null));
    }
}
