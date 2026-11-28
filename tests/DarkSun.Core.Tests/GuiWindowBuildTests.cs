using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The window control builder (src/DarkSun.Core/Frontend/GuiWindowList.Build.cs): sub_3617E from its assembly.</summary>
public sealed class GuiWindowBuildTests
{
    private static GuiRectangle R(int left, int top, int right, int bottom) => new(left, top, right, bottom);

    private sealed class Loader : IGuiWindowResources
    {
        public Dictionary<(string Tag, uint Id), object> Resources { get; } = [];

        public List<string> Calls { get; } = [];

        public object? Read(string tag, uint id)
        {
            Calls.Add($"{tag}#{id}");
            return Resources.GetValueOrDefault((tag, id));
        }
    }

    private sealed class Painter : IGuiControlPainter
    {
        public List<string> Calls { get; } = [];

        public bool Initialize(GuiControlRecord control)
        {
            Calls.Add($"init {control.Id} at {control.Left},{control.Top}");
            return false;
        }

        public bool Draw(GuiControlRecord control, int mode) => false;
    }

    private sealed class Rig
    {
        public Rig()
        {
            Windows = new GuiWindowList();
            Dispatcher = new GuiDispatcher(Windows, new GuiKeyTarget());
            Handler = message => message[0];
            Dispatcher.SetGlobalHandler(Handler);
            Metrics = new GuiMenuLayoutTests.Rig();
            Metrics.Icons["odd"] = (15, 11);
            Services = new GuiWindowBuildServices(Loader, Metrics, Metrics, Painter, Errors, Dispatcher, 319, 199);
        }

        public GuiWindowList Windows { get; }

        public GuiDispatcher Dispatcher { get; }

        public Func<GuiMessage, int> Handler { get; }

        public GuiMenuLayoutTests.Rig Metrics { get; }

        public Loader Loader { get; } = new();

        public Painter Painter { get; } = new();

        public GuiErrorState Errors { get; } = new();

        public GuiWindowBuildServices Services { get; }

        public GuiOpenWindow Window(int width = 100, int height = 50, ushort bodyDrawFlags = 0)
        {
            var window = new GuiOpenWindow(new GuiControls([]))
            {
                Flags = 0x13,
                AfterControlsCallback = _ => 1,
                BeforeControlsCallback = _ => 1,
                Body = new GuiControlRecord("WIND", 1, 0, 0, width, height, DrawFlags: bodyDrawFlags),
            };
            return window;
        }
    }

    [Fact]
    public void AWindowThatFitsIsPutAtTheHeadOfTheListAndEndsInStateTwoWithTheGlobalHandler()
    {
        var rig = new Rig();
        var older = rig.Window();
        rig.Windows.Windows.Add(older);
        var window = rig.Window();
        Assert.Equal(0, rig.Windows.Build(window, 10, 20, rig.Services));
        Assert.Equal([window, older], rig.Windows.Windows);
        Assert.Equal((10, 20), (window.X, window.Y));
        Assert.Equal(R(0, 0, 100, 50), window.Frame);
        Assert.Equal((ushort)0x02, window.Flags);                    // the low five bits became 2
        Assert.Same(rig.Handler, window.MessageCallback);
        Assert.Null(window.AfterControlsCallback);
        Assert.Null(window.BeforeControlsCallback);
    }

    [Fact]
    public void TheBitsAboveTheStateAreKept()
    {
        var rig = new Rig();
        var window = rig.Window();
        window.Flags = 0x1FF;
        rig.Windows.Build(window, 0, 0, rig.Services);
        Assert.Equal((ushort)0x1E2, window.Flags);
    }

    [Theory]
    [InlineData(220, 100, true)]     // 220 + 100 = 320 = the right edge + 1: it fits
    [InlineData(221, 100, false)]
    [InlineData(10, 150, true)]      // 150 + 50 = 200 = the bottom edge + 1 (y = 150, height 50)
    [InlineData(10, 151, false)]
    public void AWindowMustFitOnTheScreen(int x, int y, bool fits)
    {
        var rig = new Rig();
        var window = rig.Window();
        var result = rig.Windows.Build(window, x, y, rig.Services);
        Assert.Equal(fits ? 0 : -1, result);
        if (!fits)
        {
            Assert.Equal(GuiWindowList.WindowTooLargeCode, rig.Errors.Code);
            Assert.Empty(rig.Windows.Windows);
        }
    }

