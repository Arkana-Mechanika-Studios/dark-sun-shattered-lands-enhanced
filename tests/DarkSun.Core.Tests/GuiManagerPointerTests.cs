using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The pointer routines of the GUI manager (src/DarkSun.Core/Frontend/GuiManager.Pointer.cs): sub_392A9, sub_39A8E, sub_39E62 and sub_39BC3.</summary>
public sealed class GuiManagerPointerTests
{
    private static GuiRectangle R(int left, int top, int right, int bottom) => new(left, top, right, bottom);

    private static GuiControlRecord Button(int id, ushort status = 0) => new("BUTN", id, 5, 6, 30, 12, Status: status, Label: "OK", LabelX: 8, LabelY: 9);

    private static GuiControlRecord Afpm(int id, int left, int top, int width = 20, int height = 10) => new(GuiControlTag.Apfm, id, left, top, width, height);

    // a window at (10, 20), 100 x 60, in the shown state; its entries name the controls
    private static (ManagerRig Rig, GuiOpenWindow Window) Make(params GuiControlRecord[] controls)
    {
        var rig = new ManagerRig();
        var window = rig.AddWindow(10, 20, 100, 60, 8, controls);
        foreach (var control in controls)
        {
            window.Entries.Add(new GuiWindowEntry(control.Tag, (uint)control.Id));
        }
        return (rig, window);
    }

    [Fact]
    public void NothingIsFoundWithoutWindowsAndThePointerWindowIsCleared()
    {
        var rig = new ManagerRig();
        rig.Interaction.HitWindow = new GuiOpenWindow(new GuiControls([]));
        Assert.Equal(0, rig.Manager.FindUnderPoint(5, 5, out var hit, out var index));
        Assert.Null(hit);
        Assert.Equal(-1, index);
        Assert.Null(rig.Interaction.HitWindow);
    }

    [Fact]
    public void ThePointOutsideEveryWindowFindsNothing()
    {
        var (rig, _) = Make(Button(1));
        rig.Manager.FindUnderPoint(300, 190, out var hit, out _);
        Assert.Null(hit);
        Assert.Null(rig.Interaction.HitWindow);
    }

    [Fact]
    public void ThePointInAWindowButOnNoControlFindsTheWindowItself()
    {
        var (rig, window) = Make(Button(1));
        rig.Manager.FindUnderPoint(100, 70, out var hit, out _);
        Assert.Same(window, hit);
        Assert.Same(window, rig.Interaction.HitWindow);
    }

    [Fact]
    public void ThePointOnAButtonFindsTheButtonRecordOfTheWindow()
    {
        var (rig, window) = Make(Button(1));
        rig.Manager.FindUnderPoint(20, 30, out var hit, out _);          // the button is at (5, 6) in the window at (10, 20): (15, 26)..(44, 37)
        Assert.Same(window.Controls.Find("BUTN", 1), hit);
        Assert.Same(window, rig.Interaction.HitWindow);
    }

    [Fact]
    public void TheRectangleEdgesAreInside()
    {
        var (rig, _) = Make(Button(1));
        rig.Manager.FindUnderPoint(15, 26, out var topLeft, out _);
        rig.Manager.FindUnderPoint(44, 37, out var bottomRight, out _);
        rig.Manager.FindUnderPoint(45, 37, out var outside, out _);
        Assert.IsType<GuiControlRecord>(topLeft);
        Assert.IsType<GuiControlRecord>(bottomRight);
        Assert.IsType<GuiOpenWindow>(outside);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(2)]
    [InlineData(6)]
    public void AButtonWithTheDisabledOrInertStatusBitIsNotFound(int status)
    {
        var (rig, window) = Make(Button(1, (ushort)status));
        rig.Manager.FindUnderPoint(20, 30, out var hit, out _);
        Assert.Same(window, hit);
    }

    [Fact]
    public void AnAfpmControlIsRememberedAndTheSearchGoesOnSoTheLastOneWins()
    {
        var (rig, window) = Make(Afpm(1, 5, 6), Afpm(2, 8, 8));
        rig.Manager.FindUnderPoint(25, 35, out var hit, out _);
        Assert.Same(window.Controls.Find(GuiControlTag.Apfm, 2), hit);
        rig.Manager.FindUnderPoint(17, 28, out hit, out _);              // only the first one holds this point
        Assert.Same(window.Controls.Find(GuiControlTag.Apfm, 1), hit);
    }

    [Fact]
    public void AControlBeforeAnAfpmControlWinsAndEndsTheSearch()
    {
        var (rig, window) = Make(Button(1), Afpm(2, 5, 6));
        rig.Manager.FindUnderPoint(20, 30, out var hit, out _);
        Assert.Same(window.Controls.Find("BUTN", 1), hit);
    }

