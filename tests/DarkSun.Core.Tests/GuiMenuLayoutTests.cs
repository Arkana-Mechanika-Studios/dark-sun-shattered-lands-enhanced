using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The menu layout and the picture pass (src/DarkSun.Core/Frontend/GuiMenus.Layout.cs): sub_3711C and sub_37F78 from their assembly.</summary>
public sealed class GuiMenuLayoutTests
{
    // a font whose glyphs are 6 wide (the widest 7) and 8 high; the pictures by name with their sizes
    internal sealed class Rig : IGuiMenuMetrics, IGuiResources
    {
        public Dictionary<string, (int Width, int Height)> Icons { get; } = new() { ["pencil"] = (16, 12) };

        public Dictionary<uint, GuiMenu> Menus { get; } = [];

        public Dictionary<uint, string> IconIds { get; } = new() { [9] = "pencil" };

        public List<string> Calls { get; } = [];

        public int GateAnswer { get; set; }

        public int FontHeight => 8;

        public int GlyphWidth(sbyte character) => 6;

        public int TextWidth(ReadOnlySpan<byte> text) => 6 * text.Length;

        public int MaxGlyphWidth() => 7;

        public int BitmapWidth(object bitmap, uint frame) => Icons[(string)bitmap].Width;

        public int BitmapHeight(object bitmap, uint frame) => Icons[(string)bitmap].Height;

        public object? LoadBitmap(string tag, uint id)
        {
            Calls.Add($"load {tag}#{id}");
            return IconIds.TryGetValue(id, out var name) ? name : null;
        }

        public GuiMenu? LoadMenu(uint id)
        {
            Calls.Add($"menu {id}");
            return Menus.GetValueOrDefault(id);
        }

        public int Prepare(object bitmap)
        {
            Calls.Add($"prepare {bitmap}");
            return GateAnswer;
        }
    }

    private static GuiMenu Menu(ushort flags, params GuiMenuItem[] items)
    {
        var menu = new GuiMenu { Flags = flags };
        foreach (var item in items)
        {
            menu.Add(item);
        }
        return menu;
    }

    private static GuiMenuItem Item(string name, uint submenu = 0, uint icon = 0) => new(name, default, SubmenuLink: submenu, BitmapId: icon);

    [Fact]
    public void AStackedMenuSizesItselfFromItsEntriesAndTheEntriesFillIt()
    {
        var window = new object();
        var menu = Menu(GuiMenu.StackedFlag, Item("Open"), Item("Save as"));
        Assert.Equal(0, menu.Layout(window, 10, 20, -1, -1, new Rig(), new Rig(), new GuiErrorState()));
        // x 13, y 22; widths 24 and 42, heights 8 and a 2-row gap; right 10 + 42 + 6, bottom 20 + 20 + 4
        Assert.Equal(new GuiRectangle(10, 20, 58, 44), menu.Bounds);
        // the second pass: left 11, right 57, the first entry's top at menu top + 1, the second below the first, the last one down to the bottom edge - 1
        Assert.Equal(new GuiRectangle(11, 21, 57, 30), menu.Items[0].Bounds);
        Assert.Equal(new GuiRectangle(11, 31, 57, 43), menu.Items[1].Bounds);
        Assert.Same(window, menu.Owner);
        Assert.Null(menu.Root);
    }

    [Fact]
    public void AnEdgeThatIsGivenIsKeptAndTheOtherIsSized()
    {
        var menu = Menu(GuiMenu.StackedFlag, Item("Open"));
        menu.Layout(null, 0, 0, 100, -1, new Rig(), new Rig(), new GuiErrorState());
        Assert.Equal(new GuiRectangle(0, 0, 100, 0 + 10 + 4), menu.Bounds);
        var other = Menu(GuiMenu.StackedFlag, Item("Open"));
        other.Layout(null, 0, 0, -1, 50, new Rig(), new Rig(), new GuiErrorState());
        Assert.Equal(new GuiRectangle(0, 0, 24 + 6, 50), other.Bounds);
    }

