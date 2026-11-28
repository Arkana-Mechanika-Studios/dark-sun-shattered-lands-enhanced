using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The menu routines of the GUI manager (src/DarkSun.Core/Frontend/GuiManager.Menus.cs): sub_37059, sub_37595, sub_37A5F, sub_37FEF, sub_38186, sub_38303 and sub_383EF.</summary>
public sealed class GuiManagerMenuTests
{
    private static GuiRectangle R(int left, int top, int right, int bottom) => new(left, top, right, bottom);

    /// <summary>A window at (10, 10) with the menu "File" (entry "Open" opens the submenu, entry "Quit" sends the command 9) and the submenu "Open" (entry "New" sends 5, entry "More" opens a third menu).</summary>
    private sealed class MenuRig
    {
        public MenuRig()
        {
            Rig = new ManagerRig();
            Window = Rig.AddWindow(10, 10, 200, 100);
            Menu = new GuiMenu { Bounds = R(0, 0, 40, 30), Selected = -1, Owner = Window, Id = 1, Flags = GuiMenu.StackedFlag };
            Sub = new GuiMenu { Bounds = R(41, 0, 80, 30), Selected = -1, Owner = Menu, Root = Menu, Id = 2, Flags = GuiMenu.StackedFlag };
            Deeper = new GuiMenu { Bounds = R(81, 0, 120, 20), Selected = -1, Owner = Sub, Root = Menu, Id = 3, Flags = GuiMenu.StackedFlag };
            Menu.Add(new GuiMenuItem("Open", R(1, 1, 39, 9), SubmenuLink: 2, Submenu: Sub, CommandId: 7, Hotkey: (byte)'o'));
            Menu.Add(new GuiMenuItem("Quit", R(1, 10, 39, 18), CommandId: 9, Hotkey: (byte)'Q'));
            Sub.Add(new GuiMenuItem("New", R(42, 1, 79, 9), CommandId: 5, Hotkey: (byte)'n'));
            Sub.Add(new GuiMenuItem("More", R(42, 10, 79, 18), SubmenuLink: 3, Submenu: Deeper, CommandId: 6));
            Deeper.Add(new GuiMenuItem("Deep", R(82, 1, 119, 9), CommandId: 4, Hotkey: (byte)'d'));
            Window.Entries.Add(new GuiWindowEntry("MENU", 1) { Resource = Menu });
            Rig.Windows.Active = Window;
        }

        public ManagerRig Rig { get; }

        public GuiOpenWindow Window { get; }

        public GuiMenu Menu { get; }

        public GuiMenu Sub { get; }

        public GuiMenu Deeper { get; }

        public GuiManager Manager => Rig.Manager;

        public List<string> Log => Rig.Log;

        public GuiRectangle[] MenusRegion() => [.. Enumerable.Range(0, Rig.ClipState.MenuClip.Count).Select(i => Rig.ClipState.MenuClip[i])];
    }

    [Fact]
    public void TheChainRegionHoldsTheRectangleOfEveryOpenMenuMovedByTheActiveWindow()
    {
        var rig = new MenuRig();          // the window lists the menu: the clip pass at the end of the chain rebuilds the region from its open entries
        rig.Menu.Selected = 0;
        rig.Sub.Selected = 1;
        Assert.Equal(0, rig.Manager.ChainRedraw(rig.Menu));
        Assert.Equal([R(10, 10, 50, 40), R(51, 10, 90, 40), R(91, 10, 130, 30)], rig.MenusRegion());
    }

    [Fact]
    public void TheChainStopsAtTheFirstMenuWithNoOpenEntryAndOldRectanglesAreForgotten()
    {
        var rig = new MenuRig();
        rig.Rig.ClipState.MenuClip.SetToRectangle(R(1, 1, 2, 2));
        rig.Menu.Selected = 0;
        rig.Manager.ChainRedraw(rig.Menu);
        Assert.Equal([R(10, 10, 50, 40), R(51, 10, 90, 40)], rig.MenusRegion());
    }

    [Fact]
    public void AChainOfNoMenuEmptiesTheRegion()
    {
        var rig = new MenuRig();
        rig.Window.Entries.Clear();
        rig.Rig.ClipState.MenuClip.SetToRectangle(R(1, 1, 2, 2));
        Assert.Equal(0, rig.Manager.ChainRedraw(null));
        Assert.Empty(rig.MenusRegion());
    }

