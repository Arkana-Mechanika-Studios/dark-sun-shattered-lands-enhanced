using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The window routines of the GUI manager (src/DarkSun.Core/Frontend/GuiManager.Windows.cs): sub_364D8, sub_36F13, sub_36B46, sub_368F1, sub_36C65 and sub_36E4A.</summary>
public sealed class GuiManagerWindowTests
{
    private static GuiRectangle R(int left, int top, int right, int bottom) => new(left, top, right, bottom);

    private static GuiControlRecord Button(int id, string label = "OK") => new("BUTN", id, 5, 6, 30, 12, Label: label, LabelX: 8, LabelY: 9);

    [Fact]
    public void ShowingNoWindowAnswersMinusOne()
    {
        var rig = new ManagerRig();
        Assert.Equal(-1, rig.Manager.ShowWindow(null));
        Assert.Empty(rig.Log);
    }

    [Fact]
    public void AShownWindowBecomesTheActiveHeadWithStateEightAndTheDisplayIsExchanged()
    {
        var rig = new ManagerRig();
        var below = rig.AddWindow(0, 0, 50, 50);
        var window = rig.AddWindow(10, 20, 100, 50, flags: 0x23);
        Assert.Equal(0, rig.Manager.ShowWindow(window));
        Assert.Equal([window, below], rig.Windows.Windows);
        Assert.Same(window, rig.Windows.Active);
        Assert.Equal(0x28, window.Flags);                         // the low five bits become 8, the rest stays
        Assert.Equal("present", rig.Log[^1]);
        Assert.Equal("restore", rig.Log[^2]);
        Assert.Equal("cursor-draw-agree", rig.Log[^3]);
    }

    [Fact]
    public void TheContextIsSetToTheWindowBeforeTheClipsAreWorkedOutAndTheFrameIsDrawnInModeTwo()
    {
        var rig = new ManagerRig();
        var window = rig.AddWindow(10, 20, 100, 50);
        window.Body = window.Body with { DrawFlags = GuiControls.FrameFlag };
        rig.Manager.ShowWindow(window);
        Assert.Equal(["save", "load-clip", "origin 10,20", "origin 10,20", "load-clip", "cursor-erase-agree"], rig.Log[..6]);
        Assert.Equal("line 0,48 0,0 103", rig.Log[6]);           // the raised frame of the body: the left edge from the row above the bottom to the top, in colour 3
    }

    [Fact]
    public void WhileTheRedrawChainRunsTheWindowIsNotMovedToTheHead()
    {
        var rig = new ManagerRig();
        var first = rig.AddWindow(0, 0, 50, 50);
        var second = rig.AddWindow(0, 0, 50, 50);
        rig.Interaction.Flags = GuiInteraction.ChainRedrawFlag;
        rig.Manager.ShowWindow(second);
        Assert.Equal([first, second], rig.Windows.Windows);
        Assert.Same(second, rig.Windows.Active);
    }

    [Theory]
    [InlineData(0, 34)]           // centred: (99 - 0) >> 1 less half the width (6 * 5) >> 1
    [InlineData(2, 2)]            // flag 2: at the left margin
    [InlineData(8, 67)]           // flag 8: right edge 99 less the width and 2
    public void TheTitleIsDrawnTwoRowsDownInColourFiveWhereTheBodyFlagsPlaceIt(int bodyFlags, int expectedX)
    {
        var rig = new ManagerRig();
        var window = rig.AddWindow(0, 0, 100, 50);
        window.Title = "Hello";
        window.Body = window.Body with { Flags = (ushort)bodyFlags };
        rig.Manager.ShowWindow(window);
        Assert.Contains("font", rig.Log);
        Assert.Contains($"text {expectedX},2 ink 253=105 \"Hello\"", rig.Log);
    }

    [Fact]
    public void AWindowWithoutATitleDrawsNoText()
    {
        var rig = new ManagerRig();
        rig.Manager.ShowWindow(rig.AddWindow(0, 0, 100, 50));
        Assert.DoesNotContain(rig.Log, c => c.StartsWith("text", StringComparison.Ordinal));
    }

