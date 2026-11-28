using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The menu entry draw routine (src/DarkSun.Core/Frontend/GuiMenus.Draw.cs): sub_37612 from its assembly.</summary>
public sealed class GuiMenuDrawTests
{
    private static readonly GuiMenuHover NoHover = new(null, -1, 0);

    // a menu at (0,0)..(10,30), the colours 100 + slot; the text painter measures 6 per character
    private static GuiMenu MenuWith(GuiMenuItem item, ushort flags = 0)
    {
        var menu = new GuiMenu { Bounds = new GuiRectangle(0, 0, 10, 30), Flags = flags };
        menu.Add(item);
        return menu;
    }

    private static GuiMenuItem Entry(string name, ushort flags = 0, byte hotkey = 0, uint link = 0, uint bitmapId = 0, object? bitmap = null) =>
        new(name, new GuiRectangle(2, 4, 50, 12), flags, link, null, 0, hotkey, bitmapId, bitmap);

    [Fact]
    public void ATextIsDrawnThreeRightAndTwoDownInTheNormalColour()
    {
        var recorder = new WidgetRecorder();
        var menu = MenuWith(Entry("Open"));
        Assert.Equal(0, menu.DrawItem(0, 0, NoHover, 319, WidgetRecorder.Colors(), recorder, recorder));
        Assert.Equal(["text 5,6 ink 253=105 \"Open\""], recorder.Calls);
    }