    [Fact]
    public void AChainOfSeventeenRectanglesFails()
    {
        var rig = new MenuRig();
        rig.Window.Entries.Clear();
        var menu = rig.Menu;
        for (var depth = 0; depth < 20; depth++)
        {
            var next = new GuiMenu { Bounds = R(depth * 2, 0, depth * 2 + 1, 5), Selected = -1 };
            menu.Add(new GuiMenuItem("x", R(0, 0, 1, 1), SubmenuLink: 1, Submenu: next));
            menu.Selected = menu.Items.Count - 1;
            menu = next;
        }
        Assert.Equal(-1, rig.Manager.ChainRedraw(rig.Menu));
    }

    [Fact]
    public void OpeningAMenuWhenNoMenuIsOpenWorksOutTheRegionAndDrawsTheFrameAndTheEntries()
    {
        var rig = new MenuRig();
        Assert.Equal(0, rig.Manager.OpenMenu(rig.Menu));
        Assert.Equal([R(10, 10, 50, 40)], rig.MenusRegion());
        // the raised frame of the menu rectangle under the menus' clip, then the entries
        Assert.Contains("line 0,29 0,0 103", rig.Log);
        Assert.Contains("text 4,3 ink 253=105 \"Open\"", rig.Log);
        Assert.Contains("text 4,12 ink 253=104 \"Q\"", rig.Log);                         // the hotkey is the first letter: it is drawn alone, in the selected colour
        Assert.Contains("text 10,12 ink 253=105 \"uit\"", rig.Log);
    }

    [Fact]
    public void OpeningAMenuWhileAnotherRegionIsInUseKeepsTheRegion()
    {
        var rig = new MenuRig();
        rig.Rig.ClipState.MenuClip.SetToRectangle(R(3, 3, 4, 4));
        rig.Manager.OpenMenu(rig.Menu);
        Assert.Equal([R(3, 3, 4, 4)], rig.MenusRegion());
    }

    [Fact]
    public void ClosingAllMenusOfAWindowClosesEachMenuEntryInTheOrderOfTheEntries()
    {
        var rig = new MenuRig();
        var second = new GuiMenu { Bounds = R(100, 0, 140, 20), Selected = -1, Owner = rig.Window };
        var third = new GuiMenu { Bounds = R(141, 0, 160, 20), Selected = -1, Owner = second, Root = second };
        second.Add(new GuiMenuItem("Y", R(101, 1, 139, 9), SubmenuLink: 3, Submenu: third));
        rig.Window.Entries.Add(new GuiWindowEntry("BUTN", 3));
        rig.Window.Entries.Add(new GuiWindowEntry("MENU", 2) { Resource = second });
        rig.Menu.Selected = 0;
        second.Selected = 0;
        Assert.Equal(0, rig.Manager.CloseAllMenus(rig.Window));
        Assert.Equal(-1, rig.Menu.Selected);
        Assert.Equal(-1, second.Selected);
    }

    [Fact]
    public void SelectingNoEntryDoesNothing()
    {
        var rig = new MenuRig();
        Assert.Equal(0, rig.Manager.SelectMenuItem(rig.Menu, -1));
        Assert.Empty(rig.Log);
        Assert.Equal(-1, rig.Menu.Selected);
    }

    [Fact]
    public void SelectingAnEntryWithASubmenuOpensItDrawsTheEntrySelectedAndAnswersTheCommand()
    {
        var rig = new MenuRig();
        Assert.Equal(7, rig.Manager.SelectMenuItem(rig.Menu, 0));
        Assert.Equal(0, rig.Menu.Selected);
        Assert.Same(rig.Menu, rig.Rig.Interaction.OpenRoot);
        Assert.Equal(1, rig.Rig.Interaction.MenuOpen);
        Assert.Equal("cursor-erase-agree", rig.Log[0]);
        Assert.Equal("cursor-draw-agree", rig.Log[^1]);
        Assert.Contains("text 4,3 ink 253=104 \"Open\"", rig.Log);          // the entry in the selected colour
        Assert.Contains("text 45,3 ink 253=105 \"New\"", rig.Log);          // the submenu's entries
        Assert.Equal([R(10, 10, 50, 40), R(51, 10, 90, 40)], rig.MenusRegion());      // the chain region includes the open submenu
    }

