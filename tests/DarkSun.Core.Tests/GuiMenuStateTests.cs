using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The menu entry state routine and the lookup of a menu in a window (src/DarkSun.Core/Frontend/GuiMenus.State.cs): sub_37C5D and the MENU branch of sub_357AE from their assembly.</summary>
public sealed class GuiMenuStateTests
{
    private static GuiRectangle R(int left, int top, int right, int bottom) => new(left, top, right, bottom);

    private static GuiMenuItem Item(string name, ushort command, GuiMenu? submenu = null, ushort flags = 0) =>
        new(name, R(0, command * 10, 40, command * 10 + 9), flags, SubmenuLink: submenu is null ? 0u : 5u, Submenu: submenu, CommandId: command);

    private sealed class Rig
    {
        public Rig()
        {
            Draw = new DrawRig();
            Clips = new GuiClipState(Draw.Context);
            Child = new GuiMenu { Id = 7 };
            Child.Add(Item("Sub", 31));
            Top = new GuiMenu { Id = 3 };
            Top.Add(Item("Open", 1));
            Top.Add(Item("More", 2, Child));
            Window = new GuiOpenWindow(new GuiControls([]));
            Window.Entries.Add(new GuiWindowEntry("MENU", 1) { Resource = Top });
            Child.Root = Top;
            Child.Owner = Top;
            Top.Owner = Window;
            Errors = new GuiErrorState();
        }

        public DrawRig Draw { get; }

        public GuiClipState Clips { get; }

        public GuiMenu Top { get; }

        public GuiMenu Child { get; }

        public GuiOpenWindow Window { get; }

        public GuiErrorState Errors { get; }

        public int Set(int menuId, int command, int operation, GuiMenuHover hover = default) =>
            GuiMenu.SetItemState(Window, menuId, command, operation, hover, 320, Draw.Services, Clips, Errors);
    }

    [Fact]
    public void AMenuIsFoundByTheIdOfItsEntryOrOfAMenuBelowIt()
    {
        var rig = new Rig();
        Assert.Same(rig.Top, rig.Window.FindMenu(1, rig.Errors));       // the entry's id
        Assert.Same(rig.Child, rig.Window.FindMenu(7, rig.Errors));     // the submenu's own id
        Assert.Equal(0, rig.Errors.Code);
    }

    [Fact]
    public void AMissingMenuLeavesTheMissingControlErrorWithTheTagAndTheId()
    {
        var rig = new Rig();
        Assert.Null(rig.Window.FindMenu(99, rig.Errors));
        Assert.Equal(GuiErrorState.MissingControlCode, rig.Errors.Code);
        Assert.Equal("MENU 99", rig.Errors.Message);
    }

    [Fact]
    public void OnlyMenuEntriesAreSearchedAndTheIdIsAWord()
    {
        var rig = new Rig();
        rig.Window.Entries.Insert(0, new GuiWindowEntry("BUTN", 5));
        Assert.Same(rig.Top, rig.Window.FindMenu(0x10001, rig.Errors));
        Assert.Null(rig.Window.FindMenu(5, new GuiErrorState()));
    }

    [Fact]
    public void DisablingAnEntrySetsItsFlagAndDrawsItInTheDisabledInkInModeTwo()
    {
        var rig = new Rig();
        Assert.Equal(0, rig.Set(1, 1, GuiMenu.DisableOperation));
        Assert.Equal((ushort)4, rig.Top.Items[0].Flags);
        // the cursor is hidden, the state set aside and the clip list made the menus' region; the entry (the first, at row 10) is drawn in the disabled ink; then everything is put back
        Assert.Equal(
        [
            "cursor-erase-agree", "store-clip", "load-clip",
            "text 3,12 ink 253=106 \"Open\"",
            "origin 0,0", "load-clip", "cursor-draw-agree",
        ], rig.Draw.Log);
    }