    [Fact]
    public void AnEntryThatCannotBeReadEndsTheBuildWithItsTagAndId()
    {
        var rig = new Rig();
        var window = rig.Window();
        window.Entries.Add(new GuiWindowEntry("BUTN", 70000));
        Assert.Equal(-1, rig.Windows.Build(window, 0, 0, rig.Services));
        Assert.Equal("BUTN 4464", rig.Errors.Message);                // the id as an unsigned word
        Assert.Contains(window, rig.Windows.Windows);                 // the window stays in the list
        Assert.Equal((ushort)0x13, window.Flags);                     // and its state was not changed
    }

    [Fact]
    public void AcceleratorsSetTheWindowFlagAndJoinItsTables()
    {
        var rig = new Rig();
        var table = new GuiAcceleratorTable([new GuiAccelerator(5, 6)]);
        rig.Loader.Resources[("ACCL", 3)] = table;
        var window = rig.Window();
        window.Entries.Add(new GuiWindowEntry("ACCL", 3));
        Assert.Equal(0, rig.Windows.Build(window, 0, 0, rig.Services));
        Assert.Equal(GuiOpenWindow.AcceleratorsFlag, window.Flags & GuiOpenWindow.AcceleratorsFlag);
        Assert.Equal([table], window.Accelerators);
    }

    [Fact]
    public void AnAfpmControlIsPlacedAtTheEntrysPosition()
    {
        var rig = new Rig();
        rig.Loader.Resources[(GuiControlTag.Apfm, 4)] = new GuiControlRecord(GuiControlTag.Apfm, 4, 0, 0, 20, 10);
        var window = rig.Window();
        window.Entries.Add(new GuiWindowEntry(GuiControlTag.Apfm, 4) { Left = 12, Top = 13 });
        Assert.Equal(0, rig.Windows.Build(window, 0, 0, rig.Services));
        Assert.Equal(["init 4 at 12,13"], rig.Painter.Calls);
        var placed = window.Controls.Find(GuiControlTag.Apfm, 4)!;
        Assert.Same(window, placed.Callback);
    }

    [Fact]
    public void AButtonIsInitialisedAtTheEntrysPositionAndAHotkeySetsTheWindowFlag()
    {
        var rig = new Rig();
        rig.Loader.Resources[("BUTN", 2)] = new GuiControlRecord("BUTN", 2, 0, 0, 30, 10, Hotkey: (byte)'A', Label: "Ok");
        var window = rig.Window();
        window.Entries.Add(new GuiWindowEntry("BUTN", 2) { Left = 5, Top = 6 });
        Assert.Equal(0, rig.Windows.Build(window, 0, 0, rig.Services));
        var button = window.Controls.Find("BUTN", 2)!;
        Assert.Equal((5, 6), (button.Left, button.Top));
        Assert.Same(window, button.Callback);
        Assert.Equal(GuiOpenWindow.HotkeysFlag, window.Flags & GuiOpenWindow.HotkeysFlag);
    }

    [Fact]
    public void AButtonWithoutAHotkeyLeavesTheWindowFlagClear()
    {
        var rig = new Rig();
        rig.Loader.Resources[("BUTN", 2)] = new GuiControlRecord("BUTN", 2, 0, 0, 30, 10);
        var window = rig.Window();
        window.Entries.Add(new GuiWindowEntry("BUTN", 2));
        rig.Windows.Build(window, 0, 0, rig.Services);
        Assert.Equal(0, window.Flags & GuiOpenWindow.HotkeysFlag);
    }

    [Theory]
    [InlineData(GuiControls.InsetFlag, 0, true)]                       // the window's inset flag and no frame on the button: the second colours
    [InlineData(GuiControls.InsetFlag, GuiControls.FrameFlag, false)]
    [InlineData(0, 0, false)]
    public void TheSecondColourFlagComesFromTheWindowsInsetFlagUnlessTheButtonHasAFrame(ushort windowFlags, ushort buttonFlags, bool second)
    {
        var rig = new Rig();
        rig.Loader.Resources[("BUTN", 2)] = new GuiControlRecord("BUTN", 2, 0, 0, 30, 10, DrawFlags: buttonFlags);
        var window = rig.Window(bodyDrawFlags: windowFlags);
        window.Entries.Add(new GuiWindowEntry("BUTN", 2));
        rig.Windows.Build(window, 0, 0, rig.Services);
        Assert.Equal(second, (window.Controls.Find("BUTN", 2)!.Flags & GuiControls.AltColorsFlag) != 0);
    }

