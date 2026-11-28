using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The AFPM control notification (src/DarkSun.Core/Frontend/GuiNotifications.cs): sub_39220 from its assembly.</summary>
public sealed class GuiNotificationTests
{
    private static GuiControlRecord Afpm(ushort status = 0x0005, uint handler = 1) =>
        new(GuiControlTag.Apfm, 2099, 0, 0, 10, 10, Status: status, UserData: handler);

    [Fact]
    public void AMatchingBitCallsTheHandlerWithTheTwelveWordMessage()
    {
        GuiMessage? seen = null;
        var called = GuiNotifications.Send("APFM", Afpm(), 0x00030004u, 0x0004, [11, 12, 13, 14, 15, 16, 17], m => seen = m);
        Assert.True(called);
        Assert.Equal(GuiMessage.Of(5, 2099, 4, 11, 12, 13, 14, 15, 16, 17, 4, 3), seen);
    }

    [Fact]
    public void ShortDataIsPaddedWithZeros()
    {
        GuiMessage? seen = null;
        GuiNotifications.Send("APFM", Afpm(), 0, 0x0001, [9], m => seen = m);
        Assert.Equal(GuiMessage.Of(5, 2099, 1, 9, 0, 0, 0, 0, 0, 0, 0, 0), seen);
    }

    [Fact]
    public void NothingHappensForTheWrongTagANullControlNoHandlerFieldOrNoCommonBit()
    {
        var calls = 0;
        void Handler(GuiMessage m) => calls++;
        Assert.False(GuiNotifications.Send("BUTN", Afpm(), 0, 1, [], Handler));
        Assert.False(GuiNotifications.Send("APFM", null, 0, 1, [], Handler));
        Assert.False(GuiNotifications.Send("APFM", Afpm(handler: 0), 0, 1, [], Handler));
        Assert.False(GuiNotifications.Send("APFM", Afpm(status: 0x0004), 0, 0x0001, [], Handler));
        Assert.False(GuiNotifications.Send("APFM", Afpm(), 0, 1, [], null));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void AMaskThatOnlyHitsBitFifteenDoesNotFireBecauseTheTestIsSigned()
    {
        var calls = 0;
        // TEST then JLE: the result 0x8000 is negative as a word
        Assert.False(GuiNotifications.Send("APFM", Afpm(status: 0x8000), 0, 0x8000, [], _ => calls++));
        Assert.False(GuiNotifications.Send("APFM", Afpm(status: 0x8001), 0, 0x8001, [], _ => calls++));
        Assert.True(GuiNotifications.Send("APFM", Afpm(status: 0x8001), 0, 0x0001, [], _ => calls++));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void MoreThanSevenWordsOfDataIsRejected()
    {
        Assert.Throws<ArgumentException>(() => GuiNotifications.Send("APFM", Afpm(), 0, 1, new ushort[8], _ => { }));
    }
}
