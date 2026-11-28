using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The removal of the text box highlight (src/DarkSun.Core/Frontend/GuiEboxHighlight.cs): sub_3D610 from its matched C.</summary>
public sealed class GuiEboxHighlightTests
{
    private static (GuiEboxHighlight Highlight, CursorRig Rig, GuiEbox Box) Rig()
    {
        var rig = new CursorRig();
        var (cursor, _) = rig.Cursor();
        var box = GuiEboxLayoutTests.Box(100);
        var highlight = new GuiEboxHighlight(rig, cursor)
        {
            Mode = 1,
            Box = box,
            Target = new object(),
            SavedPixels = 6,
            ScreenArea = 7,
        };
        return (highlight, rig, box);
    }

    [Fact]
    public void TheSavedPixelsGoBackUnderTheCursorAndBothSurfacesAreFreed()
    {
        var (highlight, rig, box) = Rig();
        Assert.Equal(0, highlight.Remove(box));
        // the cursor is erased and drawn around the copy; with nothing drawn yet, the erase does nothing and the draw makes its own surfaces
        Assert.Equal("copy 6>7", rig.Calls.First(c => c.StartsWith("copy 6", StringComparison.Ordinal)));
        Assert.Equal(["delete 7", "delete 6"], rig.Calls[^2..]);
        Assert.Equal((-1, -1), (highlight.ScreenArea, highlight.SavedPixels));
        Assert.Equal(1, highlight.Mode);                                  // the mode and the box are left to the caller
        Assert.Same(box, highlight.Box);
    }

    [Fact]
    public void ADrawnCursorIsErasedBeforeAndDrawnAfterTheCopy()
    {
        var rig = new CursorRig();
        var (cursor, _) = rig.Cursor();
        cursor.Draw();
        rig.Calls.Clear();
        var box = GuiEboxLayoutTests.Box(100);
        var highlight = new GuiEboxHighlight(rig, cursor) { Mode = 2, Box = box, Target = new object(), SavedPixels = 6, ScreenArea = 7 };
        highlight.Remove(box);
        Assert.Equal(["copy 3>2", "copy 6>7"], rig.Calls[..2]);          // the cursor's own restore, then the highlight's
        Assert.Equal("bitmap 1 0,0 0 arrow#0", rig.Calls.First(c => c.StartsWith("bitmap", StringComparison.Ordinal)));
        Assert.Equal(["delete 7", "delete 6"], rig.Calls[^2..]);
    }

    [Fact]
    public void AnotherBoxOrAMissingPieceChangesNothing()
    {
        var (highlight, rig, box) = Rig();
        Assert.Equal(0, highlight.Remove(GuiEboxLayoutTests.Box(100)));
        Assert.Equal(0, highlight.Remove(null));
        highlight.Target = null;
        Assert.Equal(0, highlight.Remove(box));
        highlight.Target = new object();
        highlight.Mode = 0;
        Assert.Equal(0, highlight.Remove(box));
        highlight.Mode = 1;
        highlight.Box = null;
        Assert.Equal(0, highlight.Remove(box));
        Assert.Empty(rig.Calls);
        Assert.Equal((6, 7), (highlight.SavedPixels, highlight.ScreenArea));
    }

    [Fact]
    public void WithoutBothSurfacesNothingIsCopiedAndTheScreenPagesAreNotFreed()
    {
        var (highlight, rig, box) = Rig();
        highlight.SavedPixels = -1;
        highlight.ScreenArea = 1;
        highlight.Remove(box);
        Assert.Empty(rig.Calls);                                          // no copy, no cursor work, and handle 1 (a screen page) is not freed
        Assert.Equal((-1, -1), (highlight.SavedPixels, highlight.ScreenArea));
    }
}
