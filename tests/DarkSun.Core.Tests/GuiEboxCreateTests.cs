using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The text box creation (src/DarkSun.Core/Frontend/GuiEbox.Create.cs): sub_3C7EE from its assembly.</summary>
public sealed class GuiEboxCreateTests
{
    private static GuiRectangle R(int left, int top, int right, int bottom) => new(left, top, right, bottom);

    private static (GuiEbox Box, GuiOpenWindow Window, GuiMenuLayoutTests.Rig Rig) Make(ushort drawFlags, GuiEbox? box = null, uint bitmap = 0)
    {
        var control = new GuiControlRecord("EBOX", 5, 20, 30, 100, 40, DrawFlags: drawFlags, BitmapId: bitmap);
        var window = new GuiOpenWindow(new GuiControls([control]));
        box ??= new GuiEbox { TextSize = 64, LineCapacity = 8, RecordCapacity = 4, PointCapacity = 3 };
        box.ControlId = 5;
        return (box, window, new GuiMenuLayoutTests.Rig());
    }

    [Fact]
    public void TheTextAreaIsTheControlsRectangleDrawnInByTheFrameAndTheInsetPanelAndMovedByTheOrigin()
    {
        var (box, window, rig) = Make(GuiControls.FrameFlag | GuiControls.InsetFlag);
        Assert.Equal(0, box.Create(window, 7, 9, rig, new GuiErrorState()));
        // the control is (20, 30) to (119, 69); 3 + 3 pulled in on each side; then the origin
        Assert.Equal(R(33, 45, 120, 72), box.TextArea);
        Assert.Equal(R(33, 45, 120, 72), box.Bounds);
        var control = box.Control;
        Assert.Equal((27, 39), (control.Left, control.Top));
        Assert.Equal((100, 40), (control.Width, control.Height));
    }

    [Fact]
    public void OnlyTheFrameOrOnlyTheInsetPanelPullsInByThree()
    {
        var (box, window, rig) = Make(GuiControls.InsetFlag);
        box.Create(window, 0, 0, rig, new GuiErrorState());
        Assert.Equal(R(23, 33, 116, 66), box.TextArea);
    }

    [Fact]
    public void WithoutFlagsTheTextAreaIsTheControlsRectangle()
    {
        var (box, window, rig) = Make(0);
        box.Create(window, 0, 0, rig, new GuiErrorState());
        Assert.Equal(R(20, 30, 119, 69), box.TextArea);
    }

    [Fact]
    public void ABorderTakesFourteenColumnsOffTheRightOfTheControl()
    {
        var (box, window, rig) = Make(0);
        box.Flags = 1;
        box.Create(window, 0, 0, rig, new GuiErrorState());
        Assert.Equal(86, box.Control.Width);
        Assert.Equal(R(20, 30, 105, 69), box.TextArea);
    }

    [Fact]
    public void ATextAreaThatHasALeftOrTopOfItsOwnIsKeptWithoutShrinkingOrBounds()
    {
        var (box, window, rig) = Make(GuiControls.FrameFlag);
        box.TextLeft = 4;
        box.TextTop = 0;
        box.TextRight = 50;
        box.TextBottom = 60;
        box.Create(window, 10, 10, rig, new GuiErrorState());
        Assert.Equal(R(14, 10, 60, 70), box.TextArea);
        Assert.Equal(R(10, 10, 10, 10), box.Bounds);          // the all-zero bounds were not copied from the area; the origin moved them
    }

    [Fact]
    public void ARightOrBottomEdgeGivenWithoutALeftAndTopIsPulledInButNotReplaced()
    {
        var (box, window, rig) = Make(GuiControls.FrameFlag);
        box.TextRight = 50;
        box.TextBottom = 60;
        box.Create(window, 0, 0, rig, new GuiErrorState());
        Assert.Equal(R(3, 3, 47, 57), box.TextArea);
        Assert.Equal(R(3, 3, 47, 57), box.Bounds);
    }

    [Fact]
    public void BoundsThatAreSetAreKeptAndMoved()
    {
        var (box, window, rig) = Make(0);
        box.Bounds = R(1, 2, 3, 4);
        box.Create(window, 10, 20, rig, new GuiErrorState());
        Assert.Equal(R(11, 22, 13, 24), box.Bounds);
    }

    [Fact]
    public void TheEditorGetsABufferOfTheTextSizeAndTheSelectionIsReset()
    {
        var (box, window, rig) = Make(0);
        box.SelectedLine = 3;
        box.CaretLineStart = 4;
        box.CaretPosition = 5;
        box.Word90 = 6;
        box.Word92 = 7;
        box.ScrollCache.FirstLine = 2;
        box.Create(window, 0, 0, rig, new GuiErrorState());
        Assert.Equal(64, box.Text.Capacity);
        Assert.Equal((short)0, box.Text.First);
        Assert.Equal((short)63, box.Text.Last);
        Assert.Equal((ushort)2, box.Text.Flags);
        Assert.Equal(0, box.SelectedLine + box.CaretLineStart + box.CaretPosition + box.Word90 + box.Word92);
        Assert.Equal((short)-1, box.ScrollCache.FirstLine);
        Assert.True(box.ScrollCache.ReplaceOnNextKey);
        Assert.Same(window, box.Window);
    }

    [Fact]
    public void TheFourListsAreMadeWithTheirCapacities()
    {
        var (box, window, rig) = Make(0);
        box.Create(window, 0, 0, rig, new GuiErrorState());
        Assert.Equal(64, box.LineStarts.Capacity);       // the word list and the pair list ignore the capacity asked for
        Assert.Equal(64, box.LineHeights.Capacity);
        Assert.Equal(4, box.Records!.Capacity);
        Assert.Equal(3, box.Points!.Capacity);
    }

    [Fact]
    public void ABackgroundPictureThatCannotBeLoadedEndsTheCreationBeforeTheRectanglesAreWorkedOut()
    {
        var (box, window, rig) = Make(GuiControls.FrameFlag, bitmap: 77);
        var errors = new GuiErrorState();
        Assert.Equal(-1, box.Create(window, 5, 5, rig, errors));
        Assert.Equal("BMP 77", errors.Message);
        Assert.Equal(default, box.TextArea);
        Assert.Equal(20, box.Control.Left);
        Assert.True(box.ScrollCache.ReplaceOnNextKey);            // the words set before the picture stay
    }

    [Fact]
    public void ABoxWithoutAWindowCannotFindItsControl()
    {
        var box = new GuiEbox();
        Assert.Throws<InvalidOperationException>(() => box.Control);
    }

    [Fact]
    public void TheBufferStartsAsAnEmptyEditorThatTakesText()
    {
        var (box, window, rig) = Make(0);
        box.Create(window, 0, 0, rig, new GuiErrorState());
        box.Right = 100;
        Assert.Equal(0, box.SetText(new FixedFont(9, 5), "hello"u8));
        var buffer = new byte[10];
        box.GetText(buffer, 9);
        Assert.Equal("hello", System.Text.Encoding.ASCII.GetString(buffer, 0, 5));
    }
}