    [Fact]
    public void AMenuWithThePlainFlagDrawsTheTextAtTheEntryCorner()
    {
        var recorder = new WidgetRecorder();
        var menu = MenuWith(Entry("Open"), GuiMenu.PlainFlag);
        menu.DrawItem(0, 0, NoHover, 319, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal(["text 2,4 ink 253=105 \"Open\""], recorder.Calls);
    }

    [Fact]
    public void AnIndexBeyondTheEntriesDrawsNothing()
    {
        var recorder = new WidgetRecorder();
        var menu = MenuWith(Entry("Open"));
        Assert.Equal(0, menu.DrawItem(1, 0, NoHover, 319, WidgetRecorder.Colors(), recorder, recorder));
        Assert.Equal(0, menu.DrawItem(-1, 0, NoHover, 319, WidgetRecorder.Colors(), recorder, recorder));
        Assert.Empty(recorder.Calls);
    }

    [Theory]
    [InlineData(0, 0, 0, false, 105)]    // nothing special: slot 5
    [InlineData(1, 0, 0, false, 104)]    // mode 1: selected, slot 4
    [InlineData(1, 4, 0, false, 106)]    // a disabled entry is slot 6 whatever the mode
    [InlineData(0, 4, 0, true, 106)]     // disabled, hovered
    [InlineData(0, 0, 1, true, 104)]     // hovered with the flag word 1: slot 4
    [InlineData(0, 0, 2, true, 105)]     // the flag word must be exactly 1
    [InlineData(0, 0, 1, false, 105)]    // the mouse is over another entry
    public void TheColourFollowsTheModeTheFlagsAndTheMouse(int mode, int entryFlags, int hoverFlag, bool hovered, int expected)
    {
        var recorder = new WidgetRecorder();
        var menu = MenuWith(Entry("Open", (ushort)entryFlags));
        var hover = new GuiMenuHover(menu, hovered ? 0 : 7, hoverFlag);
        menu.DrawItem(0, mode, hover, 319, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal($"text 5,6 ink 253={expected} \"Open\"", recorder.Calls[0]);
    }

    [Fact]
    public void TheMouseOverAnotherMenuDoesNotHighlightTheEntry()
    {
        var recorder = new WidgetRecorder();
        var menu = MenuWith(Entry("Open"));
        menu.DrawItem(0, 0, new GuiMenuHover(new GuiMenu(), 0, 1), 319, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal("text 5,6 ink 253=105 \"Open\"", recorder.Calls[0]);
    }

    [Fact]
    public void AnEntryWithASubmenuThatIsTheOpenEntryIsDrawnSelected()
    {
        var recorder = new WidgetRecorder();
        var menu = MenuWith(Entry("Sub", link: 1));
        menu.Selected = 0;
        menu.DrawItem(0, 0, NoHover, 319, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal("text 5,6 ink 253=104 \"Sub\"", recorder.Calls[0]);
        recorder.Calls.Clear();
        menu.Selected = 3;
        menu.DrawItem(0, 0, NoHover, 319, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal("text 5,6 ink 253=105 \"Sub\"", recorder.Calls[0]);
    }

    [Fact]
    public void ADisabledEntryWithAnOpenSubmenuStaysDisabled()
    {
        var recorder = new WidgetRecorder();
        var menu = MenuWith(Entry("Sub", flags: 4, link: 1));
        menu.Selected = 0;
        menu.DrawItem(0, 0, NoHover, 319, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal("text 5,6 ink 253=106 \"Sub\"", recorder.Calls[0]);
    }

    [Fact]
    public void AHotkeyThatStartsTheTextIsDrawnInTheSelectedColourAndTheRestBesideIt()
    {
        var recorder = new WidgetRecorder();
        var menu = MenuWith(Entry("File", hotkey: (byte)'F'));
        menu.DrawItem(0, 0, NoHover, 319, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal(["text 5,6 ink 253=104 \"F\"", "text 11,6 ink 253=105 \"ile\""], recorder.Calls);
    }

    [Fact]
    public void AHotkeyThatIsNotTheFirstCharacterLeavesTheWholeTextInOnePiece()
    {
        var recorder = new WidgetRecorder();
        var menu = MenuWith(Entry("File", hotkey: (byte)'i'));
        menu.DrawItem(0, 0, NoHover, 319, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal(["text 5,6 ink 253=105 \"File\""], recorder.Calls);
        recorder.Calls.Clear();
        menu = MenuWith(Entry("File", hotkey: (byte)'f'));       // the comparison is exact, not case-folded
        menu.DrawItem(0, 0, NoHover, 319, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal(["text 5,6 ink 253=105 \"File\""], recorder.Calls);
    }

    [Fact]
    public void AOneCharacterTextThatIsTheHotkeyHasNoRest()
    {
        var recorder = new WidgetRecorder();
        var menu = MenuWith(Entry("X", hotkey: (byte)'X'));
        menu.DrawItem(0, 0, NoHover, 319, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal(["text 5,6 ink 253=104 \"X\""], recorder.Calls);
    }

    [Fact]
    public void ADashEntryIsARowOfPointsOnTheMiddleLineOnANarrowScreen()
    {
        var recorder = new WidgetRecorder();
        var menu = MenuWith(Entry("-"));
        menu.DrawItem(0, 0, NoHover, 319, WidgetRecorder.Colors(), recorder, recorder);
        // the middle row is 4 + ((12 - 4) >> 1) = 8; from the menu's left + 1 to its right edge, every second pixel
        Assert.Equal(["point 1,8 105", "point 3,8 105", "point 5,8 105", "point 7,8 105", "point 9,8 105"], recorder.Calls);
    }

    [Fact]
    public void ADashEntryIsShortLinesOnAWideScreen()
    {
        var recorder = new WidgetRecorder();
        var menu = MenuWith(Entry("-"));
        menu.DrawItem(0, 0, NoHover, 639, WidgetRecorder.Colors(), recorder, recorder);
        // the thickness is 2: steps of 4 from 1; the last line is cut at the right edge less one
        Assert.Equal(["line 1,8 2,8 105", "line 5,8 6,8 105", "line 9,8 9,8 105"], recorder.Calls);
    }

    [Fact]
    public void ADashEntryOfADisabledEntryUsesTheDisabledColour()
    {
        var recorder = new WidgetRecorder();
        var menu = MenuWith(Entry("-", flags: 4));
        menu.DrawItem(0, 0, NoHover, 319, WidgetRecorder.Colors(), recorder, recorder);
        Assert.All(recorder.Calls, call => Assert.EndsWith(" 106", call, StringComparison.Ordinal));
    }

    [Fact]
    public void ADashIsTextInAMenuWithThePlainFlag()
    {
        var recorder = new WidgetRecorder();
        var menu = MenuWith(Entry("-"), GuiMenu.PlainFlag);
        menu.DrawItem(0, 0, NoHover, 319, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal(["text 2,4 ink 253=105 \"-\""], recorder.Calls);
    }

    [Fact]
    public void ATextThatMerelyContainsADashIsText()
    {
        var recorder = new WidgetRecorder();
        var menu = MenuWith(Entry("A-B"));
        menu.DrawItem(0, 0, NoHover, 319, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal(["text 5,6 ink 253=105 \"A-B\""], recorder.Calls);
    }

    [Theory]
    [InlineData(0, 0)]   // the picture has 3 frames: mode 0 is frame 0
    [InlineData(1, 1)]
    [InlineData(3, 3)]   // 3 frames is not fewer than 3: frame 3
    [InlineData(4, 0)]   // fewer frames than the mode: frame 0
    public void ThePictureIsDrawnLastAtTheEntryCornerWithTheFrameOfTheMode(int mode, int frame)
    {
        var recorder = new WidgetRecorder { Frames = 3 };
        var menu = MenuWith(Entry("Pic", bitmapId: 9, bitmap: "pic"));
        menu.DrawItem(0, mode, NoHover, 319, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal(2, recorder.Calls.Count);
        Assert.Equal($"bitmap 2,4 mode 0 pic frame {frame}", recorder.Calls[1]);
    }

    [Fact]
    public void AnEntryWithoutTextStillDrawsItsPicture()
    {
        var recorder = new WidgetRecorder();
        var menu = MenuWith(Entry("", bitmapId: 9, bitmap: "pic"));
        menu.DrawItem(0, 0, NoHover, 319, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal(["bitmap 2,4 mode 0 pic frame 0"], recorder.Calls);
    }

    [Fact]
    public void APictureThatIsNotLoadedIsNotDrawn()
    {
        var recorder = new WidgetRecorder();
        var menu = MenuWith(Entry("Pic", bitmapId: 9));
        menu.DrawItem(0, 0, NoHover, 319, WidgetRecorder.Colors(), recorder, recorder);
        Assert.Equal(["text 5,6 ink 253=105 \"Pic\""], recorder.Calls);
    }
}
