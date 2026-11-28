using System.Text;
using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>Recording stand-ins for the platform drawing the widget routines call (shared by the widget, menu and text tests).</summary>
internal sealed class WidgetRecorder : IGuiWidgetPainter, IGuiTextPainter
{
    public List<string> Calls { get; } = [];

    public int Frames { get; set; } = 3;

    public int CaptionFontHeight { get; set; } = 9;

    public void Line(int x0, int y0, int x1, int y1, int color) => Calls.Add($"line {x0},{y0} {x1},{y1} {color}");

    public void FillRect(int x0, int y0, int x1, int y1, int color) => Calls.Add($"fill {x0},{y0} {x1},{y1} {color}");

    public void FrameRect(int x0, int y0, int x1, int y1, int color) => Calls.Add($"frame {x0},{y0} {x1},{y1} {color}");

    public void Point(int x, int y, int color) => Calls.Add($"point {x},{y} {color}");

    public int DrawBitmap(int x, int y, int mode, object? bitmap, int frame)
    {
        Calls.Add($"bitmap {x},{y} mode {mode} {bitmap} frame {frame}");
        return bitmap is null ? -1 : 0;
    }

    public int FrameCount(object bitmap) => Frames;

    public void SelectUiFont() => Calls.Add("font");

    public int TextWidth(ReadOnlySpan<byte> text) => text.Length * 6;

    public void DrawText(int x, int y, int inkIndex, short ink, ReadOnlySpan<byte> text) =>
        Calls.Add($"text {x},{y} ink {inkIndex}={ink} \"{Encoding.Latin1.GetString(text)}\"");

    /// <summary>The ten GUI colours as 100 + slot.</summary>
    public static GuiColors Colors()
    {
        var colors = new GuiColors();
        for (var slot = 0; slot < GuiColors.Count; slot++)
        {
            colors.Set(slot, (short)(100 + slot));
        }
        return colors;
    }
}

/// <summary>The bevel, the control draw routine and the bitmap release (src/DarkSun.Core/Frontend/GuiBevel.cs, GuiControls.Draw.cs): sub_38BAA, sub_38665 and sub_38ACF from their C.</summary>
public sealed class GuiWidgetDrawingTests
{
    [Fact]
    public void ARaisedBevelDrawsTheLeftAndTopLightAndTheBottomAndRightDark()
    {
        var recorder = new WidgetRecorder();
        GuiBevel.Draw(10, 20, 39, 59, GuiBevel.Raised, WidgetRecorder.Colors(), recorder);
        Assert.Equal(
        [
            "line 10,58 10,20 103",
            "line 11,20 38,20 103",
            "line 39,20 39,59 100",
            "line 38,59 10,59 100",
            "fill 11,21 38,58 102",
        ], recorder.Calls);
    }

    [Fact]
    public void ASunkenBevelReversesTheColoursAndFillsWithSlotZero()
    {
        var recorder = new WidgetRecorder();
        GuiBevel.Draw(10, 20, 39, 59, GuiBevel.Sunken, WidgetRecorder.Colors(), recorder);
        Assert.Equal(
        [
            "line 10,59 10,20 102",
            "line 11,20 39,20 102",
            "line 39,21 39,59 103",
            "line 38,59 11,59 103",
            "fill 11,21 38,58 100",
        ], recorder.Calls);
    }

    [Fact]
    public void AnInsetBevelUsesSlotsZeroAndFourAndFillsWithSlotOne()
    {
        var recorder = new WidgetRecorder();
        GuiBevel.Draw(10, 20, 39, 59, GuiBevel.Inset, WidgetRecorder.Colors(), recorder);
        Assert.Equal(
        [
            "line 10,59 10,20 100",
            "line 11,20 38,20 100",
            "line 39,20 39,59 104",
            "line 38,59 11,59 104",
            "fill 11,21 38,58 101",
        ], recorder.Calls);
    }

    [Fact]
    public void AnUnknownBevelStyleDrawsNothing()
    {
        var recorder = new WidgetRecorder();
        GuiBevel.Draw(10, 20, 39, 59, 3, WidgetRecorder.Colors(), recorder);
        GuiBevel.Draw(10, 20, 39, 59, -1, WidgetRecorder.Colors(), recorder);
        Assert.Empty(recorder.Calls);
    }