    [Fact]
    public void ABarRunsItsEntriesLeftToRightWithAGapOfThreeSpacesAndPutsSubmenusBelow()
    {
        var rig = new Rig();
        var drop = Menu(GuiMenu.StackedFlag, Item("New"));
        rig.Menus[5] = drop;
        var bar = Menu(GuiMenu.PlainFlag, Item("File", submenu: 5), Item("Edit"));
        var window = new object();
        Assert.Equal(0, bar.Layout(window, 0, 0, 319, 9, rig, rig, new GuiErrorState()));
        // the gap is 3 * 6; File at x 3, 24 wide; Edit at 3 + 24 + 18; the bar's rectangle is as given and its entries keep the first pass's rectangles
        Assert.Equal(new GuiRectangle(0, 0, 319, 9), bar.Bounds);
        Assert.Equal(new GuiRectangle(3, 2, 27, 10), bar.Items[0].Bounds);
        Assert.Equal(new GuiRectangle(45, 2, 69, 10), bar.Items[1].Bounds);
        // the submenu is laid out at File's left edge, one row below the bar, and is linked to the bar
        Assert.Same(drop, bar.Items[0].Submenu);
        Assert.Equal(new GuiRectangle(3, 10, 3 + 18 + 6, 10 + 10 + 4), drop.Bounds);
        Assert.Same(bar, drop.Owner);
        Assert.Same(bar, drop.Root);
        Assert.Same(window, bar.Owner);
        Assert.Equal(["menu 5"], rig.Calls);
    }

    [Fact]
    public void ASubmenuOfAMenuWithoutThePlainFlagOpensToTheRightOfItAtTheEntrysTop()
    {
        var rig = new Rig();
        var inner = Menu(GuiMenu.StackedFlag, Item("Deep"));
        var middle = Menu(GuiMenu.StackedFlag, Item("More", submenu: 2));
        rig.Menus[2] = inner;
        var top = Menu(GuiMenu.StackedFlag, Item("Open"), Item("Rest", submenu: 1));
        rig.Menus[1] = middle;
        Assert.Equal(0, top.Layout(null, 0, 0, -1, -1, rig, rig, new GuiErrorState()));
        // top: right 0 + 24 + 6 = 30 ("Rest" is 24 wide, "Open" too); the second entry's first-pass top is 2 + 10 = 12
        Assert.Equal(30, top.Bounds.Right);
        Assert.Equal(new GuiRectangle(31, 12, 31 + 24 + 6, 12 + 10 + 4), middle.Bounds);
        Assert.Same(top, middle.Owner);
        Assert.Same(top, middle.Root);
        // the grandchild hangs from the middle menu and its root is the top menu (the middle menu has an owner)
        Assert.Same(middle, inner.Owner);
        Assert.Same(top, inner.Root);
        Assert.Equal(["menu 1", "menu 2"], rig.Calls);
    }

    [Fact]
    public void APictureAddsItsSizeToTheEntryAndIsStoredInTheRecord()
    {
        var rig = new Rig();
        var menu = Menu(GuiMenu.StackedFlag, Item("Ab", icon: 9));
        Assert.Equal(0, menu.Layout(null, 0, 0, -1, -1, rig, rig, new GuiErrorState()));
        // width 12 + 16, height 8 + 12
        Assert.Equal("pencil", menu.Items[0].Bitmap);
        Assert.Equal(28 + 6, menu.Bounds.Right);
        Assert.Equal(20 + 2 + 4, menu.Bounds.Bottom);
        Assert.Equal(["load ICON#9", "prepare pencil"], rig.Calls);
    }

    [Fact]
    public void APictureThatDoesNotLoadIsReportedAndStopsTheLayout()
    {
        var rig = new Rig();
        rig.IconIds.Clear();
        var errors = new GuiErrorState { Code = 3 };
        var menu = Menu(GuiMenu.StackedFlag, Item("Ab", icon: 70000));
        Assert.Equal(-1, menu.Layout(null, 4, 6, -1, -1, rig, rig, errors));
        Assert.Equal("ICON 4464", errors.Message);                       // %u of the dword prints its low 16 bits
        Assert.Equal(3, errors.Code);                                      // the code word is not touched
        Assert.Equal(new GuiRectangle(7, 8, 0, 0), menu.Items[0].Bounds);  // left and top were stored before the picture was looked at
        Assert.Null(menu.Items[0].Bitmap);
        Assert.Null(menu.Owner);
    }

    [Fact]
    public void AGateThatRefusesAPictureStopsTheLayout()
    {
        var rig = new Rig { GateAnswer = -1 };
        var menu = Menu(GuiMenu.StackedFlag, Item("Ab", icon: 9));
        Assert.Equal(-1, menu.Layout(null, 0, 0, -1, -1, rig, rig, new GuiErrorState()));
        Assert.Equal("pencil", menu.Items[0].Bitmap);
    }

    [Fact]
    public void ASubmenuThatDoesNotLoadIsReportedAndStopsTheLayout()
    {
        var rig = new Rig();
        var errors = new GuiErrorState();
        var menu = Menu(GuiMenu.StackedFlag, Item("File", submenu: 5));
        Assert.Equal(-1, menu.Layout(new object(), 0, 0, -1, -1, rig, rig, errors));
        Assert.Equal("MENU 5", errors.Message);
        Assert.Null(menu.Owner);
    }

