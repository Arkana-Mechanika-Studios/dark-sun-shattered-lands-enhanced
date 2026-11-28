using DarkSun.Core.Frontend;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>
/// The popup button menu's callback (overlay 154, sub_5FB98) and the popup frame's draw hook (sub_5F6D0), from the original's matched C. The original has no
/// captured cases for either.
/// </summary>
public sealed class PopupButtonMenuTests
{
    private static GuiMessage Key(int word) => GuiMessage.KeyPressed(word);

    private static PopupButtonMenu Menu(byte first = (byte)'Y', byte second = (byte)'n', byte third = 0, bool refuseCancel = false) =>
        new() { Hotkeys = { [0] = first, [1] = second, [2] = third }, CancelRefused = refuseCancel };

    [Fact]
    public void ANewMenuIsPending()
    {
        Assert.Equal(PopupButtonMenu.Pending, new PopupButtonMenu().Answer);
    }

    [Theory]
    [InlineData('Y', 1)]
    [InlineData('y', 1)]
    [InlineData('N', 2)]
    [InlineData('n', 2)]
    public void AHotkeyAnswersIgnoringCaseAndEndsTheWait(char typed, int answer)
    {
        var menu = Menu();
        Assert.Equal(-1, menu.Callback(Key(0x1500 | typed)));          // the scan code is in the high byte; only the character matters
        Assert.Equal(answer, menu.Answer);
    }

    [Fact]
    public void TheFirstMatchingHotkeyWinsAndAZeroHotkeyIsSkipped()
    {
        var menu = Menu(first: 0, second: (byte)'a', third: (byte)'A');
        Assert.Equal(-1, menu.Callback(Key('A')));
        Assert.Equal(2, menu.Answer);                                  // the second button, not the third
        var third = Menu(first: 0, second: 0, third: (byte)'q');
        Assert.Equal(-1, third.Callback(Key('Q')));
        Assert.Equal(3, third.Answer);
        var none = Menu(first: 0, second: 0, third: 0);
        Assert.Equal(0, none.Callback(Key(0)));                        // a key whose low byte is 0 does not match a button without a hotkey
        Assert.Equal(PopupButtonMenu.Pending, none.Answer);
    }

    [Fact]
    public void AHotkeyOf0x80OrMoreNeverMatchesBecauseTheCharIsSignExtended()
    {
        var menu = Menu(first: 0xE1);
        Assert.Equal(0, menu.Callback(Key(0xE1)));
        Assert.Equal(PopupButtonMenu.Pending, menu.Answer);
    }

    [Fact]
    public void ACaseBitMatchesTheOtherCharacterOfThePair()
    {
        // the test ORs 0x20 on both sides, so any two characters that differ only in bit 5 match: '@' (0x40) is taken for '`' (0x60)
        var menu = Menu(first: (byte)'@');
        Assert.Equal(-1, menu.Callback(Key('`')));
        Assert.Equal(1, menu.Answer);
    }

    [Fact]
    public void EscapeCancelsUnlessTheCancelButtonIsRefused()
    {
        var menu = Menu();
        Assert.Equal(-1, menu.Callback(Key(0x011B)));
        Assert.Equal(PopupButtonMenu.Cancelled, menu.Answer);

        var refused = Menu(refuseCancel: true);
        Assert.Equal(0, refused.Callback(Key(0x011B)));
        Assert.Equal(PopupButtonMenu.Pending, refused.Answer);
    }

    [Fact]
    public void AnOtherKeyLeavesTheMenuPendingAndClearsAnEarlierAnswer()
    {
        var menu = Menu();
        menu.Answer = 2;
        Assert.Equal(0, menu.Callback(Key('x')));
        Assert.Equal(PopupButtonMenu.Pending, menu.Answer);
    }

    [Theory]
    [InlineData(10308, 0)]
    [InlineData(14001, 1)]
    [InlineData(14002, 2)]
    [InlineData(14003, 3)]
    [InlineData(14005, 1)]
    [InlineData(14006, 2)]
    [InlineData(14007, 3)]
    [InlineData(14004, -1)]
    [InlineData(14008, -1)]
    [InlineData(0, -1)]
    public void AControlClickAnswersByItsControlAndDoesNotEndTheWaitItself(int control, int answer)
    {
        var menu = Menu();
        Assert.Equal(0, menu.Callback(GuiMessage.ControlPressed(control)));
        Assert.Equal(answer, menu.Answer);
    }

    [Fact]
    public void OtherEventsChangeNothing()
    {
        var menu = Menu();
        menu.Answer = 3;
        foreach (var kind in new[] { 0, 1, 3, 4, 5, 7 })
        {
            Assert.Equal(0, menu.Callback(GuiMessage.Of(kind, 14001, 0, 0, 0, 0, 'y')));
        }
        Assert.Equal(3, menu.Answer);
    }

    [Fact]
    public void TheWorldHoldsOnePopupMenu()
    {
        var world = PartyScreenRulesTests.PartyWorld();
        Assert.Same(world.PopupMenu, world.PopupMenu);
    }

    [Fact]
    public void ThePopupFrameIsDrawnAtTheWindowCornerAndTheHookReturnsZero()
    {
        var draws = new RecordingPartyPresentation();
        Assert.Equal(0, PopupCallbacks.DrawBackdrop(draws, 70, 90));
        Assert.Equal(["bitmap 13 70 90 0"], draws.Calls);
        Assert.Throws<ArgumentNullException>(() => PopupCallbacks.DrawBackdrop(null!, 0, 0));
    }
}
