using DarkSun.Content.Graphics;

namespace DarkSun.Presentation.Tests;

/// <summary>
/// The cursor and line routines of the text context: sub_212AB exe 0x166AB, sub_1F62E exe 0x14A2E (as gfx_set_text_position), sub_1F417 exe 0x14817, sub_1F42C exe 0x1482C,
/// sub_1F4DE exe 0x148DE and sub_1F646 exe 0x14A46, worked out by hand from the symbolic assembly; the original has no captured case for them.
/// </summary>
public sealed class TextEngineTests
{
    [Fact]
    public void TheContextIsWhatWasSetAndItsAbsenceIsRefused()
    {
        var engine = new TextEngine(new GraphicsSurfaces(0x100, 0x1000), new SurfaceCanvases(new GraphicsSurfaces(0x100, 0x1000)));
        Assert.Null(engine.Context);
        Assert.Throws<InvalidOperationException>(() => engine.SetPosition(1, 2));
        var context = new TextContext();
        engine.SetContext(context);                     // gfx_set_text_context sub_1F145 exe 0x14545
        Assert.Same(context, engine.Context);
        engine.SetPosition(-3, 77);
        Assert.Equal((-3, 77), ((int)context.X, (int)context.Y));
        engine.SetContext(null);                        // the far pointer stored as given: a null pointer leaves no context
        Assert.Null(engine.Context);
    }

    [Fact]
    public void TheColourIsMappedByItsLowByteAndTheHighByteIsKept()
    {
        var rig = new TextRig();
        var map = rig.Font.ColorMap.ToArray();
        map[3] = 0x99;
        rig.Context.Font = rig.Font with { ColorMap = map };
        Assert.Equal((ushort)0x1299, rig.Engine.TranslateColor(0x1203));
        Assert.Equal((ushort)0x0007, rig.Engine.TranslateColor(0x0007));
    }

    [Fact]
    public void ACarriageReturnPutsTheCursorAtTheSurfacesLeftEdgeAndAnswersTheOldX()
    {
        var rig = new TextRig();
        rig.Context.X = 37;
        Assert.Equal((short)37, rig.Engine.CarriageReturn());
        Assert.Equal((short)TextRig.WindowLeft, rig.Context.X);
        Assert.Equal((short)TextRig.WindowLeft, rig.Surfaces.Active.Left);          // the context's surface is the active one
    }

    [Fact]
    public void ALineFeedThatFitsMovesDownByTheFontHeightAndBackToTheLeftEdge()
    {
        var rig = new TextRig();
        rig.Context.X = 33;
        Assert.False(rig.Engine.LineFeed());
        Assert.Equal(((short)TextRig.WindowLeft, (short)(TextRig.WindowTop + 8)), (rig.Context.X, rig.Context.Y));
    }

    [Fact]
    public void ALineFeedFitsWhileASecondLineStillFitsAboveTheBottom()
    {
        // the window spans rows 30..69 (40 rows) with an 8-row font: from y = 54 the new y 62 still leaves 62 + 8 - 1 = 69; from y = 55 it does not
        var rig = new TextRig();
        rig.Context.Y = 54;
        Assert.False(rig.Engine.LineFeed());
        Assert.Equal((short)62, rig.Context.Y);
        var pageBefore = (byte[])rig.Page.Pixels.Clone();
        rig.Context.Y = 55;
        Assert.False(rig.Engine.LineFeed());                                          // it scrolls instead
        Assert.Equal((short)55, rig.Context.Y);
        Assert.NotEqual(pageBefore, rig.Page.Pixels);
    }

    [Fact]
    public void AFullSurfaceScrollsUpByTheFontHeightAndFillsTheBottomWithTheBackgroundWord()
    {
        var rig = new TextRig();
        rig.Context.Y = 62;
        var before = (byte[])rig.Page.Pixels.Clone();
        Assert.False(rig.Engine.LineFeed());
        Assert.Equal((short)62, rig.Context.Y);
        for (var y = 0; y < 40; y++)
        {
            for (var x = 0; x < 40; x++)
            {
                var expected = y < 32 ? before[(TextRig.WindowTop + y + 8) * 320 + TextRig.WindowLeft + x] : (byte)5;       // the background word is 5, not mapped
                Assert.Equal(expected, rig.Page.Pixels[(TextRig.WindowTop + y) * 320 + TextRig.WindowLeft + x]);
            }
        }
        Assert.Equal(before[(TextRig.WindowTop - 1) * 320 + TextRig.WindowLeft], rig.Page.Pixels[(TextRig.WindowTop - 1) * 320 + TextRig.WindowLeft]);
    }

