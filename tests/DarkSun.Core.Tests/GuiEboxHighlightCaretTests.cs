using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The highlight's caret (src/DarkSun.Core/Frontend/GuiEboxHighlight.Caret.cs): sub_3D406 from its disassembly.</summary>
public sealed class GuiEboxHighlightCaretTests
{
    private static GuiRectangle R(int left, int top, int right, int bottom) => new(left, top, right, bottom);

    private sealed class Rig
    {
        public Rig()
        {
            Log = [];
            Surfaces = new LoggingSurfaces(Log);
            Cursor = new LoggingCursor(Log);
            Context = new FakeDrawContext(Log);
            Colors = WidgetRecorder.Colors();
            Shapes = new WidgetRecorder();
            (Box, Window) = GuiEboxDrawTests.Make("hello");
            Window.Clip.SetToRectangle(R(0, 5, 319, 199));          // the top of the clip's bounds is 5
            Highlight = new GuiEboxHighlight(Surfaces, Cursor) { Mode = 1, Box = Box, Target = Window, CaretX = 40, CaretY = 30, CaretHeight = 9 };
        }

        public List<string> Log { get; }

        public LoggingSurfaces Surfaces { get; }

        public LoggingCursor Cursor { get; }

        public FakeDrawContext Context { get; }

        public GuiColors Colors { get; }

        public WidgetRecorder Shapes { get; }

        public GuiEbox Box { get; }

        public GuiOpenWindow Window { get; }

        public GuiEboxHighlight Highlight { get; }

        public int Draw(GuiErrorState? errors = null) => Highlight.DrawCaret(Box, 3, Context, Shapes, Colors, errors ?? new GuiErrorState());
    }

    [Fact]
    public void ThePixelsUnderTheCaretAreSavedAndTheLineIsDrawnOnTheWholeScreen()
    {
        var rig = new Rig();
        Assert.Equal(0, rig.Draw());
        // the draw page's 2-wide surface over the caret (the clip bounds' top, 5, is added to the rows), the saved-pixel surface, then the cursor is off while the pixels are copied
        Assert.Equal(
        [
            "save",
            "load-clip",
            "origin 10,20",
            "sub 3 40,27,41,35",
            "make 0,0,1,8",
            "cursor-erase",
            "copy 5>6",
            "sub 0 0,0,319,199",
            "delete 7",
            "cursor-draw",
            "restore",
        ], rig.Log);
        Assert.Equal(["line 40,22 40,30 104"], rig.Shapes.Calls);
        Assert.Equal((short)5, rig.Highlight.ScreenArea);
        Assert.Equal((short)6, rig.Highlight.SavedPixels);
        Assert.Equal((short)1, rig.Context.DrawSurface);             // put back
    }

    [Fact]
    public void TheClipListIsTheBoxsTextAreaMovedByTheWindowAndCutToItsClip()
    {
        var rig = new Rig();
        rig.Draw();
        Assert.Equal([R(12, 23, 90, 50)], rig.Context.LoadedClips[0]);
    }

    [Fact]
    public void AnEarlierPairOfSurfacesIsRemovedBeforeTheNewOnesAreMade()
    {
        var rig = new Rig();
        rig.Highlight.ScreenArea = 8;
        rig.Highlight.SavedPixels = 9;
        rig.Draw();
        var removed = rig.Log.IndexOf("copy 9>8");
        Assert.InRange(removed, 1, rig.Log.FindIndex(c => c.StartsWith("sub 3", StringComparison.Ordinal)));
    }

    [Fact]
    public void NothingHappensUnlessTheHighlightIsOnAndBelongsToTheBox()
    {
        var rig = new Rig();
        rig.Highlight.Mode = 0;
        Assert.Equal(0, rig.Draw());
        rig.Highlight.Mode = 1;
        Assert.Equal(0, rig.Highlight.DrawCaret(null, 3, rig.Context, rig.Shapes, rig.Colors, new GuiErrorState()));
        Assert.Equal(0, rig.Highlight.DrawCaret(new GuiEbox(), 3, rig.Context, rig.Shapes, rig.Colors, new GuiErrorState()));
        rig.Highlight.Target = null;
        Assert.Equal(0, rig.Draw());
        Assert.Empty(rig.Log);
    }

    [Fact]
    public void ASurfaceThatCannotBeMadeLeavesTheErrorCodeAndTheContextSet()
    {
        var rig = new Rig();
        rig.Surfaces.FailAfter = 0;
        var errors = new GuiErrorState();
        Assert.Equal(-1, rig.Draw(errors));
        Assert.Equal(0x13, errors.Code);
        Assert.Equal(["save", "load-clip", "origin 10,20", "sub 3 40,27,41,35"], rig.Log);
        Assert.Equal((short)-1, rig.Highlight.ScreenArea);
    }

    [Fact]
    public void ASavedPixelSurfaceThatCannotBeMadeEndsTheDrawingToo()
    {
        var rig = new Rig();
        rig.Surfaces.FailAfter = 1;
        var errors = new GuiErrorState();
        Assert.Equal(-1, rig.Draw(errors));
        Assert.Equal(0x13, errors.Code);
        Assert.Equal((short)-1, rig.Highlight.SavedPixels);
        Assert.DoesNotContain("cursor-erase", rig.Log);
    }

    [Fact]
    public void TheDrawSurfaceIsPutBackWhenTheScreenSurfaceCannotBeMade()
    {
        var rig = new Rig();
        rig.Surfaces.FailAfter = 2;
        rig.Context.DrawSurface = 4;
        Assert.Equal(0, rig.Draw());
        Assert.Equal((short)4, rig.Context.DrawSurface);
        Assert.Empty(rig.Shapes.Calls);
        Assert.DoesNotContain(rig.Log, c => c.StartsWith("delete", StringComparison.Ordinal));
        Assert.Contains("cursor-draw", rig.Log);
    }
}
