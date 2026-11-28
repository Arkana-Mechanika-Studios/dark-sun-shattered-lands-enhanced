using System.Buffers.Binary;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Tests;

/// <summary>
/// The glyph draw (sub_3EF20, matched C) and the formatted string draw (sub_3F0C4, symbolic assembly read against the disassembly). No original case captured them; the
/// expectations are worked out from the code.
/// </summary>
public sealed class ClippedTextTests
{
    // a font: height 3, colour map entry 1 = 0x21 and 2 = 0x22 (0 stays transparent); 'A' is 2 wide: rows (1 0) (2 2) (1 1); 'B' is 1 wide: (2) (2) (2)
    private static byte[] Font()
    {
        var resource = new byte[2000];
        BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(2), 3);
        resource[8 + 1] = 0x21;
        resource[8 + 2] = 0x22;
        var at = 0x400;
        void Glyph(char character, ushort width, params byte[] pixels)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(0x108 + 2 * character), (ushort)at);
            BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(at), width);
            pixels.CopyTo(resource, at + 2);
            at += 2 + pixels.Length;
        }
        Glyph('A', 2, 1, 0, 2, 2, 1, 1);
        Glyph('B', 1, 2, 2, 2);
        Glyph(' ', 1, 0, 0, 0);
        return resource;
    }

    private static (ClippedText<string> Text, DrawContext Context, IndexedCanvas Page, CursorRig Rig, GuiCursor<string> Cursor, DisplayDirtyRegion<string> Region, byte[] Font) Create()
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
        var page0 = new IndexedCanvas(320, 200);
        canvases.Attach(0, page0);
        canvases.Attach(1, new IndexedCanvas(320, 200));
        var font = Font();
        var context = new DrawContext(surfaces);
        context.Initialise(new UiFont(font));
        context.SetPending(image: 0, surface: 0, flag: 0);
        var rig = new CursorRig();
        var cursor = new GuiCursor<string>(rig, rig, new GuiPointerState(), new GuiColors()) { ShownPage = 0, WorkPage = 1 };
        var region = new DisplayDirtyRegion<string>(cursor, rig);
        return (new ClippedText<string>(context, new SurfacePainter(surfaces, canvases), region), context, page0, rig, cursor, region, font);
    }

    private static void Clip(DrawContext context, params GuiRectangle[] rectangles)
    {
        foreach (var rectangle in rectangles)
        {
            context.ClipRegion.Add(rectangle);
        }
        GuiRegionBounds.Recompute(context.ClipRegion);
    }

    private static Dictionary<(int X, int Y), byte> Drawn(IndexedCanvas canvas) =>
        Enumerable.Range(0, canvas.Covered.Length).Where(k => canvas.Covered[k]).ToDictionary(k => (k % canvas.Width, k / canvas.Width), k => canvas.Pixels[k]);

    [Fact]
    public void AGlyphDrawsItsPixelsThroughTheColourMapSkippingTransparentOnesAndMovesTheCursor()
    {
        var (text, context, page, _, _, _, _) = Create();
        context.GlyphClip = new GuiRectangle(0, 0, 319, 199);
        context.TextX = 10;
        context.TextY = 20;

        Assert.Equal(0, text.Glyph((byte)'A'));

        Assert.Equal(new Dictionary<(int, int), byte>
        {
            [(10, 20)] = 0x21,
            [(10, 21)] = 0x22,
            [(11, 21)] = 0x22,
            [(10, 22)] = 0x21,
            [(11, 22)] = 0x21,
        }, Drawn(page));
        Assert.Equal(12, context.TextX);
        Assert.Equal(20, context.TextY);
    }

    [Fact]
    public void AGlyphIsCutToTheClipRectangleButTheCursorStillMovesOn()
    {
        var (text, context, page, _, _, _, _) = Create();
        context.GlyphClip = new GuiRectangle(11, 0, 319, 21);
        context.TextX = 10;
        context.TextY = 20;

        text.Glyph((byte)'A');

        // only the column 11 of the rows 20 and 21 is inside; (11, 20) is transparent
        Assert.Equal(new Dictionary<(int, int), byte> { [(11, 21)] = 0x22 }, Drawn(page));
        Assert.Equal(12, context.TextX);
    }

    [Fact]
    public void ACharacterWithoutAGlyphHasWidthZeroAndDrawsNothing()
    {
        var (text, context, page, _, _, _, _) = Create();
        context.GlyphClip = new GuiRectangle(0, 0, 319, 199);
        context.TextX = 10;
        context.TextY = 20;

        text.Glyph((byte)'Z');

        Assert.Empty(Drawn(page));
        Assert.Equal(10, context.TextX);
    }

    [Fact]
    public void AStringIsDrawnGlyphAfterGlyphAndTheCoveredAreaIsReportedOnce()
    {
        var (text, context, page, rig, _, region, _) = Create();
        Clip(context, new GuiRectangle(0, 0, 319, 199));
        region.Bracket = 1;

        Assert.Equal(0, text.Format(10, 20, "AB"u8));

        var drawn = Drawn(page);
        Assert.Equal(0x21, drawn[(10, 20)]);
        Assert.Equal(0x22, drawn[(12, 20)]);         // the B starts at column 12
        Assert.Equal(0x22, drawn[(12, 22)]);
        Assert.Equal(13, context.TextX);
        // the box from the starting column to the cursor, rows 20 to 22 (the height 3 minus one)
        Assert.Equal(["sub 0 10,20,13,22", "sub 1 10,20,13,22", "copy 11>10", "delete 10", "delete 11"], rig.Calls);
    }

    [Fact]
    public void TheOriginShiftsTheStringAndTheEmptyStringReportsNothing()
    {
        var (text, context, page, rig, _, region, _) = Create();
        Clip(context, new GuiRectangle(0, 0, 319, 199));
        context.SetOrigin(100, 50);
        region.Bracket = 1;

        text.Format(0, 0, "B"u8);
        text.Format(0, 0, ""u8);

        Assert.Equal(new Dictionary<(int, int), byte> { [(100, 50)] = 0x22, [(100, 51)] = 0x22, [(100, 52)] = 0x22 }, Drawn(page));
        Assert.Single(rig.Calls, c => c.StartsWith("sub 0", StringComparison.Ordinal));
    }

    [Fact]
    public void ThePercentCharacterDrawsTheNextArgumentAndThePercentStringDrawsItsText()
    {
        var (text, context, page, _, _, _, _) = Create();
        Clip(context, new GuiRectangle(0, 0, 319, 199));

        text.Format(0, 0, "%c%s"u8, (ushort)'B', "AB");

        // B at 0, then A at 1 and B at 3
        var drawn = Drawn(page);
        Assert.Equal(0x22, drawn[(0, 0)]);
        Assert.Equal(0x21, drawn[(1, 0)]);
        Assert.Equal(0x22, drawn[(3, 0)]);
        Assert.Equal(4, context.TextX);
    }

    [Fact]
    public void TheColourEscapeSetsAFontColourFromTwoArguments()
    {
        var (text, context, page, _, _, _, font) = Create();
        Clip(context, new GuiRectangle(0, 0, 319, 199));

        text.Format(0, 0, "%CB"u8, (ushort)2, (ushort)0x2F);

        Assert.Equal(0x2F, font[8 + 2]);
        Assert.Equal(0x2F, Drawn(page)[(0, 0)]);
    }

    [Fact]
    public void AnUnknownEscapeAndThePEscapeAreDropped()
    {
        var (text, context, page, _, _, _, _) = Create();
        Clip(context, new GuiRectangle(0, 0, 319, 199));

        text.Format(0, 0, "%x%PB"u8);

        // the follower of the percent sign is dropped with it: only the B is drawn, at column 0
        Assert.Equal(0x22, Drawn(page)[(0, 0)]);
        Assert.Equal(1, context.TextX);
    }

    [Fact]
    public void TheStringIsDrawnOncePerClipRectangleItTouchesWithTheArgumentsReadAgain()
    {
        var (text, context, page, _, _, _, _) = Create();
        Clip(context, new GuiRectangle(0, 0, 0, 199), new GuiRectangle(2, 0, 319, 199));

        // the box is the raw format's width (the A's 2, the controls have no glyph) by the height: it touches both rectangles
        text.Format(0, 0, "A%c"u8, (ushort)'B');

        // the first pass draws the A's first column and the B outside its rectangle; the second pass draws the B only
        Assert.Equal(new Dictionary<(int, int), byte>
        {
            [(0, 0)] = 0x21,
            [(0, 1)] = 0x22,
            [(0, 2)] = 0x21,
            [(2, 0)] = 0x22,
            [(2, 1)] = 0x22,
            [(2, 2)] = 0x22,
        }, Drawn(page));
        Assert.Equal(3, context.TextX);
    }

    [Fact]
    public void ANullFontRefusesTheCalls()
    {
        var (text, context, _, _, _, _, _) = Create();
        context.ActiveFont = null;

        Assert.Throws<InvalidOperationException>(() => text.Glyph((byte)'A'));
        Assert.Throws<InvalidOperationException>(() => text.Format(0, 0, "A"u8));
    }
}