    [Fact]
    public void TheControlsAreDrawnByKindAndTheEntriesWithTheSkipFlagAreLeftOut()
    {
        var rig = new ManagerRig();
        var window = rig.AddWindow(0, 0, 100, 50, 0, Button(1, "One"), Button(2, "Two"));
        ManagerRig.ButtonEntry(window, 1);
        ManagerRig.ButtonEntry(window, 2).Flags = 0x8000;
        rig.Manager.ShowWindow(window);
        Assert.Contains("text 8,9 ink 253=105 \"One\"", rig.Log);
        Assert.DoesNotContain("text 8,9 ink 253=105 \"Two\"", rig.Log);
    }

    [Fact]
    public void AnAfpmControlIsDrawnThroughTheFrameRoutineAndAMenuIsOpened()
    {
        var rig = new ManagerRig();
        var afpm = new GuiControlRecord(GuiControlTag.Apfm, 3, 4, 5, 20, 10, DrawFlags: GuiControls.FrameFlag);
        var window = rig.AddWindow(0, 0, 100, 50, 0, afpm);
        window.Entries.Add(new GuiWindowEntry(GuiControlTag.Apfm, 3));
        var menu = new GuiMenu { Bounds = R(1, 1, 40, 12), Selected = -1 };
        menu.Add(new GuiMenuItem("File", R(2, 2, 30, 10)));
        window.Entries.Add(new GuiWindowEntry("MENU", 7) { Resource = menu });
        rig.Manager.ShowWindow(window);
        Assert.Contains("line 4,13 4,5 103", rig.Log);                                              // the bevel of the AFPM frame: the left edge from the row above the bottom
        Assert.Contains("text 5,4 ink 253=105 \"File\"", rig.Log);                                  // the menu entry (3 in from the entry's left, 2 down)
    }

    [Fact]
    public void ATextBoxEntryIsDrawn()
    {
        var rig = new ManagerRig();
        var (box, boxWindow) = GuiEboxDrawTests.Make("ab");
        boxWindow.Entries.Add(new GuiWindowEntry("EBOX", 1) { Resource = box });
        boxWindow.Body = new GuiControlRecord("WIND", 0, 0, 0, 100, 50);
        rig.Windows.Windows.Add(boxWindow);
        Assert.Equal(0, rig.Manager.ShowWindow(boxWindow));
        Assert.Contains("text 2,3 ink 253=105 \"ab\"", rig.Log);
    }

    [Fact]
    public void TheCallbackBeforeTheControlsCanAbortTheShowAndSoCanTheOneAfter()
    {
        var rig = new ManagerRig();
        var window = rig.AddWindow(0, 0, 100, 50, 0, Button(1));
        ManagerRig.ButtonEntry(window, 1);
        var calls = new List<string>();
        window.BeforeControlsCallback = _ => { calls.Add("before"); return 1; };
        window.AfterControlsCallback = _ => { calls.Add("after"); return 1; };
        Assert.Equal(-1, rig.Manager.ShowWindow(window));
        Assert.Equal(["before"], calls);
        Assert.DoesNotContain("present", rig.Log);
        window.BeforeControlsCallback = _ => 0;
        Assert.Equal(-1, rig.Manager.ShowWindow(window));
        Assert.Equal(["before", "after"], calls);
        Assert.DoesNotContain("present", rig.Log);
        Assert.Equal(1, rig.Log.Count(c => c == "restore"));       // only the button's own draw restores: the context of the window is left set
    }

    [Fact]
    public void TheRedrawChainShowsEveryVisibleWindowAndLeavesTheLastOneActive()
    {
        var rig = new ManagerRig();
        var top = rig.AddWindow(0, 0, 40, 40);
        var hidden = rig.AddWindow(0, 0, 40, 40, GuiOpenWindow.HiddenFlag);
        var bottom = rig.AddWindow(0, 0, 40, 40);
        Assert.Equal(0, rig.Manager.RedrawWindows());
        Assert.Equal(2, rig.Log.Count(c => c == "present"));
        Assert.Equal(GuiOpenWindow.HiddenFlag, hidden.Flags);
        Assert.Equal([top, hidden, bottom], rig.Windows.Windows);
        Assert.Same(bottom, rig.Windows.Active);
        Assert.Equal(0, rig.Interaction.Flags);
    }

    [Fact]
    public void AFailedShowEndsTheChainAndLeavesItsBitSet()
    {
        var rig = new ManagerRig();
        var first = rig.AddWindow(0, 0, 40, 40);
        rig.AddWindow(0, 0, 40, 40);
        first.BeforeControlsCallback = _ => 1;
        Assert.Equal(-1, rig.Manager.RedrawWindows());
        Assert.Equal(GuiInteraction.ChainRedrawFlag, rig.Interaction.Flags);
        Assert.DoesNotContain("present", rig.Log);
    }