    [Fact]
    public void TheBevelSumsWrapAtSixteenBits()
    {
        var recorder = new WidgetRecorder();
        GuiBevel.Draw(0x7FFF, 0, 0x8000, 5, GuiBevel.Raised, WidgetRecorder.Colors(), recorder);
        // x1 = 32767, x2 = 0x8000 read as the 16-bit -32768; x1 + 1 wraps to -32768 and x2 - 1 to 32767
        Assert.Equal("line 32767,4 32767,0 103", recorder.Calls[0]);
        Assert.Equal("line -32768,0 32767,0 103", recorder.Calls[1]);
        Assert.Equal("line -32768,0 -32768,5 100", recorder.Calls[2]);
        Assert.Equal("line 32767,5 32767,5 100", recorder.Calls[3]);
    }

    private static (GuiControls Window, GuiControlRecord Control) Window(ushort drawFlags, ushort flags = 0, uint bitmapId = 0, object? bitmap = null)
    {
        var control = new GuiControlRecord("BUTN", 1, 10, 20, 30, 40, Flags: flags, DrawFlags: drawFlags, BitmapId: bitmapId, Bitmap: bitmap, Caption: "Go");
        return (new GuiControls([control]), control);
    }

    [Fact]
    public void ABackgroundBitmapIsDrawnFirstAtTheTopLeft()
    {
        var recorder = new WidgetRecorder();
        var (window, control) = Window(GuiControls.FrameFlag, bitmapId: 5, bitmap: "back");
        Assert.Equal(0, window.DrawFrame(control, 3, WidgetRecorder.Colors(), recorder, recorder));
        Assert.Equal("bitmap 10,20 mode 0 back frame 0", recorder.Calls[0]);
        Assert.Equal("line 10,58 10,20 103", recorder.Calls[1]);
    }

    [Fact]
    public void AControlWithoutAnyLookFlagDrawsNothingAndKeepsItsInnerRectangle()
    {
        var recorder = new WidgetRecorder();
        var (window, control) = Window(0, bitmapId: 0, bitmap: "unused");
        Assert.Equal(0, window.DrawFrame(control, 0, WidgetRecorder.Colors(), recorder, recorder));
        Assert.Empty(recorder.Calls);
        Assert.Equal(default, window.All[0].Inner);
    }

