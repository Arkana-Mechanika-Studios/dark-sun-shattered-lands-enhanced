using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The toggle-on-release routine (src/DarkSun.Core/Frontend/GuiControls.Toggle.cs): sub_3A851 from its assembly.</summary>
public sealed class GuiControlToggleTests
{
    private sealed class Cursor : IGuiCursor
    {
        public List<string> Calls { get; } = [];

        public void Draw() => Calls.Add("draw");

        public void Erase() => Calls.Add("erase");

        public void DrawIfPagesAgree() => Calls.Add("draw-agree");

        public void EraseIfPagesAgree() => Calls.Add("erase-agree");
    }

    private sealed class Painter(Cursor cursor, bool fails = false) : IGuiControlPainter
    {
        public List<string> Calls { get; } = [];

        public bool Initialize(GuiControlRecord control) => false;

        public bool Draw(GuiControlRecord control, int mode)
        {
            Calls.Add($"draw {control.Id} mode {mode} flags {control.Flags:X4}");
            cursor.Calls.Add("control-drawn");
            return fails;
        }
    }

    private static (GuiControls Window, GuiControlRecord Control) Button(ushort status = 0, ushort flags = 0, ushort drawFlags = GuiControls.RoundButtonFlag) =>
        Pair(new GuiControlRecord("BUTN", 3, 0, 0, 8, 8, Flags: flags, Status: status, DrawFlags: drawFlags));

    private static (GuiControls Window, GuiControlRecord Control) Pair(GuiControlRecord control) => (new GuiControls([control]), control);

    [Fact]
    public void AButtonUnderTheMouseIsToggledAndRedrawnBetweenAnEraseAndADrawOfTheCursor()
    {
        var (window, control) = Button();
        var cursor = new Cursor();
        var painter = new Painter(cursor);
        Assert.Equal(0, window.ToggleOnRelease(control, 1, cursor, painter));
        Assert.Equal(GuiControls.CheckedFlag, window.All[0].Flags);
        Assert.Equal(["draw 3 mode 1 flags 8000"], painter.Calls);       // the draw sees the toggled record
        Assert.Equal(["erase-agree", "control-drawn", "draw-agree"], cursor.Calls);
    }

    [Fact]
    public void ACheckedControlIsUncheckedAndOtherFlagBitsStay()
    {
        var (window, control) = Button(flags: 0x8000 | 0x2000, drawFlags: GuiControls.SquareButtonFlag);
        var cursor = new Cursor();
        window.ToggleOnRelease(control, 1, cursor, new Painter(cursor));
        Assert.Equal(0x2000, window.All[0].Flags);
        Assert.Equal(3, cursor.Calls.Count);
    }

    [Fact]
    public void AControlWithoutAButtonLookIsToggledWithoutADraw()
    {
        var (window, control) = Button(drawFlags: GuiControls.FrameFlag);
        var cursor = new Cursor();
        var painter = new Painter(cursor);
        Assert.Equal(0, window.ToggleOnRelease(control, 1, cursor, painter));
        Assert.Equal(GuiControls.CheckedFlag, window.All[0].Flags);
        Assert.Empty(painter.Calls);
        Assert.Empty(cursor.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(-1)]
    [InlineData(0x10001)]
    public void OnlyTheArgumentOneToggles(int argument)
    {
        var (window, control) = Button();
        var cursor = new Cursor();
        var expected = (short)argument == 1 ? GuiControls.CheckedFlag : (ushort)0;
        Assert.Equal(0, window.ToggleOnRelease(control, argument, cursor, new Painter(cursor)));
        Assert.Equal(expected, window.All[0].Flags);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(8)]
    [InlineData(0x0A)]
    public void AControlWithStatusBitTwoOrEightIsLeftAlone(int status)
    {
        var (window, control) = Button(status: (ushort)status);
        var cursor = new Cursor();
        var painter = new Painter(cursor);
        Assert.Equal(0, window.ToggleOnRelease(control, 1, cursor, painter));
        Assert.Equal(0, window.All[0].Flags);
        Assert.Empty(painter.Calls);
        Assert.Empty(cursor.Calls);
    }

    [Fact]
    public void OtherStatusBitsDoNotStopTheToggle()
    {
        var (window, control) = Button(status: 0xFFF5);
        var cursor = new Cursor();
        window.ToggleOnRelease(control, 1, cursor, new Painter(cursor));
        Assert.Equal(GuiControls.CheckedFlag, window.All[0].Flags);
    }

    [Fact]
    public void AFailedDrawAnswersMinusOneAndLeavesTheCursorErased()
    {
        var (window, control) = Button();
        var cursor = new Cursor();
        Assert.Equal(-1, window.ToggleOnRelease(control, 1, cursor, new Painter(cursor, fails: true)));
        Assert.Equal(["erase-agree", "control-drawn"], cursor.Calls);
        Assert.Equal(GuiControls.CheckedFlag, window.All[0].Flags);       // the flag stays toggled
    }

    [Fact]
    public void NoControlUnderTheMouseDoesNothing()
    {
        var (window, _) = Button();
        var cursor = new Cursor();
        Assert.Equal(0, window.ToggleOnRelease(null, 1, cursor, new Painter(cursor)));
        Assert.Empty(cursor.Calls);
    }
}