    [Fact]
    public void RepaintingARegionRedrawsThroughItAndPutsTheDesktopBack()
    {
        var rig = new ManagerRig();
        var window = rig.AddWindow(0, 0, 100, 100);
        var region = new GuiRegion();
        region.SetToRectangle(R(10, 10, 19, 19));
        Assert.Equal(0, rig.Manager.RepaintRegion(region));
        Assert.Equal(1, rig.Log.Count(c => c == "present"));
        Assert.Equal([R(0, 0, 319, 199)], Enumerable.Range(0, rig.ClipState.Desktop.Count).Select(i => rig.ClipState.Desktop[i]).ToArray());
        // the clip of the window was cut to the region for the redraw, and put back at the end
        Assert.Equal([R(0, 0, 99, 99)], Enumerable.Range(0, window.Clip.Count).Select(i => window.Clip[i]).ToArray());
    }

    [Fact]
    public void AFailedRedrawLeavesTheDesktopAsTheRegion()
    {
        var rig = new ManagerRig();
        var window = rig.AddWindow(0, 0, 100, 100);
        window.BeforeControlsCallback = _ => 1;
        var region = new GuiRegion();
        region.SetToRectangle(R(10, 10, 19, 19));
        Assert.Equal(-1, rig.Manager.RepaintRegion(region));
        Assert.Equal(R(10, 10, 19, 19), rig.ClipState.Desktop[0]);
    }

    [Fact]
    public void ClosingNoWindowAnswersMinusOne()
    {
        Assert.Equal(-1, new ManagerRig().Manager.CloseWindow(null));
    }

    [Fact]
    public void ClosingAWindowUnlinksItAndForgetsItEverywhere()
    {
        var rig = new ManagerRig();
        var other = rig.AddWindow(0, 0, 40, 40);
        var window = rig.AddWindow(50, 50, 40, 40, GuiOpenWindow.SavedSurfaceFlag);
        window.SavedSurface = 9;
        rig.Windows.Windows.Reverse();                             // the window is the head
        rig.Windows.Active = window;
        rig.KeyTarget.Window = window;
        rig.Highlight.Box = new GuiEbox();
        rig.Highlight.Target = window;
        rig.Interaction.HitWindow = window;
        rig.Interaction.Target = new object();
        rig.Interaction.TargetTag = "BUTN";
        Assert.Equal(0, rig.Manager.CloseWindow(window));
        Assert.Equal([other], rig.Windows.Windows);
        Assert.Contains("delete 9", rig.Log);
        Assert.Null(rig.Windows.Active);
        Assert.Null(rig.KeyTarget.Window);
        Assert.Null(rig.Highlight.Box);
        Assert.Null(rig.Highlight.Target);
        Assert.Null(rig.Interaction.HitWindow);
        Assert.Null(rig.Interaction.Target);
        Assert.Null(rig.Interaction.TargetTag);
    }

    [Fact]
    public void ClosingAWindowInTheMiddleOfTheListUnlinksIt()
    {
        var rig = new ManagerRig();
        var first = rig.AddWindow(0, 0, 40, 40);
        var middle = rig.AddWindow(0, 0, 40, 40);
        var last = rig.AddWindow(0, 0, 40, 40);
        rig.Manager.CloseWindow(middle);
        Assert.Equal([first, last], rig.Windows.Windows);
        Assert.DoesNotContain(rig.Log, c => c.StartsWith("delete", StringComparison.Ordinal));
    }

    [Fact]
    public void ALoneWindowThatIsNotTheHeadIsNotUnlinked()
    {
        var rig = new ManagerRig();
        var inList = rig.AddWindow(0, 0, 40, 40);
        var stranger = new GuiOpenWindow(new GuiControls([]));
        rig.Manager.CloseWindow(stranger);
        Assert.Equal([inList], rig.Windows.Windows);
    }