    [Fact]
    public void AFrameAndAnInsetPanelDrawTheInsetThreeInsideAndKeepThePanelThreeFurtherIn()
    {
        var recorder = new WidgetRecorder();
        var (window, control) = Window(GuiControls.FrameFlag | GuiControls.InsetFlag);
        window.DrawFrame(control, 3, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal(10, recorder.Calls.Count);
        Assert.Equal("line 13,56 13,23 100", recorder.Calls[5]);
        Assert.Equal("fill 14,24 35,55 101", recorder.Calls[9]);
        Assert.Equal(new GuiRectangle(16, 26, 33, 53), window.All[0].Inner);
    }

    [Fact]
    public void ACaptionMakesRoomAboveTheInsetPanelAndIsDrawnAfterIt()
    {
        var recorder = new WidgetRecorder { CaptionFontHeight = 9 };
        var (window, control) = Window(GuiControls.FrameFlag | GuiControls.InsetFlag | GuiControls.CaptionFlag);
        window.DrawFrame(control, 3, WidgetRecorder.Colors(), recorder, recorder);
        // the inset panel starts 3 + 9 below the top: its first line is the bottom-left edge from y = 56 up to y = 32
        Assert.Equal("line 13,56 13,32 100", recorder.Calls[5]);
        Assert.Equal(new GuiRectangle(16, 35, 33, 53), window.All[0].Inner);
        Assert.Equal("font", recorder.Calls[10]);
        Assert.StartsWith("text ", recorder.Calls[11]);
    }

    [Fact]
    public void AnInsetPanelWithoutAFrameIsDrawnOnTheOuterRectangle()
    {
        var recorder = new WidgetRecorder();
        var (window, control) = Window(GuiControls.InsetFlag);
        window.DrawFrame(control, 3, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal("line 10,59 10,20 100", recorder.Calls[0]);
        Assert.Equal(new GuiRectangle(13, 23, 36, 56), window.All[0].Inner);
    }

    [Fact]
    public void ARoundButtonIsDrawnInTheNormalColoursInModeThree()
    {
        var recorder = new WidgetRecorder();
        var (window, control) = Window(GuiControls.RoundButtonFlag);
        window.DrawFrame(control, 3, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal(
        [
            "line 12,20 14,20 105",
            "point 15,21 105",
            "line 16,22 16,24 105",
            "point 15,25 105",
            "line 14,26 12,26 105",
            "point 11,25 105",
            "line 10,24 10,22 105",
            "point 11,21 105",
            "fill 12,22 14,24 102",
        ], recorder.Calls);
    }

    [Theory]
    [InlineData(0, 3, 105, 102)]          // normal, mode 3: slot 5, fill slot 2
    [InlineData(0, 0, 105, 102)]          // normal, mode 0
    [InlineData(0, 1, 104, 102)]          // any other mode: slot 4
    [InlineData(0x4000, 3, 106, 102)]     // highlighted: slot 6
    [InlineData(0x8000, 3, 105, 105)]     // checked: the fill is the outline
    [InlineData(0x2000, 3, 106, 101)]     // second colour set: outline slot 6, fill slot 1
    [InlineData(0x6000, 3, 100, 101)]     // second colour set highlighted: slot 0
    [InlineData(0xA000, 3, 106, 106)]     // second colour set checked
    public void AButtonPicksItsColoursFromItsStateAndTheMode(int flags, int mode, int outline, int fill)
    {
        var recorder = new WidgetRecorder();
        var (window, control) = Window(GuiControls.RoundButtonFlag, (ushort)flags);
        window.DrawFrame(control, mode, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal($"line 12,20 14,20 {outline}", recorder.Calls[0]);
        Assert.Equal($"fill 12,22 14,24 {fill}", recorder.Calls[^1]);
    }

    [Fact]
    public void ASquareButtonIsAnOutlineWithACross()
    {
        var recorder = new WidgetRecorder();
        var (window, control) = Window(GuiControls.SquareButtonFlag);
        window.DrawFrame(control, 3, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal(["frame 10,20 16,26 105", "line 11,21 15,25 102", "line 15,21 11,25 102"], recorder.Calls);
    }

    [Fact]
    public void WhenBothButtonFlagsAreSetTheRoundOneWins()
    {
        var recorder = new WidgetRecorder();
        var (window, control) = Window(GuiControls.RoundButtonFlag | GuiControls.SquareButtonFlag);
        window.DrawFrame(control, 3, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal(9, recorder.Calls.Count);
        Assert.DoesNotContain(recorder.Calls, call => call.StartsWith("frame", StringComparison.Ordinal));
    }

    [Fact]
    public void ARecordOfAnotherWindowIsRefused()
    {
        var (window, _) = Window(0);
        var other = new GuiControlRecord("BUTN", 1, 0, 0, 5, 5);
        var recorder = new WidgetRecorder();
        Assert.Throws<ArgumentException>(() => window.DrawFrame(other, 3, WidgetRecorder.Colors(), recorder, recorder));
    }

    [Fact]
    public void BothBitmapsAreReleasedInOrderAndTheRecordKeepsItsPointers()
    {
        var control = new GuiControlRecord("BUTN", 1, 0, 0, 5, 5, Bitmap: "a", SecondBitmap: "b");
        var window = new GuiControls([control]);
        var freed = new List<object>();
        Assert.Equal(0, window.ReleaseBitmaps(control, freed.Add));
        Assert.Equal(["a", "b"], freed);
        Assert.Equal("a", window.All[0].Bitmap);
    }

    [Fact]
    public void OnlyTheBitmapsThatAreSetAreReleased()
    {
        var control = new GuiControlRecord("BUTN", 1, 0, 0, 5, 5, SecondBitmap: "b");
        var window = new GuiControls([control]);
        var freed = new List<object>();
        Assert.Equal(0, window.ReleaseBitmaps(control, freed.Add));
        Assert.Equal(["b"], freed);
        Assert.Equal(0, window.ReleaseBitmaps(new GuiControlRecord("BUTN", 2, 0, 0, 1, 1), null));
    }
}
