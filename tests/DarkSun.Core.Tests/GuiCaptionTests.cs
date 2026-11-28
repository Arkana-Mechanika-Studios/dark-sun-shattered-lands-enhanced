using System.Text;
using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>A control's caption (src/DarkSun.Core/Frontend/GuiControls.Caption.cs): the setter and getter of the matched C and the placement of sub_389FA.</summary>
public sealed class GuiCaptionTests
{
    private sealed class Painter(int glyphWidth = 6) : IGuiTextPainter
    {
        public List<string> Calls { get; } = [];

        public void SelectUiFont() => Calls.Add("font");

        public int TextWidth(ReadOnlySpan<byte> text)
        {
            Calls.Add("measure " + Encoding.Latin1.GetString(text));
            return text.Length * glyphWidth;
        }

        public void DrawText(int x, int y, int inkIndex, short ink, ReadOnlySpan<byte> text) =>
            Calls.Add($"draw {x},{y} ink {inkIndex}={ink} \"{Encoding.Latin1.GetString(text)}\"");
    }

    private static (GuiControls Window, GuiControlRecord Control) Window(ushort flags = 0, ushort drawFlags = GuiControls.CaptionFlag, string caption = "")
    {
        var control = new GuiControlRecord("BUTN", 3, 100, 50, 41, 17, Flags: flags, DrawFlags: drawFlags, Caption: caption);
        return (new GuiControls([control]), control);
    }

    private static GuiColors Colors()
    {
        var colors = new GuiColors();
        colors.Set(5, 0x2A);
        return colors;
    }

    [Fact]
    public void TheCaptionKeepsItsFirstTwentyFourCharacters()
    {
        var (window, control) = Window();
        Assert.Equal(0, window.SetCaption(control, "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123"));
        Assert.Equal(0, window.GetCaption(window.All[0], out var text));
        Assert.Equal("ABCDEFGHIJKLMNOPQRSTUVWX", text);
        Assert.Equal(GuiControls.CaptionLength, text.Length);
    }

    [Fact]
    public void AShortCaptionIsKeptWholeAndEndsAtItsTerminator()
    {
        var (window, control) = Window();
        window.SetCaption(control, "OK");
        window.GetCaption(window.All[0], out var text);
        Assert.Equal("OK", text);
        window.SetCaption(window.All[0], "AB\0CD");
        window.GetCaption(window.All[0], out text);
        Assert.Equal("AB", text);
    }

    [Fact]
    public void TheSetterDoesNotTouchTheOtherFieldsOfTheRecord()
    {
        var (window, control) = Window(flags: 2, caption: "old");
        window.SetCaption(control, "new");
        var record = window.All[0];
        Assert.Equal("new", record.Caption);
        Assert.Equal(control with { Caption = "new" }, record);
    }

    [Fact]
    public void ARecordOfAnotherWindowIsRejectedByTheSetter()
    {
        var (window, _) = Window();
        var stranger = new GuiControlRecord("BUTN", 3, 100, 50, 41, 17);
        Assert.Throws<ArgumentException>(() => window.SetCaption(stranger, "x"));
    }

    [Fact]
    public void ALeftAlignedCaptionStartsTwoPixelsInsideTheLeftEdge()
    {
        var (window, control) = Window(flags: 2, caption: "OK");
        var painter = new Painter();
        Assert.Equal(0, window.DrawCaption(control, Colors(), painter));
        Assert.Equal(["font", "measure OK", "draw 102,52 ink 253=42 \"OK\""], painter.Calls);
    }

    [Fact]
    public void ARightAlignedCaptionEndsTwoPixelsInsideTheInclusiveRightEdge()
    {
        var (window, control) = Window(flags: 8, caption: "OK");
        var painter = new Painter();
        window.DrawCaption(control, Colors(), painter);
        // right edge = 100 + 41 - 1 = 140; width 12; x = 140 - (12 + 2) = 126
        Assert.Equal("draw 126,52 ink 253=42 \"OK\"", painter.Calls[^1]);
    }

    [Fact]
    public void ACentredCaptionHalvesTheSpanAndTheWidthSeparately()
    {
        var (window, control) = Window(caption: "OK");
        var painter = new Painter(glyphWidth: 5);
        window.DrawCaption(control, Colors(), painter);
        // span (140 - 100) >> 1 = 20; width 10 >> 1 = 5; x = 100 + 20 - 5 = 115
        Assert.Equal("draw 115,52 ink 253=42 \"OK\"", painter.Calls[^1]);
        var odd = new Painter(glyphWidth: 3);
        window.DrawCaption(control, Colors(), odd);
        // width 6 >> 1 = 3 -> 117; and with an odd width the half rounds down
        Assert.Equal("draw 117,52 ink 253=42 \"OK\"", odd.Calls[^1]);
        var (window2, control2) = Window(caption: "ABC");
        var third = new Painter(glyphWidth: 3);
        window2.DrawCaption(control2, Colors(), third);
        Assert.Equal("draw 116,52 ink 253=42 \"ABC\"", third.Calls[^1]);   // width 9 >> 1 = 4
    }

    [Fact]
    public void LeftWinsWhenBothAlignmentFlagsAreSet()
    {
        var (window, control) = Window(flags: 2 | 8, caption: "OK");
        var painter = new Painter();
        window.DrawCaption(control, Colors(), painter);
        Assert.Equal("draw 102,52 ink 253=42 \"OK\"", painter.Calls[^1]);
    }

    [Fact]
    public void WithoutTheCaptionFlagNothingIsSelectedMeasuredOrDrawn()
    {
        var (window, control) = Window(drawFlags: 0x0F, caption: "OK");
        var painter = new Painter();
        Assert.Equal(0, window.DrawCaption(control, Colors(), painter));
        Assert.Empty(painter.Calls);
    }
}
