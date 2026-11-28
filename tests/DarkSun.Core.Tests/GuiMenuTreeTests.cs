using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The menu tree walks (src/DarkSun.Core/Frontend/GuiMenus.Tree.cs): sub_37F0D, sub_37B4F and sub_37ACB from their assembly.</summary>
public sealed class GuiMenuTreeTests
{
    private static readonly GuiRectangle Box = new(0, 0, 10, 10);

    // root(id 1): "A"(command 10) with submenu S1(id 2): "B"(command 20) with submenu S2(id 3): "C"(command 30); and "D"(command 40) without a submenu
    private static (GuiMenu Root, GuiMenu S1, GuiMenu S2) Tree()
    {
        var s2 = new GuiMenu { Id = 3 };
        s2.Add(new GuiMenuItem("C", Box, CommandId: 30));
        var s1 = new GuiMenu { Id = 2 };
        s1.Add(new GuiMenuItem("B", Box, SubmenuLink: 1, Submenu: s2, CommandId: 20));
        var root = new GuiMenu { Id = 1 };
        root.Add(new GuiMenuItem("A", Box, SubmenuLink: 1, Submenu: s1, CommandId: 10));
        root.Add(new GuiMenuItem("D", Box, CommandId: 40));
        return (root, s1, s2);
    }

    [Fact]
    public void FreeingTheTreeFreesEverySubmenuButNotTheRoot()
    {
        var (root, s1, s2) = Tree();
        Assert.Equal(0, root.FreeSubmenus());
        Assert.True(s1.IsFreed);
        Assert.True(s2.IsFreed);
        Assert.False(root.IsFreed);
    }

    [Fact]
    public void FreeingAMenuWithoutSubmenusDoesNothing()
    {
        var menu = new GuiMenu();
        menu.Add(new GuiMenuItem("X", Box));
        Assert.Equal(0, menu.FreeSubmenus());
        Assert.Equal(0, new GuiMenu().FreeSubmenus());
    }

    [Fact]
    public void FreeingFollowsTheLinkNotTheSubmenuAlone()
    {
        // a submenu is freed only for an entry whose link (the dword at +0x12) is set
        var sub = new GuiMenu();
        var menu = new GuiMenu();
        menu.Add(new GuiMenuItem("X", Box, SubmenuLink: 0, Submenu: sub));
        menu.FreeSubmenus();
        Assert.False(sub.IsFreed);
    }

    [Fact]
    public void FreeingSkipsALinkWithoutASubmenu()
    {
        var menu = new GuiMenu();
        menu.Add(new GuiMenuItem("X", Box, SubmenuLink: 5));           // DIVERGENCE: the original would dereference a null pointer
        Assert.Equal(0, menu.FreeSubmenus());
    }

    [Fact]
    public void AnEntryIsFoundByItsCommandInThisMenuOnly()
    {
        var (root, _, _) = Tree();
        var item = root.FindItemByCommand(40, out var index);
        Assert.Equal("D", item!.Name);
        Assert.Equal(1, index);
        Assert.Equal("A", root.FindItemByCommand(10, out index)!.Name);
        Assert.Equal(0, index);
    }

    [Fact]
    public void ACommandOfASubmenuIsNotFoundFromTheParent()
    {
        var (root, _, _) = Tree();
        Assert.Null(root.FindItemByCommand(20, out var index));
        Assert.Equal(-1, index);
        Assert.Null(new GuiMenu().FindItemByCommand(0, out index));
        Assert.Equal(-1, index);
    }

    [Fact]
    public void TheFirstEntryWithTheCommandWins()
    {
        var menu = new GuiMenu();
        menu.Add(new GuiMenuItem("first", Box, CommandId: 7));
        menu.Add(new GuiMenuItem("second", Box, CommandId: 7));
        Assert.Equal("first", menu.FindItemByCommand(7, out var index)!.Name);
        Assert.Equal(0, index);
    }

    [Fact]
    public void AMenuIsFoundByIdAtAnyDepth()
    {
        var (root, s1, s2) = Tree();
        GuiMenu? found = null;
        Assert.Equal(0, root.FindById(1, ref found));
        Assert.Same(root, found);
        found = null;
        Assert.Equal(0, root.FindById(2, ref found));
        Assert.Same(s1, found);
        found = null;
        Assert.Equal(0, root.FindById(3, ref found));
        Assert.Same(s2, found);
    }

    [Fact]
    public void AnUnknownIdLeavesTheResultAsItWas()
    {
        var (root, _, _) = Tree();
        GuiMenu? found = null;
        Assert.Equal(0, root.FindById(99, ref found));
        Assert.Null(found);
        var other = new GuiMenu();
        found = other;
        // C: a result already stored ends the search after the first submenu has been searched
        Assert.Equal(0, root.FindById(99, ref found));
        Assert.Same(other, found);
    }

    [Fact]
    public void TheIdIsAWordComparedWithTheDword()
    {
        var menu = new GuiMenu { Id = 0x10005 };
        GuiMenu? found = null;
        menu.FindById(5, ref found);                         // the dword 0x10005 is not the word 5
        Assert.Null(found);
        menu.Id = 5;
        menu.FindById(5, ref found);
        Assert.Same(menu, found);
    }
}
