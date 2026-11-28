using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The window list (src/DarkSun.Core/Frontend/GuiWindowList.cs): the WIND branch of the control lookup and window_state sub_36AF6.</summary>
public sealed class GuiWindowListTests
{
    private static GuiOpenWindow Window(uint id, ushort flags = 0) => new(new GuiControls([])) { Id = id, Flags = flags };

    [Fact]
    public void ALookupWithNoWindowGivenAnswersNull()
    {
        var list = new GuiWindowList();
        list.Windows.Add(Window(7));
        Assert.Null(list.Find(null, 7));
    }

    [Fact]
    public void ALookupWithAWindowGivenFindsTheFirstWindowWithTheId()
    {
        var list = new GuiWindowList();
        var first = Window(7);
        var second = Window(7);
        list.Windows.AddRange([Window(3), first, second]);
        Assert.Same(first, list.Find(list.Windows[0], 7));
        Assert.Null(list.Find(list.Windows[0], 8));
    }

    [Fact]
    public void TheIdIsOneWordZeroExtended()
    {
        var list = new GuiWindowList();
        var window = Window(0xFFFF);
        list.Windows.Add(window);
        Assert.Same(window, list.Find(window, -1));
        Assert.Same(window, list.Find(window, 0xFFFF));
        Assert.Null(list.Find(window, 0));
    }

    [Fact]
    public void AnIdAboveAWordIsNeverFound()
    {
        var list = new GuiWindowList();
        var window = Window(0x10007);
        list.Windows.Add(window);
        Assert.Null(list.Find(window, 7));
    }

    [Fact]
    public void WindowStateOfAnAbsentWindowIsOne()
    {
        Assert.Equal(1, new GuiWindowList().State(5));
    }

    [Fact]
    public void WindowStateAlwaysAnswersOneBecauseTheLookupGetsNoWindow()
    {
        // the original asks for the window with a null scope, so even an open, active window with flags is reported absent
        var list = new GuiWindowList();
        var window = Window(5, 0xFF);
        list.Windows.Add(window);
        list.Active = window;
        Assert.Equal(1, list.State(5));
        list.Active = null;
        Assert.Equal(1, list.State(5));
    }
}
