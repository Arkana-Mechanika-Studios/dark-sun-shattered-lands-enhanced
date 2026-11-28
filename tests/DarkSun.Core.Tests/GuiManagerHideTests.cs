using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>Hiding a window (src/DarkSun.Core/Frontend/GuiManager.Hide.cs): sub_367C6 from its assembly.</summary>
public sealed class GuiManagerHideTests
{
    private static GuiRectangle R(int left, int top, int right, int bottom) => new(left, top, right, bottom);

    [Fact]
    public void HidingNoWindowAnswersMinusOne()
    {
        var rig = new ManagerRig();
        Assert.Equal(-1, rig.Manager.HideWindow(null));
        Assert.Empty(rig.Log);
    }

    [Fact]
    public void AHiddenWindowHasStateFourAndGoesToTheEndOfTheList()
    {
        var rig = new ManagerRig();
        var first = rig.AddWindow(0, 0, 50, 50, flags: 0x2B);
        var second = rig.AddWindow(10, 10, 50, 50);
        var third = rig.AddWindow(20, 20, 50, 50);
        Assert.Equal(0, rig.Manager.HideWindow(first));
        Assert.Equal([second, third, first], rig.Windows.Windows);
        Assert.Equal(0x24, first.Flags);                                 // the low five bits are replaced by 4, the rest stays
    }

    [Fact]
    public void AWindowInTheMiddleMovesBehindTheLastOne()
    {
        var rig = new ManagerRig();
        var first = rig.AddWindow(0, 0, 50, 50);
        var second = rig.AddWindow(10, 10, 50, 50);
        var third = rig.AddWindow(20, 20, 50, 50);
        rig.Manager.HideWindow(second);
        Assert.Equal([first, third, second], rig.Windows.Windows);
    }

    [Fact]
    public void TheLastWindowStaysWhereItIsAndSoDoesALoneWindow()
    {
        var rig = new ManagerRig();
        var first = rig.AddWindow(0, 0, 50, 50);
        var last = rig.AddWindow(10, 10, 50, 50);
        rig.Manager.HideWindow(last);
        Assert.Equal([first, last], rig.Windows.Windows);
        var lone = new ManagerRig();
        var only = lone.AddWindow(0, 0, 50, 50);
        lone.Manager.HideWindow(only);
        Assert.Equal([only], lone.Windows.Windows);
    }

    [Fact]
    public void WhenTheHiddenWindowWasTheActiveOneTheHeadOfTheListIsActive()
    {
        var rig = new ManagerRig();
        var first = rig.AddWindow(0, 0, 50, 50);
        var second = rig.AddWindow(10, 10, 50, 50);
        rig.Windows.Active = first;
        rig.Manager.HideWindow(first);
        Assert.Same(second, rig.Windows.Active);
    }

    [Fact]
    public void AnotherActiveWindowIsLeftAlone()
    {
        var rig = new ManagerRig();
        var first = rig.AddWindow(0, 0, 50, 50);
        var second = rig.AddWindow(10, 10, 50, 50);
        rig.Windows.Active = second;
        rig.Manager.HideWindow(first);
        Assert.Same(second, rig.Windows.Active);
    }

    [Fact]
    public void TheScreenIsRedrawnWithTheWindowsBelowAndTheDesktopIsPutBack()
    {
        var rig = new ManagerRig();
        var below = rig.AddWindow(0, 0, 100, 100);
        var window = rig.AddWindow(10, 10, 40, 40);
        rig.Windows.Windows.Reverse();                                   // the window is the head
        Assert.Equal(0, rig.Manager.HideWindow(window));
        Assert.Equal([below, window], rig.Windows.Windows);
        Assert.Equal(1, rig.Log.Count(c => c == "present"));            // only the window that is not hidden is shown, and its show exchanges the display
        Assert.Equal([R(0, 0, 319, 199)], Enumerable.Range(0, rig.ClipState.Desktop.Count).Select(i => rig.ClipState.Desktop[i]).ToArray());
    }

    [Fact]
    public void HidingEndsTheHighlightOfTheWindowsBoxes()
    {
        var rig = new ManagerRig();
        var window = rig.AddWindow(0, 0, 50, 50, flags: 0x23);
        var other = rig.AddWindow(10, 10, 50, 50);
        var box = new GuiEbox { Flags = GuiEbox.ActiveFlag, Window = window };
        window.Entries.Add(new GuiWindowEntry("EBOX", 1) { Resource = box });
        rig.Highlight.Mode = 1;
        rig.Highlight.Box = box;
        rig.Highlight.Target = window;
        Assert.Equal(0, rig.Manager.HideWindow(window));
        Assert.Equal(0, box.Flags & GuiEbox.ActiveFlag);
        Assert.Equal(0, rig.Highlight.Mode);
        Assert.Equal([other, window], rig.Windows.Windows);
    }

    [Fact]
    public void AFailedRedrawAnswersMinusOneAndLeavesThePointerCells()
    {
        var rig = new ManagerRig();
        var window = rig.AddWindow(0, 0, 50, 50);
        var other = rig.AddWindow(10, 10, 50, 50);
        other.BeforeControlsCallback = _ => 1;                           // showing the window behind it fails
        rig.Interaction.HitWindow = window;
        rig.Interaction.Target = new object();
        rig.Interaction.TargetTag = "BUTN";
        Assert.Equal(-1, rig.Manager.HideWindow(window));
        Assert.Same(window, rig.Interaction.HitWindow);
        Assert.NotNull(rig.Interaction.Target);
        Assert.Equal("BUTN", rig.Interaction.TargetTag);
        Assert.Equal(GuiOpenWindow.HiddenFlag, window.Flags & GuiOpenWindow.HiddenFlag);   // the flags and the list were changed already
        Assert.Equal([other, window], rig.Windows.Windows);
    }

    [Fact]
    public void TheWindowUnderThePointerIsForgottenWithItsObjectAndTag()
    {
        var rig = new ManagerRig();
        var window = rig.AddWindow(0, 0, 50, 50);
        rig.AddWindow(10, 10, 50, 50);
        rig.Interaction.HitWindow = window;
        rig.Interaction.Target = new object();
        rig.Interaction.TargetTag = "BUTN";
        Assert.Equal(0, rig.Manager.HideWindow(window));
        Assert.Null(rig.Interaction.HitWindow);
        Assert.Null(rig.Interaction.Target);
        Assert.Null(rig.Interaction.TargetTag);
    }

    [Fact]
    public void AnotherWindowUnderThePointerKeepsItsCells()
    {
        var rig = new ManagerRig();
        var window = rig.AddWindow(0, 0, 50, 50);
        var other = rig.AddWindow(10, 10, 50, 50);
        rig.Interaction.HitWindow = other;
        rig.Interaction.TargetTag = "BUTN";
        rig.Manager.HideWindow(window);
        Assert.Same(other, rig.Interaction.HitWindow);
        Assert.Equal("BUTN", rig.Interaction.TargetTag);
    }
}
