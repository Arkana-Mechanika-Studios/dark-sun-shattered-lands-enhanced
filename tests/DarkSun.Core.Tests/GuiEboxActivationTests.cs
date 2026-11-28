using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>Ending and activating the text box highlight and finding a box by id (src/DarkSun.Core/Frontend/GuiEboxHighlight.Activation.cs): sub_3D23F, sub_3D152 and sub_3D837.</summary>
public sealed class GuiEboxActivationTests
{
    private static readonly FixedFont Font = new(9, 5);

    private static (GuiEbox Box, GuiOpenWindow Window, DrawRig Rig, GuiEboxHighlight Highlight) Make(string text = "ab\rcd\ref")
    {
        var (box, window) = GuiEboxDrawTests.Make(text);
        box.Flags = GuiEbox.SelectableFlag;
        var rig = new DrawRig();
        var highlight = new GuiEboxHighlight(new LoggingSurfaces(rig.Log), rig.Cursor);
        return (box, window, rig, highlight);
    }

    [Fact]
    public void EndingTheHighlightRemovesItClearsTheStateAndTheActiveFlag()
    {
        var (box, window, rig, highlight) = Make();
        box.Flags |= GuiEbox.ActiveFlag;
        highlight.Mode = 1;
        highlight.Box = box;
        highlight.Target = window;
        highlight.SavedPixels = 6;
        highlight.ScreenArea = 7;
        Assert.Equal(0, highlight.End(box));
        Assert.Equal(["cursor-erase", "copy 6>7", "cursor-draw", "delete 7", "delete 6"], rig.Log);
        Assert.Equal((0, null, null), (highlight.Mode, highlight.Box, highlight.Target));
        Assert.Equal(GuiEbox.SelectableFlag, box.Flags);
    }

    [Fact]
    public void TheSecondPhaseOfTheBlinkHasNothingToRemoveButIsEndedAll()
    {
        var (box, window, rig, highlight) = Make();
        box.Flags |= GuiEbox.ActiveFlag;
        (highlight.Mode, highlight.Box, highlight.Target) = (2, box, window);
        Assert.Equal(0, highlight.End(box));
        Assert.Empty(rig.Log);
        Assert.Equal(0, highlight.Mode);
        Assert.Null(highlight.Box);
    }

    [Fact]
    public void AGuiBoxWithoutTheActiveFlagIsLeftAloneAndSoIsItsHighlight()
    {
        var (box, window, rig, highlight) = Make();
        (highlight.Mode, highlight.Box, highlight.Target) = (1, box, window);
        Assert.Equal(0, highlight.End(box));
        Assert.Empty(rig.Log);
        Assert.Equal(1, highlight.Mode);
        Assert.Same(box, highlight.Box);
    }

    [Fact]
    public void ABoxThatCannotTakeTheKeyboardAnswersOneAndNothingHappens()
    {
        var (box, _, rig, highlight) = Make();
        box.Flags = 0;
        Assert.Equal(1, highlight.Activate(box, Font, rig.Services, 3, new GuiErrorState()));
        Assert.Equal(1, highlight.Activate(null, Font, rig.Services, 3, new GuiErrorState()));
        Assert.Equal(0, highlight.Mode);
        Assert.Empty(rig.Log);
    }

    [Fact]
    public void ActivatingTakesTheFlagStartsTheHighlightPlacesTheCaretAndDrawsIt()
    {
        var (box, window, rig, highlight) = Make();
        highlight.BlinkCounter = 7;
        Assert.Equal(0, highlight.Activate(box, Font, rig.Services, 3, new GuiErrorState()));
        Assert.Equal(GuiEbox.SelectableFlag | GuiEbox.ActiveFlag, box.Flags);
        Assert.Equal(1, highlight.Mode);
        Assert.Equal(0, highlight.BlinkCounter);
        Assert.Same(box, highlight.Box);
        Assert.Same(window, highlight.Target);
        // the caret is at the start of the text: the text area's left edge, the first line's height below the padding (3 + 9 - 3); the caret line is the whole height of the line
        Assert.Equal((2, 9, 9), (highlight.CaretX, highlight.CaretY, highlight.CaretHeight));
        Assert.Equal(
        [
            "save", "load-clip", "origin 10,20", "sub 3 2,1,3,9", "make 0,0,1,8", "cursor-erase", "copy 5>6", "sub 0 0,0,319,199", "line 2,1 2,9 104", "delete 7", "cursor-draw", "restore",
        ], rig.Log);
    }

