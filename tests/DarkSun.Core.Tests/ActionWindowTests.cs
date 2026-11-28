using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>The object action window's lifetime (sub_691AF, sub_691A0). Expectations are worked out from their matched C and the disassembly of sub_691AF.</summary>
public sealed class ActionWindowTests
{
    [Fact]
    public void FreeingAnOpenWindowClosesItForgetsItAndClearsTheTarget()
    {
        var window = new ActionWindow(new PartsWorld().World);
        var canvas = new PartsCanvas();
        var closed = new List<IWindowCanvas>();
        window.Closed = closed.Add;
        window.Window = canvas;
        window.Target = 12;
        window.Free();
        Assert.Same(canvas, Assert.Single(closed));
        Assert.Null(window.Window);
        Assert.Equal(0x270F, window.Target);
    }

    [Fact]
    public void FreeingWithNoWindowOnlyClearsTheTarget()
    {
        var window = new ActionWindow(new PartsWorld().World);
        var closed = 0;
        window.Closed = _ => closed++;
        window.Target = 3;
        window.Free();
        Assert.Equal(0, closed);
        Assert.Equal(ActionWindow.NoTarget, window.Target);
    }

    [Fact]
    public void ClosingFreesTheWindowAndThenResumesTheScene()
    {
        var w = new PartsWorld();
        var window = w.World.ActionWindow;
        window.Window = new PartsCanvas();
        w.World.SceneMode = 3;
        w.World.WorldEnabled = false;
        window.Close();
        Assert.Null(window.Window);
        Assert.Equal(1, w.World.SceneMode);
        Assert.True(w.World.WorldEnabled);
    }
}
