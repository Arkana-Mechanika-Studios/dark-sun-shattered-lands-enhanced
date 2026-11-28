using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The mouse event handler of the GUI manager (src/DarkSun.Core/Frontend/GuiManager.Mouse.cs): sub_38D14 from its assembly.</summary>
public sealed class GuiManagerMouseTests
{
    private const ushort LeftPress = 2;
    private const ushort LeftRelease = 4;
    private const ushort RightPress = 8;
    private const ushort RightRelease = 0x10;

    private static ushort[] Packet(int x, int y, int bits = 0) => [0, 0, 0, (ushort)x, (ushort)y, 0, (ushort)bits];

    private static GuiControlRecord Button(int id, int left = 5, ushort status = 0) => new("BUTN", id, left, 6, 30, 12, Status: status, Label: "OK", LabelX: 8, LabelY: 9);

    // a window at (10, 20), 100 x 60, in the shown state; the entries name the controls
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
    public void AShortPacketIsRefused()
    {
        var (rig, _) = Make();
        Assert.Throws<ArgumentException>(() => rig.Manager.HandleMouse(new ushort[6]));
    }

    [Fact]
    public void AMovePutsTheMouseAndTheCursorAtThePointerAndTheBusyWordIsBackToZero()
    {
        var (rig, _) = Make();
        Assert.Equal(0, rig.Manager.HandleMouse(Packet(33, 44)));
        Assert.Equal((33, 44, 33, 44), (rig.Cursor.MouseX, rig.Cursor.MouseY, rig.Cursor.X, rig.Cursor.Y));
        Assert.Equal(0, rig.Interaction.DisplayLocked);
        Assert.Equal(["cursor-erase", "cursor-draw"], rig.Log);                    // erased, then drawn: the pages do not flip
    }

    [Fact]
    public void WhenThePagesFlipAndDifferTheCursorIsRepaintedAndNotDrawn()
    {
        var (rig, _) = Make();
        rig.Cursor.PageFlipping = 1;
        rig.Cursor.ShownPage = 1;
        rig.Cursor.WorkPage = 2;
        rig.Manager.HandleMouse(Packet(33, 44));
        Assert.Equal(["cursor-repaint"], rig.Log);
    }

    [Fact]
    public void ThePointerEnteringAButtonDrawsItHighlightedAndRemembersIt()
    {
        var (rig, window) = Make(Button(1));
        rig.Manager.HandleMouse(Packet(20, 30));
        Assert.Same(window.Controls.Find("BUTN", 1), rig.Interaction.Target);
        Assert.Equal("BUTN", rig.Interaction.TargetTag);
        Assert.Same(window, rig.Interaction.HitWindow);
        Assert.Equal(-1, rig.Interaction.Index);
        Assert.Contains("text 8,9 ink 253=104 \"OK\"", rig.Log);                    // mode 1: the pressed look
        Assert.True(rig.Pointer.HoverId == 0);
    }

    [Fact]
    public void ThePointerLeavingTheButtonDrawsItNormallyBeforeTheNewObjectIsHighlighted()
    {
        var (rig, window) = Make(Button(1), Button(2, left: 50));
        rig.Manager.HandleMouse(Packet(20, 30));
        rig.Log.Clear();
        rig.Manager.HandleMouse(Packet(65, 30));
        Assert.Same(window.Controls.Find("BUTN", 2), rig.Interaction.Target);
        var normal = rig.Log.IndexOf("text 8,9 ink 253=105 \"OK\"");
        var selected = rig.Log.IndexOf("text 8,9 ink 253=104 \"OK\"");
        Assert.True(normal >= 0 && selected > normal);
    }

    [Fact]
    public void MovingWithinTheSameObjectDrawsNothingButTheCursor()
    {
        var (rig, _) = Make(Button(1));
        rig.Manager.HandleMouse(Packet(20, 30));
        rig.Log.Clear();
        rig.Manager.HandleMouse(Packet(21, 31));
        Assert.Equal(["cursor-erase", "cursor-draw"], rig.Log);
    }