    [Fact]
    public void AnEntryWithTheSkipFlagOrAnAcceleratorTableIsNotLookedAt()
    {
        var (rig, window) = Make(Button(1));
        window.Entries[0].Flags = 0x8000;
        window.Entries.Add(new GuiWindowEntry("ACCL", 9) { Resource = new GuiAcceleratorTable([]) });
        rig.Manager.FindUnderPoint(20, 30, out var hit, out _);
        Assert.Same(window, hit);
    }

    [Fact]
    public void ATextBoxThatCannotTakeTheKeyboardIsSkippedAndOneThatCanIsFound()
    {
        var (box, window) = GuiEboxDrawTests.Make("ab");
        var rig = new ManagerRig();
        window.Clip.SetToRectangle(R(0, 0, 319, 199));
        rig.Windows.Windows.Add(window);
        window.Entries.Add(new GuiWindowEntry("EBOX", 1) { Resource = box });
        // the text area (2, 3)..(80, 30) in the window at (10, 20): (12, 23)..(90, 50)
        rig.Manager.FindUnderPoint(20, 30, out var hit, out _);
        Assert.Same(window, hit);
        box.Flags = GuiEbox.SelectableFlag;
        rig.Manager.FindUnderPoint(20, 30, out hit, out _);
        Assert.Same(box, hit);
    }

    [Fact]
    public void ThePartOfTheControlCoveredByAWindowAboveIsNotHit()
    {
        var rig = new ManagerRig();
        var top = rig.AddWindow(0, 0, 30, 30, 8);
        var below = rig.AddWindow(10, 20, 100, 60, 8, Button(1));
        below.Entries.Add(new GuiWindowEntry("BUTN", 1));
        rig.Clips.Recompute(0);
        rig.Manager.FindUnderPoint(20, 28, out var hit, out _);          // on the button, under the top window (0, 0)..(29, 29)
        Assert.Same(top, hit);
        rig.Manager.FindUnderPoint(31, 30, out hit, out _);
        Assert.Same(below.Controls.Find("BUTN", 1), hit);
    }

    [Fact]
    public void AHiddenWindowIsSkippedAndAModalWindowStopsTheSearch()
    {
        var rig = new ManagerRig();
        var modal = rig.AddWindow(0, 0, 40, 40, 8 | GuiOpenWindow.ModalFlag);
        var below = rig.AddWindow(100, 100, 40, 40, 8);
        rig.Manager.FindUnderPoint(110, 110, out var hit, out _);
        Assert.Null(hit);
        modal.Flags = GuiOpenWindow.HiddenFlag | GuiOpenWindow.ModalFlag;
        rig.Manager.FindUnderPoint(110, 110, out hit, out _);
        Assert.Null(hit);                                                // the hidden window is the previous one, which is modal
        modal.Flags = GuiOpenWindow.HiddenFlag;
        rig.Manager.FindUnderPoint(110, 110, out hit, out _);
        Assert.Same(below, hit);
    }

    [Fact]
    public void ThePointInAnOpenMenuFindsTheMenuAndItsEntry()
    {
        var (rig, window) = Make();
        var menu = new GuiMenu { Bounds = R(0, 0, 40, 30), Selected = -1, Owner = window };
        menu.Add(new GuiMenuItem("Open", R(1, 1, 39, 9)));
        menu.Add(new GuiMenuItem("Line", R(1, 10, 39, 18), Flags: GuiMenu.UnselectableFlag));
        window.Entries.Add(new GuiWindowEntry("MENU", 1) { Resource = menu });
        rig.Clips.Recompute(0);
        rig.ClipState.MenuClip.SetToRectangle(R(10, 20, 50, 50));
        rig.Manager.FindUnderPoint(15, 25, out var hit, out var index);
        Assert.Same(menu, hit);
        Assert.Equal(0, index);
        rig.Manager.FindUnderPoint(15, 35, out hit, out index);
        Assert.Same(menu, hit);
        Assert.Equal(-1, index);                                         // an unselectable entry reports the menu with no entry
        rig.Manager.FindUnderPoint(48, 49, out hit, out index);
        Assert.Same(menu, hit);                                          // the menu's own rectangle
    }

    [Fact]
    public void AMenuEntryOutsideTheMenusRegionIsTestedAsAnEmptyRectangleAtTheWindowOrigin()
    {
        var (rig, window) = Make();
        window.Entries.Add(new GuiWindowEntry("MENU", 1) { Resource = new GuiMenu { Bounds = R(0, 0, 40, 30), Selected = -1 } });
        rig.Manager.FindUnderPoint(10, 20, out var hit, out _);          // the window's origin pixel: the empty rectangle moved by the origin holds it
        Assert.IsType<GuiMenu>(hit);
        rig.Manager.FindUnderPoint(11, 20, out hit, out _);
        Assert.Same(window, hit);
    }