    [Fact]
    public void SelectingAnEntryWithNoSubmenuOfATopLevelMenuOnlyAnswersTheCommand()
    {
        var rig = new MenuRig();
        Assert.Equal(9, rig.Manager.SelectMenuItem(rig.Menu, 1));
        Assert.Equal(-1, rig.Menu.Selected);
        Assert.Equal(0, rig.Rig.Interaction.MenuOpen);
        Assert.Equal(["cursor-erase-agree", "cursor-draw-agree"], rig.Log);
    }

    [Fact]
    public void SelectingAnotherEntryClosesTheOpenChainFirst()
    {
        var rig = new MenuRig();
        rig.Manager.SelectMenuItem(rig.Menu, 0);
        rig.Manager.SelectMenuItem(rig.Sub, 1);
        Assert.Equal(1, rig.Sub.Selected);
        rig.Log.Clear();
        Assert.Equal(9, rig.Manager.SelectMenuItem(rig.Menu, 1));
        Assert.Equal(-1, rig.Menu.Selected);
        Assert.Equal(-1, rig.Sub.Selected);
        Assert.Equal(0, rig.Rig.Interaction.MenuOpen);
    }

    [Fact]
    public void SelectingTheOpenEntryAgainClosesTheMenusBelowItsSubmenuOnly()
    {
        var rig = new MenuRig();
        rig.Manager.SelectMenuItem(rig.Menu, 0);
        rig.Manager.SelectMenuItem(rig.Sub, 1);
        Assert.Equal(7, rig.Manager.SelectMenuItem(rig.Menu, 0));
        Assert.Equal(0, rig.Menu.Selected);
        Assert.Equal(-1, rig.Sub.Selected);
    }

    [Fact]
    public void SelectingAnEntryOfASubmenuClosesTheChainAboveWhenTheEntryDoesNotKeepThePointer()
    {
        var rig = new MenuRig();
        rig.Manager.SelectMenuItem(rig.Menu, 0);
        rig.Rig.Interaction.Target = rig.Sub;
        Assert.Equal(5, rig.Manager.SelectMenuItem(rig.Sub, 0));
        Assert.Equal(-1, rig.Menu.Selected);                 // the root chain is closed
        Assert.Null(rig.Rig.Interaction.Target);
    }

    [Fact]
    public void AnEntryWithFlagOneKeepsThePointerAndFlagTwoClosesOnlyTheParent()
    {
        var rig = new MenuRig();
        rig.Sub.Add(new GuiMenuItem("Keep", R(42, 20, 79, 28), CommandId: 11, Flags: 1));
        rig.Sub.Add(new GuiMenuItem("Parent", R(42, 30, 79, 38), CommandId: 12, Flags: 2));
        rig.Manager.SelectMenuItem(rig.Menu, 0);
        rig.Rig.Interaction.Target = rig.Sub;
        Assert.Equal(11, rig.Manager.SelectMenuItem(rig.Sub, 2));
        Assert.Equal(0, rig.Menu.Selected);                  // nothing closed
        Assert.Same(rig.Sub, rig.Rig.Interaction.Target);
        Assert.Equal(12, rig.Manager.SelectMenuItem(rig.Sub, 3));
        Assert.Equal(-1, rig.Menu.Selected);                 // the owner of the submenu (the top menu) was closed
    }

    [Fact]
    public void ClosingTheSubmenusOfAMenuResetsEachParentsEntryRepaintsTheirPlaceAndDrawsTheEntryNormally()
    {
        var rig = new MenuRig();
        rig.Manager.SelectMenuItem(rig.Menu, 0);
        rig.Manager.SelectMenuItem(rig.Sub, 1);
        rig.Log.Clear();
        Assert.Equal(0, rig.Manager.CloseMenu(rig.Menu));
        Assert.Equal(-1, rig.Menu.Selected);
        Assert.Equal(-1, rig.Sub.Selected);
        Assert.Equal(0, rig.Rig.Interaction.MenuOpen);
        Assert.Equal(2, rig.Log.Count(c => c == "present"));                // one repaint of the windows for each closed submenu
        Assert.Contains("text 4,3 ink 253=105 \"Open\"", rig.Log);          // the entry that was open, in the normal colour
        Assert.Equal(0, rig.Rig.Interaction.Flags);                         // the closing bit is cleared
    }

