using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>Menu entries and the mouse hit test (src/DarkSun.Core/Frontend/GuiMenus.cs): sub_374EA and sub_3790A from their C and assembly.</summary>
public sealed class GuiMenuTests
{
    // a menu at (0,0)..(40,40) with entries at rows 0..9 and 10..19 (x 0..30), the window at (100,50)
    private static GuiMenu TwoEntries(GuiMenu? sub = null)
    {
        var menu = new GuiMenu { Bounds = new GuiRectangle(0, 0, 40, 40) };
        menu.Add(new GuiMenuItem("File", new GuiRectangle(0, 0, 30, 9), SubmenuLink: sub is null ? 0u : 1u, Submenu: sub));
        menu.Add(new GuiMenuItem("Line", new GuiRectangle(0, 10, 30, 19), Flags: GuiMenu.UnselectableFlag));
        return menu;
    }

    [Fact]
    public void AnEntryIsFoundByIndexAndItsNameIsCopiedUnlessTheModeIsOne()
    {
        var menu = TwoEntries();
        var item = menu.GetItem(1, 0, out var name);
        Assert.Equal("Line", item!.Name);
        Assert.Equal("Line", name);
        Assert.Same(item, menu.GetItem(1, 1, out name));
        Assert.Null(name);
    }

    [Fact]
    public void AnIndexBeyondTheEntriesIsNull()
    {
        var menu = TwoEntries();
        Assert.Null(menu.GetItem(2, 0, out var name));       // DIVERGENCE: the original returns the address after the last record
        Assert.Null(name);
        Assert.Null(menu.GetItem(3, 1, out _));
        Assert.Null(menu.GetItem(-1, 1, out _));             // unsigned: far beyond
    }

    [Fact]
    public void TheMouseInTheMenuRectangleReportsTheMenuWithoutAnEntry()
    {
        var menu = TwoEntries();
        GuiMenu? hit = null;
        Assert.Equal(0, menu.HitTest(100 + 35, 50 + 30, 100, 50, ref hit, out var index));
        Assert.Same(menu, hit);
        Assert.Equal(-1, index);
    }

    [Fact]
    public void TheMouseOutsideLeavesTheMenuOutputAsItWas()
    {
        var menu = TwoEntries();
        var other = new GuiMenu();
        GuiMenu? hit = other;
        Assert.Equal(0, menu.HitTest(0, 0, 100, 50, ref hit, out var index));
        Assert.Same(other, hit);
        Assert.Equal(-1, index);
    }

    [Fact]
    public void TheMouseOverAnEntryReportsItsIndexWithTheEdgesIncluded()
    {
        var menu = TwoEntries();
        GuiMenu? hit = null;
        menu.HitTest(100, 50, 100, 50, ref hit, out var index);                 // top left corner of entry 0
        Assert.Equal(0, index);
        menu.HitTest(100 + 30, 50 + 9, 100, 50, ref hit, out index);            // bottom right corner of entry 0
        Assert.Equal(0, index);
        Assert.Same(menu, hit);
    }

    [Fact]
    public void AnUnselectableEntryReportsMinusOneButStillTheMenu()
    {
        var menu = TwoEntries();
        GuiMenu? hit = null;
        menu.HitTest(100 + 5, 50 + 12, 100, 50, ref hit, out var index);
        Assert.Equal(-1, index);
        Assert.Same(menu, hit);
    }

    [Fact]
    public void TheOpenEntrysSubmenuIsSearchedAfterTheEntrysOwnRectangleFails()
    {
        var sub = new GuiMenu { Bounds = new GuiRectangle(50, 0, 90, 30) };
        sub.Add(new GuiMenuItem("Open", new GuiRectangle(50, 0, 90, 9)));
        sub.Add(new GuiMenuItem("Save", new GuiRectangle(50, 10, 90, 19)));
        var menu = TwoEntries(sub);
        menu.Selected = 0;
        GuiMenu? hit = null;
        Assert.Equal(0, menu.HitTest(100 + 60, 50 + 15, 100, 50, ref hit, out var index));
        Assert.Same(sub, hit);
        Assert.Equal(1, index);
    }

    [Fact]
    public void ASubmenuThatIsNotTheOpenEntrysIsNotSearched()
    {
        var sub = new GuiMenu { Bounds = new GuiRectangle(50, 0, 90, 30) };
        sub.Add(new GuiMenuItem("Open", new GuiRectangle(50, 0, 90, 9)));
        var menu = TwoEntries(sub);
        menu.Selected = 1;                                                       // entry 0 has the submenu, entry 1 is open
        GuiMenu? hit = null;
        menu.HitTest(100 + 60, 50 + 5, 100, 50, ref hit, out var index);
        Assert.Null(hit);
        Assert.Equal(-1, index);
    }

    [Fact]
    public void AnEntryWithAZeroLinkNeverDescends()
    {
        var sub = new GuiMenu { Bounds = new GuiRectangle(50, 0, 90, 30) };
        sub.Add(new GuiMenuItem("Open", new GuiRectangle(50, 0, 90, 9)));
        var menu = new GuiMenu { Bounds = new GuiRectangle(0, 0, 40, 40), Selected = 0 };
        menu.Add(new GuiMenuItem("File", new GuiRectangle(0, 0, 30, 9), SubmenuLink: 0, Submenu: sub));
        GuiMenu? hit = null;
        menu.HitTest(60, 5, 0, 0, ref hit, out _);
        Assert.Null(hit);
    }
}