    [Fact]
    public void ABoxWithoutAHeightedLineGetsTheDefaultCaretHeightOfNine()
    {
        var (box, _, rig, highlight) = Make();
        box.SelectedLine = 63;                                              // no height is recorded for it
        highlight.Activate(box, Font, rig.Services, 3, new GuiErrorState());
        Assert.Equal((short)9, highlight.CaretHeight);
    }

    [Fact]
    public void ABoxThatHasTheHighlightAlreadyIsNotActivatedAgain()
    {
        var (box, window, rig, highlight) = Make();
        (highlight.Mode, highlight.Box, highlight.Target) = (2, box, window);
        Assert.Equal(0, highlight.Activate(box, Font, rig.Services, 3, new GuiErrorState()));
        Assert.Empty(rig.Log);
        Assert.Equal(2, highlight.Mode);
    }

    [Fact]
    public void ActivatingAnotherBoxEndsTheHighlightOfTheFirstOne()
    {
        var (first, window, rig, highlight) = Make();
        var (second, _) = GuiEboxDrawTests.Make("xy");
        second.Flags = GuiEbox.SelectableFlag;
        highlight.Activate(first, Font, rig.Services, 3, new GuiErrorState());
        highlight.SavedPixels = 6;
        highlight.ScreenArea = 7;
        rig.Log.Clear();
        Assert.Equal(0, highlight.Activate(second, Font, rig.Services, 3, new GuiErrorState()));
        Assert.Equal(GuiEbox.SelectableFlag, first.Flags);
        Assert.Equal(GuiEbox.SelectableFlag | GuiEbox.ActiveFlag, second.Flags);
        Assert.Same(second, highlight.Box);
        Assert.Equal(["cursor-erase", "copy 6>7"], rig.Log[..2]);          // the first box's pixels are put back
        _ = window;
    }

    [Fact]
    public void ActivatingByIdFindsTheBoxInTheWindowAndActivatesIt()
    {
        var (box, window, rig, highlight) = Make();
        window.Entries.Add(new GuiWindowEntry("EBOX", 1) { Resource = box });
        var errors = new GuiErrorState();
        highlight.ActivateById(window, 1, Font, rig.Services, 3, errors);
        Assert.Same(box, highlight.Box);
        Assert.Equal(0, errors.Code);
    }

    [Fact]
    public void ActivatingByAMissingIdLeavesTheLookupsErrorAndNothingElse()
    {
        var (_, window, rig, highlight) = Make();
        var errors = new GuiErrorState();
        highlight.ActivateById(window, 9, Font, rig.Services, 3, errors);
        Assert.Null(highlight.Box);
        Assert.Equal(GuiErrorState.MissingControlCode, errors.Code);
        Assert.Equal("EBOX 9", errors.Message);
        Assert.Empty(rig.Log);
    }

    [Fact]
    public void TheLookupMatchesTheTagAndTheIdAsAWord()
    {
        var (box, window, _, _) = Make();
        window.Entries.Add(new GuiWindowEntry("BUTN", 4) { Resource = new object() });
        window.Entries.Add(new GuiWindowEntry("EBOX", 4) { Resource = box });
        var errors = new GuiErrorState();
        Assert.Same(box, window.FindEbox(0x10004, errors));              // the id is zero-extended from a word, so 0x10004 is 4
        Assert.Null(window.FindEbox(5, errors));
        Assert.Equal("EBOX 5", errors.Message);
    }
}
