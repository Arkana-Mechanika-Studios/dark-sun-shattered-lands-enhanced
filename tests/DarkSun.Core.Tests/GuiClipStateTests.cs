using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The saved drawing state of the GUI (src/DarkSun.Core/Frontend/GuiClipState.cs): sub_36F72, sub_36F9E, sub_382CD and sub_382EE from their code.</summary>
public sealed class GuiClipStateTests
{
    private static (GuiClipState State, FakeDrawContext Context, List<string> Log) Rig()
    {
        var log = new List<string>();
        var context = new FakeDrawContext(log);
        return (new GuiClipState(context), context, log);
    }

    [Fact]
    public void SavingTakesTheOriginIntoTwoWordsAndTheClipListIntoItsRegion()
    {
        var (state, context, log) = Rig();
        context.Origin = (30, 40);
        context.Clip.Add(new GuiRectangle(1, 2, 3, 4));
        state.Save();
        Assert.Equal((short)30, state.SavedOriginX);
        Assert.Equal((short)40, state.SavedOriginY);
        Assert.Equal(1, state.SavedClip.Count);
        Assert.Equal(new GuiRectangle(1, 2, 3, 4), state.SavedClip[0]);
        Assert.Equal(["store-clip"], log);
    }

    [Fact]
    public void RestoringPutsBackTheOriginThenTheClipList()
    {
        var (state, context, log) = Rig();
        state.SavedOriginX = 7;
        state.SavedOriginY = 9;
        state.SavedClip.Add(new GuiRectangle(5, 6, 7, 8));
        context.Clip.Add(new GuiRectangle(0, 0, 1, 1));
        state.Restore();
        Assert.Equal(((short)7, (short)9), context.Origin);
        Assert.Equal(new GuiRectangle(5, 6, 7, 8), context.Clip[0]);
        Assert.Equal(["origin 7,9", "load-clip"], log);
    }

    [Fact]
    public void SuspendingSavesAndClipsToTheMenusRegionLeavingTheOrigin()
    {
        var (state, context, log) = Rig();
        context.Origin = (30, 40);
        context.Clip.Add(new GuiRectangle(1, 2, 3, 4));
        state.MenuClip.Add(new GuiRectangle(10, 10, 20, 20));
        state.Suspend();
        Assert.Equal(["store-clip", "load-clip"], log);
        Assert.Equal(1, context.Clip.Count);
        Assert.Equal(new GuiRectangle(10, 10, 20, 20), context.Clip[0]);
        Assert.Equal(((short)30, (short)40), context.Origin);
        Assert.Equal(new GuiRectangle(1, 2, 3, 4), state.SavedClip[0]);
    }

    [Fact]
    public void ResumingRestoresWhatSuspendingSavedAndNothingMore()
    {
        var (state, context, log) = Rig();
        context.Origin = (30, 40);
        context.Clip.Add(new GuiRectangle(1, 2, 3, 4));
        state.MenuClip.Add(new GuiRectangle(10, 10, 20, 20));
        state.Suspend();
        log.Clear();
        state.Resume();
        Assert.Equal(["origin 30,40", "load-clip"], log);
        Assert.Equal(new GuiRectangle(1, 2, 3, 4), context.Clip[0]);
    }

    [Fact]
    public void RestoringBeforeAnySaveSetsTheOriginToZeroAndEmptiesTheClipList()
    {
        var (state, context, _) = Rig();
        context.Origin = (5, 5);
        context.Clip.Add(new GuiRectangle(1, 1, 2, 2));
        state.Restore();
        Assert.Equal(((short)0, (short)0), context.Origin);
        Assert.Equal(0, context.Clip.Count);
    }
}