    [Fact]
    public void ThePointerLeavingEveryObjectForgetsItAndItsTag()
    {
        var (rig, _) = Make(Button(1));
        rig.Manager.HandleMouse(Packet(20, 30));
        rig.Manager.HandleMouse(Packet(300, 190));
        Assert.Null(rig.Interaction.Target);
        Assert.Null(rig.Interaction.TargetTag);
        Assert.Equal(-1, rig.Interaction.Index);
    }

    private static (ManagerRig Rig, GuiOpenWindow Window, List<string> Messages) AfpmRig(params GuiControlRecord[] more)
    {
        var afpm = new GuiControlRecord(GuiControlTag.Apfm, 4, 5, 6, 30, 12, Status: 0x01FF, UserData: 1, HoverId: 0, Inner: new GuiRectangle(7, 8, 30, 15));
        var (rig, window) = Make([afpm, .. more]);
        var messages = new List<string>();
        rig.Manager.NotificationHandlers = _ => message => messages.Add($"{message[2]:X} id {message[1]} extra {message[10]}");
        return (rig, window, messages);
    }

    [Fact]
    public void AnAfpmControlIsToldOfTheMoveWithMaskEightEnteringWithTwoAndLeavingWithFour()
    {
        var (rig, window, messages) = AfpmRig();
        rig.Manager.HandleMouse(Packet(20, 30));
        // nothing was under the pointer before: the move notification has no control; the new control is told it was entered
        Assert.Equal([$"2 id 4 extra {window.Id}"], messages);
        messages.Clear();
        rig.Manager.HandleMouse(Packet(21, 31));
        Assert.Equal([$"8 id 4 extra {window.Id}"], messages);                      // a move inside: the previous object (the same one) gets mask 8
        messages.Clear();
        rig.Manager.HandleMouse(Packet(300, 190));
        Assert.Equal([$"8 id 4 extra {window.Id}", $"4 id 4 extra {window.Id}"], messages);
    }

    [Fact]
    public void APressOnAnAfpmControlSendsTheLeftAndRightPressMasks()
    {
        var (rig, _, messages) = AfpmRig();
        rig.Manager.HandleMouse(Packet(20, 30));
        messages.Clear();
        Assert.Equal(0, rig.Manager.HandleMouse(Packet(20, 30, LeftPress | RightPress)));
        Assert.Equal(["8 id 4 extra 1", "100 id 4 extra 1", "40 id 4 extra 1"], messages);
        Assert.Equal(GuiControlTag.Apfm, rig.Interaction.PressTag);
        Assert.Equal(4, ((GuiControlRecord)rig.Interaction.PressTarget!).Id);
    }

    [Fact]
    public void AReleaseOnAnAfpmControlSendsTheReleaseMasksActivatesTheWindowAndClearsThePressCells()
    {
        var (rig, window, messages) = AfpmRig();
        var other = rig.AddWindow(200, 100, 50, 50, 8);
        rig.Windows.Active = other;
        rig.Manager.HandleMouse(Packet(20, 30, LeftPress));
        messages.Clear();
        Assert.Equal(0, rig.Manager.HandleMouse(Packet(20, 30, LeftRelease | RightRelease)));
        Assert.Equal(["8 id 4 extra 1", "80 id 4 extra 1", "20 id 4 extra 1"], messages);
        Assert.Same(window, rig.Windows.Active);                                    // the pointer window was activated
        Assert.Null(rig.Interaction.PressTarget);
        Assert.Equal(-1, rig.Interaction.PressIndex);
        Assert.Same(window, rig.KeyTarget.Window);
    }

