using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The window clip pass (src/DarkSun.Core/Frontend/GuiWindowClips.cs): sub_35ECE from its assembly.</summary>
public sealed class GuiWindowClipsTests
{
    private static GuiRectangle R(int left, int top, int right, int bottom) => new(left, top, right, bottom);

    private static GuiOpenWindow Window(int x, int y, GuiRectangle frame, ushort flags = 0) =>
        new(new GuiControls([])) { X = x, Y = y, Frame = frame, Flags = flags };

    private static GuiMenu Menu(GuiRectangle bounds)
    {
        var menu = new GuiMenu { Bounds = bounds, Selected = -1 };
        return menu;
    }

    private static GuiWindowEntry MenuEntry(GuiMenu menu, ushort flags = 0) => new("MENU", 1) { Resource = menu, Flags = flags };

    private static (GuiWindowClips Clips, GuiWindowList Windows, GuiClipState State, FakeDrawContext Context) Rig()
    {
        var windows = new GuiWindowList();
        var context = new FakeDrawContext([]);
        var state = new GuiClipState(context);
        state.Desktop.SetToRectangle(R(0, 0, 319, 199));
        return (new GuiWindowClips(windows, state, context), windows, state, context);
    }

    private static GuiRectangle[] Rectangles(GuiRegion region) => [.. Enumerable.Range(0, region.Count).Select(i => region[i])];

    [Fact]
    public void WithoutWindowsTheMenusRegionIsEmptyAndNothingIsSet()
    {
        var (clips, _, state, context) = Rig();
        state.MenuClip.SetToRectangle(R(1, 1, 2, 2));
        Assert.Equal(0, clips.Recompute(0));
        Assert.Equal(0, state.MenuClip.Count);
        Assert.Equal(0, context.Clip.Count);
    }

    [Fact]
    public void ALoneWindowShowsItsRectangleMovedByItsOriginAndBecomesTheDrawingContext()
    {
        var (clips, windows, _, context) = Rig();
        var window = Window(10, 20, R(0, 0, 99, 49));
        windows.Windows.Add(window);
        Assert.Equal(0, clips.Recompute(0));
        Assert.Equal([R(10, 20, 109, 69)], Rectangles(window.Clip));
        Assert.Equal(((short)10, (short)20), context.Origin);
        Assert.Equal([R(10, 20, 109, 69)], Rectangles(context.Clip));
    }

    [Fact]
    public void ALowerWindowShowsOnlyWhatTheWindowAboveLeavesAndTheContextKeepsTheTopOne()
    {
        var (clips, windows, _, context) = Rig();
        var top = Window(50, 0, R(0, 0, 99, 99));
        var below = Window(0, 0, R(0, 0, 149, 99));
        windows.Windows.AddRange([top, below]);
        clips.Recompute(0);
        Assert.Equal([R(50, 0, 149, 99)], Rectangles(top.Clip));
        Assert.Equal([R(0, 0, 49, 99)], Rectangles(below.Clip));
        Assert.Equal([R(50, 0, 149, 99)], Rectangles(context.Clip));
    }

    [Fact]
    public void AHiddenWindowIsLeftAloneAndTakesNothingOffTheOnesBelow()
    {
        var (clips, windows, _, _) = Rig();
        var hidden = Window(0, 0, R(0, 0, 99, 99), GuiOpenWindow.HiddenFlag);
        hidden.Clip.SetToRectangle(R(7, 7, 8, 8));
        var below = Window(0, 0, R(0, 0, 49, 49));
        windows.Windows.AddRange([hidden, below]);
        clips.Recompute(0);
        Assert.Equal([R(7, 7, 8, 8)], Rectangles(hidden.Clip));
        Assert.Equal([R(0, 0, 49, 49)], Rectangles(below.Clip));
    }

    [Fact]
    public void TheKeepFlagLeavesTheDrawingContextAlone()
    {
        var (clips, windows, _, context) = Rig();
        windows.Windows.Add(Window(10, 20, R(0, 0, 99, 49)));
        clips.Recompute(GuiWindowClips.KeepContextFlag);
        Assert.Equal(0, context.Clip.Count);
        Assert.Equal(((short)0, (short)0), context.Origin);
    }

    [Fact]
    public void TheOpenMenusOfTheTopWindowAreCutOutOfTheWindowsBelow()
    {
        var (clips, windows, state, _) = Rig();
        var top = Window(0, 0, R(0, 0, 99, 99));
        top.Entries.Add(MenuEntry(Menu(R(10, 0, 29, 9))));
        var below = Window(0, 0, R(0, 0, 99, 99));
        windows.Windows.AddRange([top, below]);
        windows.Active = top;
        clips.Recompute(0);
        Assert.Equal([R(10, 0, 29, 9)], Rectangles(state.MenuClip));
        // the top window is cut by the menus too: the menus' region is subtracted from the desktop before the windows
        Assert.False(top.Clip.Contains(15, 5));
        Assert.True(top.Clip.Contains(40, 5));
    }

    [Fact]
    public void ASubmenuOfTheOpenEntryAddsItsRectangleAndTheActiveWindowsOriginMovesThem()
    {
        var (clips, windows, state, _) = Rig();
        var parent = Menu(R(0, 0, 19, 9));
        var child = Menu(R(20, 0, 39, 9));
        parent.Add(new GuiMenuItem("x", R(0, 0, 19, 9), SubmenuLink: 5, Submenu: child));
        parent.Selected = 0;
        var top = Window(0, 0, R(0, 0, 99, 99));
        top.Entries.Add(MenuEntry(parent));
        windows.Windows.Add(top);
        windows.Active = Window(100, 50, default);
        clips.Recompute(0);
        Assert.Equal([R(100, 50, 119, 59), R(120, 50, 139, 59)], Rectangles(state.MenuClip));
    }

    [Fact]
    public void EntriesWithTheSkipFlagAndEntriesThatAreNotMenusAreIgnored()
    {
        var (clips, windows, state, _) = Rig();
        var top = Window(0, 0, R(0, 0, 99, 99));
        top.Entries.Add(MenuEntry(Menu(R(0, 0, 9, 9)), flags: 0x8000));
        top.Entries.Add(new GuiWindowEntry("BUTN", 2) { Resource = Menu(R(0, 0, 9, 9)) });
        windows.Windows.Add(top);
        windows.Active = top;
        clips.Recompute(0);
        Assert.Equal(0, state.MenuClip.Count);
    }

    [Fact]
    public void OnlyTheTopWindowsMenusCount()
    {
        var (clips, windows, state, _) = Rig();
        var top = Window(0, 0, R(0, 0, 9, 9));
        var below = Window(0, 0, R(0, 0, 99, 99));
        below.Entries.Add(MenuEntry(Menu(R(0, 0, 9, 9))));
        windows.Windows.AddRange([top, below]);
        windows.Active = top;
        clips.Recompute(0);
        Assert.Equal(0, state.MenuClip.Count);
    }

    [Fact]
    public void AMenusRegionThatLiesOutsideTheDesktopIsCutToIt()
    {
        var (clips, windows, state, _) = Rig();
        var top = Window(0, 0, R(0, 0, 99, 99));
        top.Entries.Add(MenuEntry(Menu(R(300, 190, 400, 250))));
        windows.Windows.Add(top);
        windows.Active = top;
        clips.Recompute(0);
        Assert.Equal([R(300, 190, 319, 199)], Rectangles(state.MenuClip));
    }
}