    [Fact]
    public void ClosingLeavesTheOtherWindowsPointerCellsAndFreesThePicturesOfTheControls()
    {
        var rig = new ManagerRig();
        var button = Button(1) with { BitmapId = 1, Bitmap = "back", Icon = "icon", IconId = 3 };
        var window = rig.AddWindow(0, 0, 40, 40, 0, button);
        ManagerRig.ButtonEntry(window, 1);
        window.Body = window.Body with { Bitmap = "own", BitmapId = 4 };
        var other = rig.AddWindow(0, 0, 10, 10);
        rig.Interaction.HitWindow = other;
        rig.Interaction.TargetTag = "APFM";
        var released = new List<object>();
        Assert.Equal(0, rig.Manager.CloseWindow(window, released.Add));
        Assert.Equal(["back", "icon", "own"], released);
        Assert.Same(other, rig.Interaction.HitWindow);
        Assert.Equal("APFM", rig.Interaction.TargetTag);
    }

    [Fact]
    public void ClosingAMenuWindowFreesTheSubmenusAndATextBoxWindowDestroysTheBox()
    {
        var rig = new ManagerRig();
        var window = rig.AddWindow(0, 0, 40, 40);
        var menu = new GuiMenu { Selected = -1 };
        var sub = new GuiMenu();
        menu.Add(new GuiMenuItem("A", R(0, 0, 1, 1), SubmenuLink: 5, Submenu: sub));
        window.Entries.Add(new GuiWindowEntry("MENU", 1) { Resource = menu });
        var (box, boxWindow) = GuiEboxDrawTests.Make("x");
        window.Entries.Add(new GuiWindowEntry("EBOX", 2) { Resource = box });
        _ = boxWindow;
        window.Controls.Add(new GuiControlRecord("EBOX", 1, 0, 0, 10, 10));
        box.Window = window;
        box.ControlId = 1;
        Assert.Equal(0, rig.Manager.CloseWindow(window));
        Assert.True(sub.IsFreed);
        Assert.Equal(0, box.Text.Capacity);
    }

    [Fact]
    public void ActivatingTheWindowThatIsActiveOnlyClearsTheHiddenFlagAndSetsTheContext()
    {
        var rig = new ManagerRig();
        var window = rig.AddWindow(7, 8, 40, 40, GuiOpenWindow.HiddenFlag | 8);
        rig.Windows.Active = window;
        Assert.Equal(0, rig.Manager.ActivateWindow(window));
        Assert.Equal(8, window.Flags);
        Assert.Equal(["origin 7,8", "load-clip"], rig.Log);
    }

    [Fact]
    public void ActivatingANullWindowDeactivatesTheActiveOneAndEndsThere()
    {
        var rig = new ManagerRig();
        var window = rig.AddWindow(0, 0, 40, 40);
        rig.Windows.Active = window;
        Assert.Equal(0, rig.Manager.ActivateWindow(null));
        Assert.Null(rig.Windows.Active);
        Assert.Empty(rig.Log);
    }

    [Fact]
    public void ActivatingAnotherWindowDeactivatesThePreviousOnesBoxesAndMenus()
    {
        var rig = new ManagerRig();
        var previous = rig.AddWindow(0, 0, 40, 40);
        var next = rig.AddWindow(0, 0, 40, 40);
        var (box, _) = GuiEboxDrawTests.Make("x");
        box.Flags = GuiEbox.SelectableFlag | GuiEbox.ActiveFlag;
        (rig.Highlight.Mode, rig.Highlight.Box, rig.Highlight.Target) = (2, box, previous);
        previous.Entries.Add(new GuiWindowEntry("EBOX", 1) { Resource = box });
        var menu = new GuiMenu { Selected = -1 };
        previous.Entries.Add(new GuiWindowEntry("MENU", 2) { Resource = menu });
        rig.Windows.Active = previous;
        Assert.Equal(0, rig.Manager.ActivateWindow(next));
        Assert.Same(next, rig.Windows.Active);
        Assert.Equal(0, rig.Highlight.Mode);
        Assert.Equal(0, box.Flags & GuiEbox.ActiveFlag);
        Assert.Contains("cursor-erase-agree", rig.Log);
        Assert.Contains("cursor-draw-agree", rig.Log);
    }

    [Fact]
    public void ActivatingATextBoxWindowEndsTheHighlightOfItsBoxes()
    {
        var rig = new ManagerRig();
        var window = rig.AddWindow(0, 0, 40, 40);
        var (box, _) = GuiEboxDrawTests.Make("x");
        box.Flags = GuiEbox.SelectableFlag | GuiEbox.ActiveFlag;
        (rig.Highlight.Mode, rig.Highlight.Box, rig.Highlight.Target) = (2, box, window);
        window.Entries.Add(new GuiWindowEntry("EBOX", 1) { Resource = box });
        rig.Windows.Active = window;
        rig.Manager.ActivateWindow(window);
        Assert.Equal(0, rig.Highlight.Mode);
    }