    [Fact]
    public void AButtonPressedAndReleasedToggleReportsItsIdAndTheCheckedResult()
    {
        var (rig, window) = Make(Button(3));
        rig.Manager.HandleMouse(Packet(20, 30));
        Assert.Equal(0, rig.Manager.HandleMouse(Packet(20, 30, LeftPress)));
        Assert.NotNull(rig.Interaction.PressedButton);
        Assert.Equal(0, window.Controls.Find("BUTN", 3)!.Flags & GuiControls.CheckedFlag);       // the press toggles with 0, which does nothing
        Assert.Equal(3, rig.Manager.HandleMouse(Packet(20, 30, LeftRelease)));
        Assert.NotEqual(0, window.Controls.Find("BUTN", 3)!.Flags & GuiControls.CheckedFlag);    // the release toggled it
        Assert.Equal(0, rig.Interaction.ButtonToggleResult);                                     // 0 for checked
        Assert.Equal(3, rig.Manager.HandleMouse(Packet(20, 30, LeftPress | LeftRelease)) - 0);
        Assert.Equal(0, window.Controls.Find("BUTN", 3)!.Flags & GuiControls.CheckedFlag);
        Assert.Equal(1, rig.Interaction.ButtonToggleResult);
    }

    [Fact]
    public void AReleaseOnAnotherButtonThanThePressedOneAnswersNothing()
    {
        var (rig, _) = Make(Button(1), Button(2, left: 50));
        rig.Manager.HandleMouse(Packet(20, 30, LeftPress));
        Assert.Equal(0, rig.Manager.HandleMouse(Packet(65, 30, LeftRelease)));
    }

    [Fact]
    public void AnInertButtonIsNotFoundSoItIsNotPressed()
    {
        var (rig, _) = Make(Button(1, status: GuiControls.InertStatus));
        rig.Manager.HandleMouse(Packet(20, 30, LeftPress));
        Assert.Null(rig.Interaction.PressedButton);
        Assert.Equal(0, rig.Manager.HandleMouse(Packet(20, 30, LeftRelease)));
    }

    [Fact]
    public void AReleaseWithNothingUnderThePointerActivatesNothingAndLeavesThePressCells()
    {
        var (rig, window) = Make();
        var other = rig.AddWindow(200, 100, 50, 50, 8);
        rig.Windows.Active = other;
        rig.Interaction.PressTag = "keep";
        Assert.Equal(0, rig.Manager.HandleMouse(Packet(300, 190, LeftRelease)));
        Assert.Null(rig.Windows.Active);                                        // the pointer window is null: the activation of nothing deactivates the active window
        Assert.Equal("keep", rig.Interaction.PressTag);
        Assert.Null(rig.KeyTarget.Window);
        _ = window;
    }

    [Fact]
    public void AReleaseOnTheWindowActivatesItAndClearsThePressCells()
    {
        var (rig, window) = Make();
        var other = rig.AddWindow(200, 100, 50, 50, 8);
        rig.Windows.Active = other;
        rig.Interaction.PressTag = "keep";
        Assert.Equal(0, rig.Manager.HandleMouse(Packet(100, 60, LeftRelease)));
        Assert.Same(window, rig.Windows.Active);
        Assert.Null(rig.Interaction.PressTag);                                  // cleared (the window is under the pointer)
        Assert.Same(window, rig.KeyTarget.Window);
    }

    [Fact]
    public void AReleaseOnAMenuSelectsItsEntryAndAnswersTheCommand()
    {
        var (rig, window) = Make();
        var menu = new GuiMenu { Bounds = new GuiRectangle(0, 0, 40, 30), Selected = -1, Owner = window };
        menu.Add(new GuiMenuItem("Quit", new GuiRectangle(1, 1, 39, 9), CommandId: 9));
        window.Entries.Add(new GuiWindowEntry("MENU", 1) { Resource = menu });
        rig.Clips.Recompute(0);
        Assert.Equal(9, rig.Manager.HandleMouse(Packet(15, 25, LeftRelease)));
        Assert.Same(menu, rig.Interaction.Target);
        Assert.Equal(0, rig.Interaction.Index);
    }

