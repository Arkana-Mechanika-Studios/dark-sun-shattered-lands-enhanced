using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Tests;

/// <summary>The display hold release (sub_284FD, matched C): the counter, the force, and the exchange at zero.</summary>
public sealed class DisplayHoldTests
{
    private static (DisplayHold<string> Hold, GuiCursor<string> Cursor, List<string> Flips) Create()
    {
        var surfaces = new GraphicsSurfaces(0x100, 0x2000);
        var rig = new CursorRig();
        var cursor = new GuiCursor<string>(rig, rig, new GuiPointerState(), new GuiColors()) { ShownPage = 0, WorkPage = 1, DrawLocked = 1, EraseLocked = 1 };
        var flips = new List<string>();
        var exchange = new DisplayExchange<string>(new DrawContext(surfaces), cursor, new GuiEboxHighlight(rig, cursor), new SurfacePageCopy(surfaces, new SurfaceCanvases(surfaces)), () => flips.Add("flip"))
        {
            Enabled = 0,
        };
        return (new DisplayHold<string>(cursor, exchange), cursor, flips);
    }

    [Fact]
    public void AReleaseWithHoldsLeftOnlyCountsDown()
    {
        var (hold, cursor, flips) = Create();
        hold.Count = 3;

        hold.Release(0);

        Assert.Equal(2, hold.Count);
        Assert.Equal(0, cursor.RedrawPending);
        Assert.Empty(flips);
    }

    [Fact]
    public void TheLastReleaseAsksForARedrawAndRunsTheExchange()
    {
        var (hold, cursor, flips) = Create();
        hold.Count = 1;

        hold.Release(0);

        Assert.Equal(0, hold.Count);
        Assert.Equal(["flip"], flips);
        Assert.Equal(0, cursor.RedrawPending);
    }

    [Fact]
    public void AForcedReleaseClearsEveryHold()
    {
        var (hold, _, flips) = Create();
        hold.Count = 5;

        hold.Release(1);

        Assert.Equal(0, hold.Count);
        Assert.Equal(["flip"], flips);
    }

    [Fact]
    public void AReleaseWithNoHoldOpenRunsTheExchangeToo()
    {
        var (hold, _, flips) = Create();

        hold.Release(0);

        Assert.Equal(0, hold.Count);
        Assert.Equal(["flip"], flips);
    }
}
