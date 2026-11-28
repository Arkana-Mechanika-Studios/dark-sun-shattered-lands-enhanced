using DarkSun.Core.Frontend;
using DarkSun.Presentation.Gui.Interface;

namespace DarkSun.Presentation.Tests.Gui;

/// <summary>The display hold the interface's openers take (sub_2849C, sub_284BD; the matched C of seg_1587): the cursor is erased and locked, the counter does not nest, and the release draws it again.</summary>
public sealed class GuiDisplayHoldTests
{
    private static (GuiDisplayHold<string> Hold, GuiCursor<string> Cursor, CursorRig Rig) Create()
    {
        var rig = new CursorRig();
        var cursor = new GuiCursor<string>(rig, rig, new GuiPointerState(), new GuiColors()) { Bitmap = "arrow", DefaultBitmap = "arrow" };
        cursor.Draw();
        rig.Calls.Clear();
        return (new GuiDisplayHold<string>(cursor), cursor, rig);
    }

    [Fact]
    public void HoldingErasesTheCursorAndLocksDrawingAndErasing()
    {
        var (hold, cursor, rig) = Create();

        hold.Hold();

        Assert.Equal(1, hold.Count);
        Assert.Equal((1, 1), (cursor.DrawLocked, cursor.EraseLocked));
        Assert.Single(rig.Calls, call => call.StartsWith("copy", StringComparison.Ordinal));   // the saved pixels went back
        cursor.Draw();
        cursor.Erase();
        Assert.Single(rig.Calls, call => call.StartsWith("copy", StringComparison.Ordinal));   // locked: neither does anything
    }

    [Fact]
    public void AHeldCursorIsNotHeldAgain()
    {
        var (hold, _, rig) = Create();
        hold.Hold();
        rig.Calls.Clear();

        hold.Hold();

        Assert.Equal(1, hold.Count);
        Assert.Empty(rig.Calls);
    }

    [Fact]
    public void ReleasingClearsTheLocksSetsTheFlipWordAndDrawsTheCursor()
    {
        var (hold, cursor, rig) = Create();
        hold.Hold();
        rig.Calls.Clear();

        hold.Release(false);

        Assert.Equal(0, hold.Count);
        Assert.Equal((0, 0), (cursor.DrawLocked, cursor.EraseLocked));
        Assert.Equal(1, cursor.PageFlipping);
        Assert.Contains(rig.Calls, call => call.StartsWith("sub", StringComparison.Ordinal));   // the screen under the cursor is saved again
    }

    [Fact]
    public void ReleasingACursorThatWasFreeStaysAtZeroAndDrawsIt()
    {
        var (hold, cursor, _) = Create();

        hold.Release(false);

        Assert.Equal(0, hold.Count);
        Assert.Equal((0, 0), (cursor.DrawLocked, cursor.EraseLocked));
    }

    [Fact]
    public void AForcedReleaseClearsTheCounter()
    {
        var (hold, cursor, _) = Create();
        hold.Hold();

        hold.Release(true);

        Assert.Equal(0, hold.Count);
        Assert.Equal(0, cursor.DrawLocked);
    }

    [Fact]
    public void AnOpenerRunsHeldAndTheCursorIsFreeAfterIt()
    {
        var (hold, cursor, _) = Create();
        var during = (-1, -1);

        hold.Around(() => during = (hold.Count, cursor.DrawLocked));

        Assert.Equal((1, 1), during);
        Assert.Equal((0, 0), (hold.Count, cursor.DrawLocked));
    }

    [Fact]
    public void AnOpenerThatReleasedAlreadyIsNotReleasedAgain()
    {
        var (hold, _, rig) = Create();
        var drawsAfter = 0;

        hold.Around(() =>
        {
            hold.Release(true);
            rig.Calls.Clear();
        });
        drawsAfter = rig.Calls.Count;

        Assert.Equal(0, drawsAfter);
        Assert.Equal(0, hold.Count);
    }

    [Fact]
    public void AnOpenerThatThrowsStillReleasesTheCursor()
    {
        var (hold, cursor, _) = Create();

        Assert.Throws<InvalidOperationException>(() => hold.Around(() => throw new InvalidOperationException()));

        Assert.Equal(0, hold.Count);
        Assert.Equal(0, cursor.DrawLocked);
    }
}