    [Fact]
    public void AMenuIsLaidOutInTheEntrysRectangleTakesTheWindowAsOwnerAndReportsItsBounds()
    {
        var rig = new Rig();
        var menu = new GuiMenu { Flags = GuiMenu.StackedFlag };
        menu.Add(new GuiMenuItem("Open", default));
        rig.Loader.Resources[("MENU", 8)] = menu;
        var window = rig.Window();
        var entry = new GuiWindowEntry("MENU", 8) { Left = 5, Top = 6, Right = -1, Bottom = -1 };
        window.Entries.Add(entry);
        Assert.Equal(0, rig.Windows.Build(window, 0, 0, rig.Services));
        Assert.Same(window, menu.Owner);
        Assert.Equal(menu.Bounds, entry.Result);
        Assert.Equal(5, menu.Bounds.Left);
        Assert.Equal([menu], window.Menus);
    }

    [Fact]
    public void ATextBoxIsCreatedAtTheEntrysPositionAndReportsItsTextArea()
    {
        var rig = new Rig();
        var box = new GuiEbox { TextSize = 32 };
        rig.Loader.Resources[("EBOX", 9)] = new GuiEboxResource(box, new GuiControlRecord("EBOX", 9, 0, 0, 50, 20));
        var window = rig.Window();
        var entry = new GuiWindowEntry("EBOX", 9) { Left = 3, Top = 4 };
        window.Entries.Add(entry);
        Assert.Equal(0, rig.Windows.Build(window, 0, 0, rig.Services));
        Assert.Equal(R(3, 4, 52, 23), entry.Result);
        Assert.Same(box, entry.Resource);
        Assert.Equal(9, box.ControlId);
        Assert.NotNull(window.Controls.Find("EBOX", 9));
    }

    [Fact]
    public void AnEntryOfAnotherKindIsLoadedAndOtherwiseLeftAlone()
    {
        var rig = new Rig();
        rig.Loader.Resources[("XXXX", 1)] = "x";
        var window = rig.Window();
        window.Entries.Add(new GuiWindowEntry("XXXX", 1));
        Assert.Equal(0, rig.Windows.Build(window, 0, 0, rig.Services));
        Assert.Equal("x", window.Entries[0].Resource);
    }

    [Fact]
    public void ThePicturesOfTheWindowItselfAreLoadedBeforeTheEntries()
    {
        var rig = new Rig();
        rig.Metrics.IconIds[30] = "pencil";
        var window = rig.Window();
        window.Body = window.Body with { BitmapId = 30 };
        window.Entries.Add(new GuiWindowEntry("ACCL", 3));
        rig.Loader.Resources[("ACCL", 3)] = new GuiAcceleratorTable([]);
        Assert.Equal(0, rig.Windows.Build(window, 0, 0, rig.Services));
        Assert.Equal("pencil", window.Body.Bitmap);
        Assert.Equal(["ACCL#3"], rig.Loader.Calls);
        Assert.Equal(["load BMP #30", "prepare pencil"], rig.Metrics.Calls);
    }

    [Fact]
    public void APictureOfTheWindowThatCannotBeLoadedEndsTheBuildBeforeTheEntries()
    {
        var rig = new Rig();
        var window = rig.Window();
        window.Body = window.Body with { BitmapId = 31 };
        window.Entries.Add(new GuiWindowEntry("ACCL", 3));
        Assert.Equal(-1, rig.Windows.Build(window, 0, 0, rig.Services));
        Assert.Empty(rig.Loader.Calls);
        Assert.Equal("BMP 31", rig.Errors.Message);
    }

    [Fact]
    public void TheEntriesAreLoadedInOrderAndTheFirstFailureEndsTheBuild()
    {
        var rig = new Rig();
        rig.Loader.Resources[("ACCL", 3)] = new GuiAcceleratorTable([]);
        var window = rig.Window();
        window.Entries.Add(new GuiWindowEntry("ACCL", 3));
        window.Entries.Add(new GuiWindowEntry("BUTN", 2));
        window.Entries.Add(new GuiWindowEntry("MENU", 8));
        Assert.Equal(-1, rig.Windows.Build(window, 0, 0, rig.Services));
        Assert.Equal(["ACCL#3", "BUTN#2"], rig.Loader.Calls);
    }
}