    [Fact]
    public void TheOverflowCallbackIsAskedWithTheOldXAndAZeroAnswerAbandonsTheLineFeed()
    {
        var rig = new TextRig();
        rig.Context.Y = 62;
        rig.Context.X = 33;
        var seenX = -1;
        rig.Context.Overflow = () =>
        {
            seenX = rig.Context.X;
            return false;
        };
        var before = (byte[])rig.Page.Pixels.Clone();
        Assert.True(rig.Engine.LineFeed());
        Assert.Equal(33, seenX);
        Assert.Equal((short)33, rig.Context.X);                                       // the old x stays
        Assert.Equal(before, rig.Page.Pixels);
    }

    [Fact]
    public void ACallbackThatAnswersYesLetsTheScrollGoOnAndTheCursorEndsAtTheLeftEdge()
    {
        var rig = new TextRig();
        rig.Context.Y = 62;
        rig.Context.X = 33;
        rig.Context.Overflow = () => true;
        var before = (byte[])rig.Page.Pixels.Clone();
        Assert.False(rig.Engine.LineFeed());
        Assert.Equal((short)TextRig.WindowLeft, rig.Context.X);
        Assert.NotEqual(before, rig.Page.Pixels);
    }

    [Fact]
    public void ADeferredScrollIsCountedInsteadOfDone()
    {
        var rig = new TextRig();
        rig.Context.Y = 62;
        rig.Engine.ScrollDeferred = 1;
        var before = (byte[])rig.Page.Pixels.Clone();
        Assert.True(rig.Engine.LineFeed());
        Assert.True(rig.Engine.LineFeed());
        Assert.Equal((ushort)2, rig.Engine.ScrollPending);
        Assert.Equal(before, rig.Page.Pixels);
        Assert.Equal((short)TextRig.WindowLeft, rig.Context.X);
    }

    [Fact]
    public void ACallbackThatChangesTheActiveContextMakesTheOtherOneScroll()
    {
        var rig = new TextRig();
        rig.Context.Y = 62;
        var other = new TextContext { Surface = rig.Window, X = 0, Y = 0, Font = rig.Font with { BackgroundColor = 0x77 } };
        rig.Context.Overflow = () =>
        {
            rig.Engine.Context = other;
            return true;
        };
        Assert.False(rig.Engine.LineFeed());
        Assert.Equal((short)TextRig.WindowLeft, other.X);                             // the new context is the one that was moved and scrolled with
        Assert.Equal((byte)0x77, rig.Page.Pixels[(TextRig.WindowTop + 39) * 320 + TextRig.WindowLeft]);
    }

    [Fact]
    public void TheLineClearFillsFromTheCursorToTheRightEdgeOneFontHeightDownWithTheMappedBackground()
    {
        var rig = new TextRig();
        var map = rig.Font.ColorMap.ToArray();
        map[5] = 0x42;
        rig.Context.Font = rig.Font with { ColorMap = map };
        rig.Context.X = TextRig.WindowLeft + 12;
        rig.Context.Y = TextRig.WindowTop + 16;
        var before = (byte[])rig.Page.Pixels.Clone();
        var slots = rig.Allocated;
        rig.Engine.ClearLine();
        for (var y = 0; y < 200; y++)
        {
            for (var x = 0; x < 320; x++)
            {
                var inside = x >= TextRig.WindowLeft + 12 && x <= TextRig.WindowLeft + 39 && y >= TextRig.WindowTop + 16 && y <= TextRig.WindowTop + 23;
                Assert.Equal(inside ? (byte)0x42 : before[y * 320 + x], rig.Page.Pixels[y * 320 + x]);
            }
        }
        Assert.Equal(slots, rig.Allocated);
    }

    [Fact]
    public void TheLineClearOfALineOutsideTheSurfaceDoesNothing()
    {
        var rig = new TextRig();
        rig.Context.Y = (short)(TextRig.WindowTop + 36);                              // the line would end on row 70, below the window
        var before = (byte[])rig.Page.Pixels.Clone();
        var slots = rig.Allocated;
        rig.Engine.ClearLine();
        Assert.Equal(before, rig.Page.Pixels);
        Assert.Equal(slots, rig.Allocated);
    }
}