    [Fact]
    public void TheEntryIsNotDrawnAgainWhenThePointerIsOnIt()
    {
        const string normal = "text 4,3 ink 253=105 \"Open\"";
        int Drawn(bool pointerOnIt)
        {
            var rig = new MenuRig();
            rig.Manager.SelectMenuItem(rig.Menu, 0);
            if (pointerOnIt)
            {
                rig.Rig.Interaction.Target = rig.Menu;
                rig.Rig.Interaction.Index = 0;
            }
            rig.Log.Clear();
            rig.Manager.CloseMenu(rig.Menu);
            return rig.Log.Count(c => c == normal);
        }
        // the repaint of the windows draws the entry once (the window lists the menu); the close draws it once more unless the pointer is on it
        Assert.Equal(2, Drawn(false));
        Assert.Equal(1, Drawn(true));
    }

    [Fact]
    public void ClosingAMenuWithNothingOpenOnlyWorksOutTheClipsAndClearsTheOpenWordForATopLevelMenu()
    {
        var rig = new MenuRig();
        rig.Rig.Interaction.MenuOpen = 1;
        Assert.Equal(0, rig.Manager.CloseMenu(rig.Menu));
        Assert.Equal(0, rig.Rig.Interaction.MenuOpen);
        rig.Rig.Interaction.MenuOpen = 1;
        rig.Manager.CloseMenu(rig.Sub);
        Assert.Equal(1, rig.Rig.Interaction.MenuOpen);                      // a submenu leaves it
        Assert.DoesNotContain("present", rig.Log);
    }

    private static GuiMessage Key(char key) => GuiMessage.KeyPressed(key);

    [Fact]
    public void AHotkeyOfAnEntrySelectsItWritesTheCommandAndRecordsTheWindow()
    {
        var rig = new MenuRig();
        Assert.True(rig.Manager.FindMenuHotkey(rig.Window, rig.Menu, Key('q'), out var result));      // case-folded on both sides
        Assert.Equal(9, result[1]);
        Assert.Equal('q', (char)result[6]);
        Assert.Same(rig.Window, rig.Rig.KeyTarget.Window);
    }

    [Fact]
    public void AHotkeyOfAnEntryWithASubmenuOpensItBeforeTheMessageIsWritten()
    {
        var rig = new MenuRig();
        Assert.True(rig.Manager.FindMenuHotkey(rig.Window, rig.Menu, Key('O'), out var result));
        Assert.Equal(7, result[1]);
        Assert.Equal(0, rig.Menu.Selected);
    }

    [Fact]
    public void WithAnEntryOpenTheSearchGoesIntoItsSubmenuOnly()
    {
        var rig = new MenuRig();
        rig.Manager.SelectMenuItem(rig.Menu, 0);
        Assert.False(rig.Manager.FindMenuHotkey(rig.Window, rig.Menu, Key('q'), out var result));     // the top menu's own hotkeys are not looked at
        Assert.Equal(Key('q'), result);
        Assert.True(rig.Manager.FindMenuHotkey(rig.Window, rig.Menu, Key('n'), out result));
        Assert.Equal(5, result[1]);
    }

    [Fact]
    public void AnEntryWithoutAHotkeyNeverMatchesAndNeitherDoesAKeyOfZero()
    {
        var rig = new MenuRig();
        Assert.False(rig.Manager.FindMenuHotkey(rig.Window, rig.Menu, Key('\0'), out _));
        Assert.False(rig.Manager.FindMenuHotkey(rig.Window, rig.Sub, Key('m'), out _));
    }

    [Fact]
    public void TheWindowSearchVisitsTheMenuEntriesInOrder()
    {
        var rig = new MenuRig();
        var second = new GuiMenu { Bounds = R(100, 0, 140, 20), Selected = -1, Owner = rig.Window };
        second.Add(new GuiMenuItem("Help", R(101, 1, 139, 9), CommandId: 21, Hotkey: (byte)'h'));
        rig.Window.Entries.Add(new GuiWindowEntry("MENU", 2) { Resource = second });
        Assert.True(rig.Manager.FindWindowMenuHotkey(rig.Window, Key('H'), out var result));
        Assert.Equal(21, result[1]);
        Assert.False(rig.Manager.FindWindowMenuHotkey(rig.Window, Key('z'), out result));
        Assert.Equal(Key('z'), result);
    }
}
