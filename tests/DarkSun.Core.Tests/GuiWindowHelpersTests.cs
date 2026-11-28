using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The window helpers of the front-end overlays (sub_6BD48, sub_87910) and the popup placement (sub_6C2B7).</summary>
public sealed class GuiWindowHelpersTests
{
    private static GuiControls Window() => new([
        new GuiControlRecord("APFM", 7, 1, 2, 30, 20, Status: 0x0F00),
        new GuiControlRecord("BUTN", 3, 0, 0, 5, 5),
    ]);

    [Fact]
    public void ControlDataSetsTheUserFieldAndOrsTheMaskIntoTheStatus()
    {
        var window = Window();
        GuiControls.SetControlData(window, 7, 0xCAFEBABE, 0x00F1);
        var control = window.Find("APFM", 7)!;
        Assert.Equal(0xCAFEBABEu, control.UserData);
        Assert.Equal((ushort)0x0FF1, control.Status);
    }

    [Fact]
    public void ControlDataWithoutAWindowOrAControlChangesNothing()
    {
        GuiControls.SetControlData(null, 7, 1, 1);
        var window = Window();
        GuiControls.SetControlData(window, 9, 1, 1);
        Assert.Equal((ushort)0x0F00, window.Find("APFM", 7)!.Status);
        Assert.Equal(0u, window.Find("APFM", 7)!.UserData);
    }

    [Fact]
    public void TheMaskKeepsItsLowSixteenBits()
    {
        var window = Window();
        GuiControls.SetControlData(window, 7, 0, 0x12340001);
        Assert.Equal((ushort)0x0F01, window.Find("APFM", 7)!.Status);
    }

    [Fact]
    public void CycleButtonSendsStatesFourAndFiveWithTheFlag()
    {
        var window = Window();
        var states = new List<int>();
        window.StateChanged = (_, state) => states.Add(state);
        window.CycleButton(3, 1);
        Assert.Equal([4, 5], states);
        Assert.Equal((ushort)0, window.Button(3)!.Status);          // set then cleared
    }

    [Fact]
    public void CycleButtonSendsStatesOneAndZeroWithoutTheFlagLeavingTheButtonEnabled()
    {
        var window = Window();
        var states = new List<int>();
        window.StateChanged = (_, state) => states.Add(state);
        window.CycleButton(3, 0);
        Assert.Equal([1, 0], states);
        Assert.Equal((ushort)0, window.Button(3)!.Status);          // dimmed (1), then enabled again (0)
        Assert.Equal((ushort)0, window.Button(3)!.Flags);
    }

    [Fact]
    public void CycleButtonOnAMissingButtonDoesNothing()
    {
        var window = Window();
        var states = new List<int>();
        window.StateChanged = (_, state) => states.Add(state);
        window.CycleButton(99, 1);
        Assert.Empty(states);
    }

    [Theory]
    [InlineData(100, 20, 10, 105)]      // y + 20/2 - 10/2 = 100 + 10 - 5, bottom 115 < 199
    [InlineData(0, 20, 60, 0)]          // 0 + 10 - 30 < 0: kept on the screen
    [InlineData(150, 100, 60, 139)]     // bottom 150 + 30 + 50 = 230 >= 199: 199 - 60
    [InlineData(10, 21, 10, 15)]        // 21 / 2 = 10 (toward zero)
    [InlineData(100, -21, 10, 85)]      // -21 / 2 = -10 (toward zero, not -11)
    [InlineData(100, 0, 0, 100)]
    public void PopupPlacementCentresAndClamps(int anchor, int span, int popup, int expected)
    {
        Assert.Equal(expected, PopupPlacement.Vertical(anchor, span, popup));
    }

    [Theory]
    [InlineData(-24846, 27281, 20733, -21572)]  // top test on the unwrapped sum: 30324 + 13640 = 43964 is not negative, though it wraps to a negative word
    [InlineData(23706, -15882, -18429, 0)]      // -32616 + -7941 = -40557 is negative, though it wraps to a positive word: the jge is not taken, the top is 0
    public void PopupPlacementTestsTheFirstSumUnwrappedAsTheJgeDoes(int anchor, int span, int popup, int expected)
    {
        // original returns of the first two gui_popup_vertical counterexamples (differential gui-v1-20: 513 of 4,165 generated inputs differed with a wrapped test)
        Assert.Equal(expected, PopupPlacement.Vertical(anchor, span, popup));
    }

    [Fact]
    public void PopupPlacementWrapsAs16BitWords()
    {
        // -32768 - 1 wraps to 32767, so the top is not negative; the bottom (-32768 + 1 - 1) is below 199; the result -32768 - 1 - 1 wraps to 32766
        Assert.Equal(32766, PopupPlacement.Vertical(-32768, -2, 2));
    }
}