    [Fact]
    public void TheRectangleOfAControlIsItsRecordsEdgesOrTheTextArea()
    {
        // differential gui_lookup_control_rectangle-000223: the stored corners are copied, the right and bottom are not rebuilt from the size
        GuiManager.ControlRectangle(Afpm(2, 1, 2, 3, 4) with { StoredRectangle = new GuiRectangle(-32768, 0, 0, 0) }, out var stored);
        Assert.Equal(new GuiRectangle(-32768, 0, 0, 0), stored);
        GuiManager.ControlRectangle(Button(1), out var button);
        Assert.Equal(R(5, 6, 34, 17), button);
        GuiManager.ControlRectangle(Afpm(2, 1, 2, 3, 4), out var afpm);
        Assert.Equal(R(1, 2, 3, 5), afpm);
        var (box, _) = GuiEboxDrawTests.Make("x");
        GuiManager.ControlRectangle(box, out var text);
        Assert.Equal(R(2, 3, 80, 30), text);
    }

    [Fact]
    public void AnyOtherControlHasAnEmptyRectangle()
    {
        GuiManager.ControlRectangle(new GuiControlRecord("EBXX", 1, 1, 2, 3, 4), out var other);
        Assert.Equal(R(0, 0, 0, 0), other);
        GuiManager.ControlRectangle(null, out var none);
        Assert.Equal(R(0, 0, 0, 0), none);
        GuiManager.ControlRectangle(new GuiMenu(), out var menu);
        Assert.Equal(R(0, 0, 0, 0), menu);
    }

    [Fact]
    public void RedrawingTheHoveredMenuEntryUsesTheOpenMenusClipAndTheModeOne()
    {
        var rig = new ManagerRig();
        var menu = new GuiMenu { Bounds = R(0, 0, 40, 30), Selected = -1 };
        menu.Add(new GuiMenuItem("Open", R(1, 1, 39, 9)));
        rig.Interaction.Target = menu;
        rig.Interaction.Index = 0;
        Assert.Equal(0, rig.Manager.RedrawHovered(1));
        Assert.Equal(["store-clip", "load-clip", "text 4,3 ink 253=104 \"Open\"", "origin 0,0", "load-clip"], rig.Log);
        rig.Log.Clear();
        rig.Manager.RedrawHovered(5);                                    // any mode but 1 is the normal look
        Assert.Contains("text 4,3 ink 253=105 \"Open\"", rig.Log);
    }

    [Fact]
    public void AMenuWithNoEntryUnderThePointerAndAnUnknownObjectAreLeftAlone()
    {
        var rig = new ManagerRig();
        rig.Interaction.Target = new GuiMenu();
        rig.Interaction.Index = -1;
        rig.Manager.RedrawHovered(1);
        rig.Interaction.Target = new GuiControlRecord(GuiControlTag.Apfm, 1, 0, 0, 5, 5);
        rig.Manager.RedrawHovered(1);
        rig.Interaction.Target = null;
        Assert.Equal(0, rig.Manager.RedrawHovered(1));
        Assert.Empty(rig.Log);
    }

    [Fact]
    public void AHoveredButtonIsDrawnInTheGivenMode()
    {
        var (rig, window) = Make(Button(1));
        rig.Interaction.Target = window.Controls.Find("BUTN", 1);
        rig.Manager.RedrawHovered(1);
        Assert.Contains("text 8,9 ink 253=104 \"OK\"", rig.Log);          // the pressed look
        rig.Log.Clear();
        rig.Manager.RedrawHovered(0);
        Assert.Contains("text 8,9 ink 253=105 \"OK\"", rig.Log);
    }

    [Fact]
    public void ARefreshCallsTheHookBeforeAndAfterTheExchangeAndSetsTheRedrawWord()
    {
        var rig = new ManagerRig();
        var calls = new List<string>();
        rig.Manager.RefreshHook = argument =>
        {
            calls.Add($"hook {argument} {rig.Cursor.RedrawPending} {rig.Log.Count(c => c == "present")}");
            return 0;
        };
        Assert.Equal(0, rig.Manager.RefreshDisplay());
        Assert.Equal(["hook 0 0 0", "hook 1 1 1"], calls);
    }

    [Fact]
    public void ARefreshWithoutAHookOnlyExchangesTheDisplay()
    {
        var rig = new ManagerRig();
        Assert.Equal(0, rig.Manager.RefreshDisplay());
        Assert.Equal(["present"], rig.Log);
        Assert.Equal(1, rig.Cursor.RedrawPending);
    }

    [Fact]
    public void AHookThatFailsFailsTheRefreshAtOnce()
    {
        var rig = new ManagerRig();
        rig.Manager.RefreshHook = argument => argument == 0 ? 3 : 0;
        Assert.Equal(-1, rig.Manager.RefreshDisplay());
        Assert.Empty(rig.Log);
        Assert.Equal(0, rig.Cursor.RedrawPending);
        rig.Manager.RefreshHook = argument => argument;
        Assert.Equal(-1, rig.Manager.RefreshDisplay());
        Assert.Equal(["present"], rig.Log);
    }
}