    [Fact]
    public void EnablingAnEntryClearsItsFlag()
    {
        var rig = new Rig();
        rig.Set(1, 1, GuiMenu.DisableOperation);
        rig.Draw.Log.Clear();
        Assert.Equal(0, rig.Set(1, 1, GuiMenu.EnableOperation));
        Assert.Equal((ushort)0, rig.Top.Items[0].Flags);
        Assert.Contains("text 3,12 ink 253=105 \"Open\"", rig.Draw.Log);
    }

    [Fact]
    public void TheEntryUnderTheMouseIsDrawnSelectedAfterTheEnableAndTheKeepOperation()
    {
        var rig = new Rig();
        var hover = new GuiMenuHover(rig.Top, 0, 1);
        rig.Set(1, 1, GuiMenu.EnableOperation, hover);
        Assert.Contains("text 3,12 ink 253=104 \"Open\"", rig.Draw.Log);
        rig.Draw.Log.Clear();
        rig.Set(1, 1, 0, hover);
        Assert.Contains("text 3,12 ink 253=104 \"Open\"", rig.Draw.Log);
        rig.Draw.Log.Clear();
        rig.Set(1, 1, 0, new GuiMenuHover(rig.Top, 1, 1));       // another entry is under the mouse
        Assert.Contains("text 3,12 ink 253=105 \"Open\"", rig.Draw.Log);
    }

    [Fact]
    public void AnUnknownOperationLeavesTheErrorCodeAndChangesNothing()
    {
        var rig = new Rig();
        Assert.Equal(-1, rig.Set(1, 1, 3));
        Assert.Equal(GuiMenu.BadOperationCode, rig.Errors.Code);
        Assert.Equal((ushort)0, rig.Top.Items[0].Flags);
        Assert.Empty(rig.Draw.Log);
    }

    [Fact]
    public void AMissingMenuOrEntryAnswersMinusOne()
    {
        var rig = new Rig();
        Assert.Equal(-1, rig.Set(99, 1, 1));
        Assert.Equal(-1, rig.Set(1, 99, 1));
        Assert.Empty(rig.Draw.Log);
    }

    [Fact]
    public void ASubmenuIsDrawnOnlyWhileItIsTheOpenSubmenuOfTheMenuAbove()
    {
        var rig = new Rig();
        rig.Top.Selected = -1;
        Assert.Equal(0, rig.Set(7, 31, GuiMenu.DisableOperation));            // nothing open above: the flag changes, nothing is drawn
        Assert.Equal((ushort)4, rig.Child.Items[0].Flags);
        Assert.Empty(rig.Draw.Log);
        rig.Top.Selected = 0;                                                  // the open entry is "Open", which has no submenu
        Assert.Equal(0, rig.Set(7, 31, GuiMenu.EnableOperation));
        Assert.Empty(rig.Draw.Log);
        rig.Top.Selected = 1;                                                  // "More" is open and its submenu is this menu
        Assert.Equal(0, rig.Set(7, 31, GuiMenu.EnableOperation));
        Assert.Contains(rig.Draw.Log, c => c.StartsWith("text", StringComparison.Ordinal));
    }

    [Fact]
    public void AnOwnerWhoseOpenEntryCannotBeFoundAnswersMinusOne()
    {
        var rig = new Rig();
        rig.Top.Selected = 9;
        Assert.Equal(-1, rig.Set(7, 31, GuiMenu.EnableOperation));
    }

    [Fact]
    public void TheDrawingStateIsSetAsideAndPutBack()
    {
        var rig = new Rig();
        rig.Draw.Context.Origin = (30, 40);
        rig.Draw.Context.Clip.Add(R(1, 2, 3, 4));
        rig.Clips.MenuClip.Add(R(5, 6, 7, 8));
        rig.Set(1, 1, GuiMenu.EnableOperation);
        Assert.Equal(((short)30, (short)40), rig.Draw.Context.Origin);
        Assert.Equal(R(1, 2, 3, 4), rig.Draw.Context.Clip[0]);
        Assert.Equal(R(5, 6, 7, 8), rig.Draw.Context.LoadedClips[0][0]);       // the menus' region was the clip during the draw
    }
}
