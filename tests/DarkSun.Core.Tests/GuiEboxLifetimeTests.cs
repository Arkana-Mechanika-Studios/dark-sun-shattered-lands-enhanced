using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The text box draw and destroy (src/DarkSun.Core/Frontend/GuiEbox.Lifetime.cs): sub_3CA51 and sub_3CA96.</summary>
public sealed class GuiEboxLifetimeTests
{
    [Fact]
    public void DrawingTheBoxDrawsTheControlsFrameInModeThreeAndThenTheBox()
    {
        var rig = new DrawRig();
        var (box, _) = GuiEboxDrawTests.Make("ab", GuiControls.FrameFlag);
        var highlight = new GuiEboxHighlight(new LoggingSurfaces(rig.Log), rig.Cursor);
        Assert.Equal(0, box.Draw(rig.Services, highlight, 3, new GuiErrorState()));
        // the bevel of the frame comes first (the control's rectangle, window-relative: the drawing context is not set yet), then the box's own drawing, whose first line is the context save
        Assert.StartsWith("line", rig.Log[0], StringComparison.Ordinal);
        var save = rig.Log.IndexOf("save");
        Assert.True(save > 0);
        Assert.Contains("text 2,3 ink 253=105 \"ab\"", rig.Log);
    }

    [Fact]
    public void ABoxInAHiddenWindowStillDrawsItsFrameButNotItsLines()
    {
        var rig = new DrawRig();
        var (box, window) = GuiEboxDrawTests.Make("ab", GuiControls.FrameFlag);
        window.Flags = GuiOpenWindow.HiddenFlag;
        var highlight = new GuiEboxHighlight(new LoggingSurfaces(rig.Log), rig.Cursor);
        Assert.Equal(0, box.Draw(rig.Services, highlight, 3, new GuiErrorState()));
        Assert.DoesNotContain("save", rig.Log);
        Assert.DoesNotContain(rig.Log, c => c.StartsWith("text", StringComparison.Ordinal));
        Assert.Contains(rig.Log, c => c.StartsWith("line", StringComparison.Ordinal));
    }

    private static (GuiEbox Box, GuiEboxHighlight Highlight, DrawRig Rig, GuiOpenWindow Window) MakeActive()
    {
        var rig = new DrawRig();
        var (box, window) = GuiEboxDrawTests.Make("ab\rcd");
        box.Flags = GuiEbox.SelectableFlag;
        var highlight = new GuiEboxHighlight(new LoggingSurfaces(rig.Log), rig.Cursor);
        highlight.Activate(box, new FixedFont(9, 5), rig.Services, 3, new GuiErrorState());
        rig.Log.Clear();
        return (box, highlight, rig, window);
    }

    [Fact]
    public void DestroyingTheBoxThatHasTheHighlightEndsItAndForgetsTheBoxAndItsWindow()
    {
        var (box, highlight, rig, _) = MakeActive();
        Assert.Equal(0, box.Destroy(highlight));
        Assert.Contains("copy 6>5", rig.Log);                     // the pixels under the caret go back
        Assert.Equal(0, highlight.Mode);
        Assert.Null(highlight.Box);
        Assert.Null(highlight.Target);
        Assert.Equal(0, box.Flags & GuiEbox.ActiveFlag);
    }

    [Fact]
    public void DestroyingAnotherBoxLeavesTheHighlightAlone()
    {
        var (_, highlight, rig, _) = MakeActive();
        var (other, _) = GuiEboxDrawTests.Make("zz");
        Assert.Equal(0, other.Destroy(highlight));
        Assert.Empty(rig.Log);
        Assert.Equal(1, highlight.Mode);
        Assert.NotNull(highlight.Box);
    }

    [Fact]
    public void DestroyingReleasesTheTextTheListsAndThePicturesOfTheControl()
    {
        var rig = new DrawRig();
        var (box, window) = GuiEboxDrawTests.Make("ab\rcd");
        var control = window.Controls.Find("EBOX", 1)!;
        window.Controls.Update(control, c => c with { Bitmap = "back", BitmapId = 3, SecondBitmap = "second", SecondBitmapId = 4 });
        box.Records = null;
        var released = new List<object>();
        var highlight = new GuiEboxHighlight(new LoggingSurfaces(rig.Log), rig.Cursor);
        Assert.Equal(0, box.Destroy(highlight, released.Add));
        Assert.Equal(["back", "second"], released);
        Assert.Equal(0, box.Text.Capacity);
        Assert.Equal(0, box.LineStarts.Count);
        Assert.Equal(0, box.LineHeights.Count);
        Assert.Null(box.Records);
        Assert.Null(box.Points);
    }

    [Fact]
    public void ABoxWithoutAWindowCannotBeDestroyed()
    {
        var rig = new DrawRig();
        var box = new GuiEbox();
        Assert.Throws<InvalidOperationException>(() => box.Destroy(new GuiEboxHighlight(new LoggingSurfaces(rig.Log), rig.Cursor)));
    }
}
