using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>The text box drawing and the scroll back (src/DarkSun.Core/Frontend/GuiEbox.Draw.cs): sub_3C4ED and sub_3D774 from their assembly.</summary>
public sealed class GuiEboxDrawTests
{
    private static GuiRectangle R(int left, int top, int right, int bottom) => new(left, top, right, bottom);

    /// <summary>A box in a window at (10, 20) whose text, in lines of 9 pixels, is laid out: the text area is (2, 3) to (80, 30), so that three lines show.</summary>
    internal static (GuiEbox Box, GuiOpenWindow Window) Make(string text, ushort drawFlags = 0)
    {
        var control = new GuiControlRecord("EBOX", 1, 0, 0, 100, 50, DrawFlags: drawFlags);
        var window = new GuiOpenWindow(new GuiControls([control])) { X = 10, Y = 20 };
        window.Clip.SetToRectangle(R(0, 0, 319, 199));
        var box = new GuiEbox { ControlId = 1, Window = window, Left = 0, Right = 81, Text = new GapBuffer(new byte[300]) { Flags = 2 } };
        box.Text.Command((int)GapOperation.Reset);
        box.TextArea = R(2, 3, 80, 30);
        Assert.Equal(0, box.SetText(new FixedFont(9, 5), Encoding.ASCII.GetBytes(text)));
        return (box, window);
    }

    private static readonly string ThreeLines = "ab\rcd\ref";

    [Fact]
    public void TheLinesAreDrawnOneBelowTheOtherInTheInkAndTheContextIsSetAndPutBack()
    {
        var rig = new DrawRig();
        var (box, _) = Make(ThreeLines);
        var highlight = new GuiEboxHighlight(new LoggingSurfaces(rig.Log), rig.Cursor);
        Assert.Equal(0, box.Redraw(rig.Services, highlight, 3, new GuiErrorState()));
        Assert.Equal(
        [
            "save",
            "load-clip",
            "origin 10,20",
            "cursor-erase-agree",
            "text 2,3 ink 253=105 \"ab\"",
            "text 2,12 ink 253=105 \"\rcd\"",
            "text 2,21 ink 253=105 \"\ref\"",
            "cursor-draw-agree",
            "restore",
        ], rig.Log);
        // the clip list: the text area moved by the window's origin and cut to the window's clip
        Assert.Equal([R(12, 23, 90, 50)], rig.Context.LoadedClips[0]);
    }

    [Fact]
    public void AHiddenWindowDrawsNothingAndTouchesNothing()
    {
        var rig = new DrawRig();
        var (box, window) = Make(ThreeLines);
        window.Flags = GuiOpenWindow.HiddenFlag;
        Assert.Equal(0, box.Redraw(rig.Services, new GuiEboxHighlight(new LoggingSurfaces(rig.Log), rig.Cursor), 3, new GuiErrorState()));
        Assert.Empty(rig.Log);
    }

    [Fact]
    public void ABoxWithoutAWindowCannotBeDrawn()
    {
        var rig = new DrawRig();
        var box = new GuiEbox();
        Assert.Throws<InvalidOperationException>(() => box.Redraw(rig.Services, new GuiEboxHighlight(new LoggingSurfaces(rig.Log), rig.Cursor), 3, new GuiErrorState()));
    }