    private static (GuiMenu Menu, GuiMenu Sub, ManagerRig Rig, GuiOpenWindow Window) OpenMenuRig()
    {
        var rig = new ManagerRig();
        var window = rig.AddWindow(10, 10, 100, 100);
        var menu = new GuiMenu { Bounds = R(0, 0, 40, 12), Selected = -1, Owner = window, Id = 1 };
        var sub = new GuiMenu { Bounds = R(41, 0, 80, 20), Selected = -1, Owner = menu, Root = menu, Id = 2 };
        sub.Add(new GuiMenuItem("Open", R(42, 1, 79, 9)));
        menu.Add(new GuiMenuItem("File", R(1, 1, 39, 9), SubmenuLink: 2, Submenu: sub));
        window.Entries.Add(new GuiWindowEntry("MENU", 1) { Resource = menu });
        rig.Windows.Active = window;
        return (menu, sub, rig, window);
    }

    [Fact]
    public void ActivatingWithAnOpenMenuTheFocusIsNotInClosesThatMenu()
    {
        var (menu, sub, rig, window) = OpenMenuRig();
        menu.Selected = 0;
        Assert.Equal(0, rig.Manager.ActivateWindow(window));
        Assert.Equal(-1, menu.Selected);
        _ = sub;
        Assert.Contains("cursor-erase-agree", rig.Log);
    }

    [Fact]
    public void ActivatingWithTheOpenEntryUnderThePointerClosesOnlyTheMenusBelowItsSubmenu()
    {
        var (menu, sub, rig, window) = OpenMenuRig();
        var deeper = new GuiMenu { Bounds = R(81, 0, 120, 20), Selected = -1, Owner = sub, Root = menu, Id = 3 };
        sub.Add(new GuiMenuItem("More", R(42, 10, 79, 18), SubmenuLink: 3, Submenu: deeper));
        menu.Selected = 0;
        sub.Selected = 1;
        rig.Interaction.Index = 0;
        Assert.Equal(0, rig.Manager.ActivateWindow(window));
        Assert.Equal(0, menu.Selected);              // the entry stays open
        Assert.Equal(-1, sub.Selected);              // its submenu's open entry is closed
    }

    [Fact]
    public void ActivatingWithAClosedMenuDoesNothingToIt()
    {
        var (menu, _, rig, window) = OpenMenuRig();
        Assert.Equal(0, rig.Manager.ActivateWindow(window));
        Assert.Equal(-1, menu.Selected);
        Assert.DoesNotContain("cursor-erase-agree", rig.Log);
    }

    [Fact]
    public void ActivatingWhenThePointerIsInASubmenuOfThatMenuLeavesItOpen()
    {
        var (menu, sub, rig, window) = OpenMenuRig();
        menu.Selected = 0;
        rig.Interaction.Target = sub;
        Assert.Equal(0, rig.Manager.ActivateWindow(window));
        Assert.Equal(0, menu.Selected);
    }

    [Fact]
    public void ActivatingWhenThePointerIsInASubmenuOfAnotherMenuClosesThisOne()
    {
        var (menu, _, rig, window) = OpenMenuRig();
        menu.Selected = 0;
        rig.Interaction.Target = new GuiMenu { Root = new GuiMenu() };
        rig.Manager.ActivateWindow(window);
        Assert.Equal(-1, menu.Selected);
    }

    [Fact]
    public void DeactivatingNothingDoesNothing()
    {
        var rig = new ManagerRig();
        Assert.Equal(0, rig.Manager.DeactivateWindow(null));
        Assert.Empty(rig.Log);
    }

    [Fact]
    public void DeactivatingClosesTheMenusOfTheActiveWindowOncePerMenuEntry()
    {
        var (menu, _, rig, window) = OpenMenuRig();
        menu.Selected = 0;
        window.Entries.Add(new GuiWindowEntry("MENU", 5) { Resource = new GuiMenu { Selected = -1 } });
        Assert.Equal(0, rig.Manager.DeactivateWindow(window));
        Assert.Equal(-1, menu.Selected);
        Assert.Equal(3, rig.Log.Count(c => c == "cursor-erase-agree"));     // one for each entry, and the redraw of the closed submenu shows the window
    }
}