    [Fact]
    public void AReleaseOnASelectableTextBoxClicksIt()
    {
        var (box, window) = GuiEboxDrawTests.Make("ab");
        box.Flags = GuiEbox.SelectableFlag;
        var rig = new ManagerRig();
        window.Flags = 8;
        window.Clip.SetToRectangle(new GuiRectangle(0, 0, 319, 199));
        rig.Windows.Windows.Add(window);
        window.Entries.Add(new GuiWindowEntry("EBOX", 1) { Resource = box });
        Assert.Equal(0, rig.Manager.HandleMouse(Packet(20, 30, LeftRelease)));
        Assert.Same(box, rig.Highlight.Box);                                    // the click gave the box the keyboard
    }

    [Fact]
    public void AnAfpmControlBeingDraggedInKindOneMovesTheCursorToTheSnappedPositionLessItsOffsets()
    {
        var afpm = new GuiControlRecord(GuiControlTag.Apfm, 4, 5, 6, 30, 12, Inner: new GuiRectangle(7, 8, 30, 15), HoverId: 1, DragOffsetX: 3, DragOffsetY: 4);
        var (rig, _) = Make(afpm);
        rig.Pointer.HoverId = 1;
        rig.Manager.HandleMouse(Packet(20, 30));
        // the adjusted position is (20 - 7 + 3, 30 - 8 + 4) = (16, 26); the snap keeps it as the position (16, 24) for the cursor: less the offset 3, 4 and plus the inner left and top 7, 8
        Assert.Equal((16 - 3 + 7, 24 - 4 + 8), (rig.Cursor.X, rig.Cursor.Y));
    }

    [Fact]
    public void AnAfpmControlBeingDraggedInKindTwoAsksItsCallbackAndAFailureEndsTheHandling()
    {
        var calls = new List<string>();
        var afpm = new GuiControlRecord(GuiControlTag.Apfm, 4, 5, 6, 30, 12, Inner: new GuiRectangle(7, 8, 30, 15), HoverId: 2, DragOffsetX: 3, DragOffsetY: 4,
            DragCallback: (int x, int y, ref int outX, ref int outY) =>
            {
                calls.Add($"{x},{y} {outX},{outY}");
                outX = 100;
                outY = 110;
                return 0;
            });
        var (rig, _) = Make(afpm);
        rig.Pointer.HoverId = 1;
        rig.Manager.HandleMouse(Packet(20, 30));
        Assert.Equal(["16,26 20,30"], calls);
        Assert.Equal((100 - 3 + 7, 110 - 4 + 8), (rig.Cursor.X, rig.Cursor.Y));
        var failing = new GuiControlRecord(GuiControlTag.Apfm, 4, 5, 6, 30, 12, HoverId: 2, DragCallback: (int _, int _, ref int _, ref int _) => 1);
        var (failRig, _) = Make(failing);
        failRig.Pointer.HoverId = 1;
        Assert.Equal(-1, failRig.Manager.HandleMouse(Packet(20, 30)));
        Assert.Equal(0, failRig.Interaction.DisplayLocked);
        Assert.Empty(failRig.Log);                                              // it ends before the cursor is touched
    }

    [Fact]
    public void WithoutAHoverIdTheDragBlockIsSkippedAndTheCursorIsThePointer()
    {
        var afpm = new GuiControlRecord(GuiControlTag.Apfm, 4, 5, 6, 30, 12, HoverId: 1, DragOffsetX: 3);
        var (rig, _) = Make(afpm);
        rig.Manager.HandleMouse(Packet(20, 30));
        Assert.Equal((20, 30), (rig.Cursor.X, rig.Cursor.Y));
    }

    [Fact]
    public void ThePointerStateSelectsTheFocusAfterTheMove()
    {
        var afpm = new GuiControlRecord(GuiControlTag.Apfm, 4, 5, 6, 30, 12, Inner: new GuiRectangle(0, 0, 100, 100), HoverId: 7, HasHandlerPair: true);
        var (rig, _) = Make(afpm);
        rig.Manager.HandleMouse(Packet(20, 30));
        Assert.Equal(7, rig.Pointer.HoverId);
        Assert.Equal(GuiPointerState.HasHandlers, rig.Pointer.PressState);
    }
}