    [Fact]
    public void AFailingSubmenuLayoutFailsTheMenu()
    {
        var rig = new Rig();
        rig.Menus[5] = Menu(GuiMenu.StackedFlag, Item("Broken", icon: 1234));
        var menu = Menu(GuiMenu.StackedFlag, Item("File", submenu: 5));
        Assert.Equal(-1, menu.Layout(null, 0, 0, -1, -1, rig, rig, new GuiErrorState()));
    }

    [Fact]
    public void AUniformWidthMenuMakesEveryNamedEntryTheWidestGlyphTimesTheCount()
    {
        var menu = Menu(GuiMenu.StackedFlag | GuiMenu.UniformWidthFlag, Item("A"), Item(""), Item("Longer name"));
        menu.EntryWidthChars = 5;
        menu.Layout(null, 0, 0, -1, -1, new Rig(), new Rig(), new GuiErrorState());
        // 7 * 5 = 35 for the named entries; the empty one has no width and no height (and no gap rows beyond the 2)
        Assert.Equal(35 + 6, menu.Bounds.Right);
        Assert.Equal(10 + 2 + 10 + 4, menu.Bounds.Bottom);
        Assert.Equal(new GuiRectangle(1, 1, 40, 10), menu.Items[0].Bounds);
        Assert.Equal(new GuiRectangle(1, 11, 40, 12), menu.Items[1].Bounds);
        Assert.Equal(new GuiRectangle(1, 13, 40, 25), menu.Items[2].Bounds);
    }

    [Fact]
    public void ANameEndsAtItsFirstNul()
    {
        var menu = Menu(GuiMenu.StackedFlag, Item("Ab\0cdef"));
        menu.Layout(null, 0, 0, -1, -1, new Rig(), new Rig(), new GuiErrorState());
        Assert.Equal(12 + 6, menu.Bounds.Right);
    }

    [Fact]
    public void AnEmptyMenuIsOnlyGivenItsEdgesAndItsOwner()
    {
        var window = new object();
        var menu = new GuiMenu();
        Assert.Equal(0, menu.Layout(window, 1, 2, -1, -1, new Rig(), new Rig(), new GuiErrorState()));
        Assert.Equal(new GuiRectangle(1, 2, 1 + 6, 2 + 4), menu.Bounds);
        Assert.Same(window, menu.Owner);
    }

    [Fact]
    public void AnOwnerThatIsSetIsKept()
    {
        var first = new object();
        var menu = new GuiMenu { Owner = first };
        menu.Layout(new object(), 0, 0, 5, 5, new Rig(), new Rig(), new GuiErrorState());
        Assert.Same(first, menu.Owner);
    }

    [Fact]
    public void TheEdgesAreSixteenBitWords()
    {
        var menu = Menu(GuiMenu.StackedFlag, Item("A"));
        menu.Layout(null, 0x10001, 2, -1, -1, new Rig(), new Rig(), new GuiErrorState());
        Assert.Equal(1, menu.Bounds.Left);
    }

    [Fact]
    public void ThePicturePassGivesEveryPictureTheGateInTheMenuAndItsSubmenus()
    {
        var rig = new Rig();
        var inner = Menu(0, new GuiMenuItem("In", default, Bitmap: "inner"));
        var menu = Menu(0,
            new GuiMenuItem("One", default, Bitmap: "one"),
            new GuiMenuItem("Two", default),
            new GuiMenuItem("Three", default, SubmenuLink: 4, Submenu: inner, Bitmap: "three"),
            new GuiMenuItem("Four", default, SubmenuLink: 4));      // a link without a submenu is skipped
        Assert.Equal(0, menu.PrepareBitmaps(rig));
        Assert.Equal(["prepare one", "prepare three", "prepare inner"], rig.Calls);
    }

    [Fact]
    public void ARefusingGateEndsThePicturePassWithMinusOne()
    {
        var rig = new Rig { GateAnswer = 1 };
        var menu = Menu(0, new GuiMenuItem("One", default, Bitmap: "one"), new GuiMenuItem("Two", default, Bitmap: "two"));
        Assert.Equal(-1, menu.PrepareBitmaps(rig));
        Assert.Equal(["prepare one"], rig.Calls);
        var nested = Menu(0, new GuiMenuItem("Top", default, SubmenuLink: 1, Submenu: menu));
        rig.Calls.Clear();
        Assert.Equal(-1, nested.PrepareBitmaps(rig));
    }
}
