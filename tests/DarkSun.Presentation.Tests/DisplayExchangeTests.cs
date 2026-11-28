using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Tests;

/// <summary>The display exchange (sub_3F3B7, matched C): when it does nothing, and the order of what it does. No original case captured it.</summary>
public sealed class DisplayExchangeTests
{
    private static (DisplayExchange<string> Exchange, DrawContext Context, GuiCursor<string> Cursor, IndexedCanvas Shown, IndexedCanvas Work, GuiEboxHighlight Highlight, List<string> Flips) Create()
    {
        var surfaces = new GraphicsSurfaces(0x100, 0x2000);
        foreach (ushort page in new ushort[] { 0, 1 })
        {
            surfaces.SetLeft(page, 0);
            surfaces.SetTop(page, 0);
            surfaces.SetRight(page, 319);
            surfaces.SetBottom(page, 199);
        }
        var canvases = new SurfaceCanvases(surfaces);
        var shown = new IndexedCanvas(320, 200);
        var work = new IndexedCanvas(320, 200);
        canvases.Attach(0, shown);
        canvases.Attach(1, work);
        var context = new DrawContext(surfaces);
        var rig = new CursorRig();
        var cursor = new GuiCursor<string>(rig, rig, new GuiPointerState(), new GuiColors()) { ShownPage = 0, WorkPage = 1, DrawLocked = 1, EraseLocked = 1 };
        var highlight = new GuiEboxHighlight(rig, cursor);
        var flips = new List<string>();
        var exchange = new DisplayExchange<string>(context, cursor, highlight, new SurfacePageCopy(surfaces, canvases), () => flips.Add("flip"));
        return (exchange, context, cursor, shown, work, highlight, flips);
    }

    [Fact]
    public void NothingHappensWithoutARedrawRequest()
    {
        var (exchange, _, _, _, _, _, flips) = Create();

        exchange.Present();

        Assert.Empty(flips);
    }

    [Fact]
    public void NothingHappensWhileTheShownPageIsTheWorkPage()
    {
        var (exchange, _, cursor, _, _, _, flips) = Create();
        cursor.RedrawPending = 1;
        cursor.WorkPage = 0;

        exchange.Present();

        Assert.Empty(flips);
        Assert.Equal(1, cursor.RedrawPending);
    }

    [Fact]
    public void NothingHappensWhileTheExchangeIsDisabled()
    {
        var (exchange, _, cursor, _, _, _, flips) = Create();
        cursor.RedrawPending = 1;
        exchange.Enabled = 0;

        exchange.Present();

        Assert.Empty(flips);
        Assert.Equal(1, cursor.RedrawPending);
    }

    [Fact]
    public void ARequestedExchangeFlipsThePagesAndClearsTheRequest()
    {
        var (exchange, _, cursor, _, _, _, flips) = Create();
        cursor.RedrawPending = 1;

        exchange.Present();

        Assert.Equal(["flip"], flips);
        Assert.Equal(0, cursor.RedrawPending);
    }

    [Fact]
    public void TheShownPageIsCopiedOntoTheWorkPageAfterTheFlipOnlyWhenACopyIsPending()
    {
        var (exchange, context, cursor, shown, work, _, _) = Create();
        // the flip swaps what the two surfaces hold, so after it the shown page's pixels are the picture the work page must be brought level with
        shown.Pixels[5 * 320 + 7] = 0x42;
        cursor.RedrawPending = 1;

        exchange.Present();
        Assert.Equal(0, work.Pixels[5 * 320 + 7]);

        cursor.RedrawPending = 1;
        context.SetPending(image: 1, surface: 0, flag: 1);
        exchange.Present();
        Assert.Equal(0x42, work.Pixels[5 * 320 + 7]);
    }

    [Fact]
    public void WithPageFlippingTheCursorIsPutOnAndOffTheWorkPageAroundTheFlip()
    {
        var (exchange, _, cursor, _, _, _, flips) = Create();
        cursor.RedrawPending = 1;
        cursor.PageFlipping = 1;

        exchange.Present();

        Assert.Equal(["flip"], flips);
        Assert.Equal(0, cursor.RedrawPending);
    }
}