    [Fact]
    public void OnlyTheLinesThatFitAreDrawnFromTheSelectedLine()
    {
        var rig = new DrawRig();
        var (box, _) = Make("a\rb\rc\rd\re");
        box.TextArea = R(2, 3, 80, 22);                 // room for two lines
        box.SelectedLine = 1;
        box.Redraw(rig.Services, new GuiEboxHighlight(new LoggingSurfaces(rig.Log), rig.Cursor), 3, new GuiErrorState());
        var texts = rig.Log.Where(c => c.StartsWith("text", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["text 2,3 ink 253=105 \"\rb\"", "text 2,12 ink 253=105 \"\rc\""], texts);
    }

    [Fact]
    public void TheFrameIsDrawnAgainOnlyWhenTheFirstLineChanged()
    {
        var rig = new DrawRig();
        var (box, _) = Make(ThreeLines, GuiControls.FrameFlag);
        var highlight = new GuiEboxHighlight(new LoggingSurfaces(rig.Log), rig.Cursor);
        var errors = new GuiErrorState();
        box.Redraw(rig.Services, highlight, 3, errors);
        Assert.Contains(rig.Log, c => c.StartsWith("line", StringComparison.Ordinal));
        Assert.Equal((short)0, box.ScrollCache.FirstLine);
        rig.Log.Clear();
        box.Redraw(rig.Services, highlight, 3, errors);
        Assert.DoesNotContain(rig.Log, c => c.StartsWith("line", StringComparison.Ordinal));
        box.ScrollCache.FirstLine = -1;
        rig.Log.Clear();
        box.Redraw(rig.Services, highlight, 3, errors);
        Assert.Contains(rig.Log, c => c.StartsWith("line", StringComparison.Ordinal));
    }

    [Fact]
    public void TheLinesAreDrawnFromTheCaretsLineAndEachLineMovesThePenByItsOwnHeight()
    {
        var rig = new DrawRig();
        var (box, _) = Make("\r\rx");
        box.Redraw(rig.Services, new GuiEboxHighlight(new LoggingSurfaces(rig.Log), rig.Cursor), 3, new GuiErrorState());
        // the lines start at the carriage returns: line 0 is empty (7 high), line 1 is "CR" (7 high) and line 2 is "CR x"; the caret sits on line 1, where the first visible line starts
        var texts = rig.Log.Where(c => c.StartsWith("text", StringComparison.Ordinal)).ToArray();
        Assert.Equal(1, box.SelectedLine);
        Assert.Equal(["text 2,3 ink 253=105 \"\r\"", "text 2,10 ink 253=105 \"\rx\""], texts);
    }

    [Fact]
    public void TheHighlightIsTakenOffBeforeTheLinesAreDrawn()
    {
        var rig = new DrawRig();
        var (box, window) = Make(ThreeLines);
        var surfaces = new LoggingSurfaces(rig.Log);
        var highlight = new GuiEboxHighlight(surfaces, rig.Cursor) { Mode = 1, Box = box, Target = window, SavedPixels = 6, ScreenArea = 7 };
        box.Redraw(rig.Services, highlight, 3, new GuiErrorState());
        var firstText = rig.Log.FindIndex(c => c.StartsWith("text", StringComparison.Ordinal));
        Assert.InRange(rig.Log.IndexOf("copy 6>7"), 1, firstText);
        Assert.InRange(rig.Log.IndexOf("delete 7"), 1, firstText);
        Assert.InRange(rig.Log.IndexOf("delete 6"), 1, firstText);
    }

    [Fact]
    public void ScrollingBackMovesTheSelectedLineAndForgetsTheCachedFirstLine()
    {
        var rig = new DrawRig();
        var (box, _) = Make(ThreeLines, GuiControls.FrameFlag);
        var highlight = new GuiEboxHighlight(new LoggingSurfaces(rig.Log), rig.Cursor);
        box.SelectedLine = 2;
        box.ScrollCache.FirstLine = 2;
        box.ScrollBack(1, rig.Services, highlight, 3, new GuiErrorState());
        Assert.Equal(1, box.SelectedLine);
        Assert.Equal((short)1, box.ScrollCache.FirstLine);        // the redraw that follows sets it to the new first line
        Assert.Contains(rig.Log, c => c.StartsWith("line", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1, 1)]      // a line of the box: taken
    [InlineData(2, 0)]
    [InlineData(0, 2)]      // the same line is taken as well
    [InlineData(3, 2)]      // below the first line: refused
    [InlineData(-1, 2)]     // past the last line: refused
    public void TheNewLineIsTakenOnlyWhenItIsALine(int count, int expected)
    {
        var rig = new DrawRig();
        var (box, _) = Make(ThreeLines);
        box.SelectedLine = 2;
        box.ScrollBack(count, rig.Services, new GuiEboxHighlight(new LoggingSurfaces(rig.Log), rig.Cursor), 3, new GuiErrorState());
        Assert.Equal(expected, box.SelectedLine);
    }
}
