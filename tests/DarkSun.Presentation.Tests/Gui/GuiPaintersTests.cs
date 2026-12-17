using System.Text;
using DarkSun.Content;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Presentation.Gui;

namespace DarkSun.Presentation.Tests.Gui;

/// <summary>
/// The product painters of the GUI stack (src/DarkSun.Presentation/Gui): the context-bound glyph draw (gfx_draw_glyph, read from the unpublished byte-exact C reconstruction), the
/// surface blit, fill and exclusive-or draws, the clipped widget and text painters and the cursor handlers. The original has no pixel capture of these routines
/// (oracle/contracts/presentation_gaps covers the list, font-width and bitmap-dimension leaves only), so the tests state what the symbolic assembly does on synthetic fonts and
/// bitmaps; the painters over the real font and the real stack are checked in GuiStackTests.
/// </summary>
public sealed class GuiPaintersTests
{
    private const int Marker = 9;

    // a page of 320 x 200, a text engine with the product glyph sink and a font of three glyphs: 'A' 3 x 2 (pixels 1..6), 'B' 3 x 2 with a zero pixel and a pixel of value 2, ' ' 2 wide
    private sealed class GlyphRig
    {
        public GlyphRig(int remapCount = 0, int delay = 0, Action? wait = null)
        {
            Surfaces = new GraphicsSurfaces(0x100, 0x4000);
            foreach (ushort page in new ushort[] { 0, 1 })
            {
                Surfaces.SetLeft(page, 0);
                Surfaces.SetTop(page, 0);
                Surfaces.SetRight(page, 319);
                Surfaces.SetBottom(page, 199);
            }
            Canvases = new SurfaceCanvases(Surfaces);
            Page = new IndexedCanvas(320, 200);
            Canvases.Attach(0, Page);
            Array.Fill(Page.Pixels, (byte)Marker);
            var glyphs = Enumerable.Range(0, 128).Select(c => c switch
            {
                'A' => new Glyph(3, [1, 2, 3, 4, 5, 6]),
                'B' => new Glyph(3, [0, 2, 0, 2, 0, 2]),
                ' ' => new Glyph(2, [0, 0, 0, 0]),
                _ => new Glyph(0, []),
            }).ToArray();
            var map = Enumerable.Range(0, 256).Select(i => (byte)(i + 100)).ToArray();
            map[2] = Font.Transparent;
            Font = new Font(2, 0, remapCount, map, glyphs);
            Engine = new TextEngine(Surfaces, Canvases);
            Sink = new GuiGlyphSink(Engine, Surfaces, Canvases, wait);
            Engine.Glyphs = Sink;
            Context = new TextContext { Surface = 0, X = 10, Y = 20, Font = Font, Delay = (ushort)delay };
            Engine.Context = Context;
        }

        public GraphicsSurfaces Surfaces { get; }

        public SurfaceCanvases Canvases { get; }

        public IndexedCanvas Page { get; }

        public Font Font { get; }

        public TextEngine Engine { get; }

        public GuiGlyphSink Sink { get; }

        public TextContext Context { get; }

        public byte At(int x, int y) => Page.Pixels[y * 320 + x];

        public bool Drawn(int x, int y) => Page.Covered[y * 320 + x];
    }

    [Fact]
    public void AGlyphWithNoRemapIsWrittenRawAndAdvancesTheCursorByItsWidth()
    {
        var rig = new GlyphRig();
        rig.Sink.Draw('A');
        Assert.Equal(new byte[] { 1, 2, 3 }, Enumerable.Range(10, 3).Select(x => rig.At(x, 20)));
        Assert.Equal(new byte[] { 4, 5, 6 }, Enumerable.Range(10, 3).Select(x => rig.At(x, 21)));
        Assert.Equal(13, rig.Context.X);
        Assert.Equal(20, rig.Context.Y);
        Assert.Equal(Marker, rig.At(13, 20));
        Assert.Equal(Marker, rig.At(10, 22));
    }

    [Fact]
    public void ARawGlyphWritesItsZeroPixelsToo()
    {
        var rig = new GlyphRig();
        rig.Sink.Draw('B');
        Assert.Equal(new byte[] { 0, 2, 0 }, Enumerable.Range(10, 3).Select(x => rig.At(x, 20)));
        Assert.True(rig.Drawn(10, 20));
    }

    [Fact]
    public void ARemappedGlyphGoesThroughTheColourMapAndSkipsTheTransparentEntry()
    {
        var rig = new GlyphRig(remapCount: 1);
        rig.Sink.Draw('B');
        Assert.Equal(100, rig.At(10, 20));
        Assert.Equal(Marker, rig.At(11, 20));
        Assert.False(rig.Drawn(11, 20));
        Assert.Equal(100, rig.At(12, 20));
        Assert.False(rig.Drawn(10, 21));
        Assert.Equal(100, rig.At(11, 21));
    }

    [Fact]
    public void ACharacterBeyondTheGlyphCountOrOfNoWidthDrawsNothing()
    {
        var rig = new GlyphRig();
        rig.Sink.Draw(200);
        rig.Sink.Draw('C');
        Assert.Equal((10, 20), (rig.Context.X, rig.Context.Y));
        Assert.All(rig.Page.Covered.Take(320 * 40), covered => Assert.False(covered));
    }

    [Fact]
    public void ALineFeedAndACarriageReturnAreHandledBeforeAnyGlyphTest()
    {
        var rig = new GlyphRig();
        rig.Sink.Draw('A');
        rig.Sink.Draw(0x0D);
        Assert.Equal((0, 20), (rig.Context.X, rig.Context.Y));
        rig.Sink.Draw(0x0A);
        Assert.Equal((0, 22), (rig.Context.X, rig.Context.Y));
    }

    [Fact]
    public void AGlyphThatWouldPassTheRightEdgeWrapsToTheNextLine()
    {
        var rig = new GlyphRig();
        rig.Context.X = 318;
        rig.Sink.Draw('A');
        Assert.Equal(new byte[] { 1, 2, 3 }, Enumerable.Range(0, 3).Select(x => rig.At(x, 22)));
        Assert.Equal((3, 22), (rig.Context.X, rig.Context.Y));
        Assert.Equal(Marker, rig.At(318, 20));
    }

    [Fact]
    public void AGlyphThatEndsAtTheRightEdgeIsDrawnAndTheCursorStaysOnTheEdge()
    {
        var rig = new GlyphRig();
        rig.Context.X = 317;
        rig.Sink.Draw('A');
        Assert.Equal(1, rig.At(317, 20));
        Assert.Equal(3, rig.At(319, 20));
        Assert.Equal(319, rig.Context.X);
    }

    [Fact]
    public void ARefusedLineFeedDrawsNothing()
    {
        var rig = new GlyphRig();
        rig.Context.X = 318;
        rig.Context.Y = 197;
        rig.Context.Overflow = () => false;
        rig.Sink.Draw('A');
        Assert.All(rig.Page.Covered, covered => Assert.False(covered));
        Assert.Equal(197, rig.Context.Y);
    }

    [Fact]
    public void TheCharacterDelayWaitsOnceForEachUnit()
    {
        var waits = 0;
        var rig = new GlyphRig(delay: 3, wait: () => waits++);
        rig.Sink.Draw('A');
        Assert.Equal(3, waits);
        rig.Sink.Draw(' ');
        Assert.Equal(6, waits);
        rig.Sink.Draw('C');
        Assert.Equal(6, waits);
    }

    [Fact]
    public void TheGlyphDrawOfASubSurfaceWritesAtTheSurfacesOrigin()
    {
        var rig = new GlyphRig();
        var window = rig.Surfaces.CreateSub(0, 40, 60, 80, 90);
        rig.Context.Surface = window;
        rig.Context.X = 41;
        rig.Context.Y = 61;
        rig.Sink.Draw('A');
        Assert.Equal(1, rig.At(41, 61));
        Assert.Equal(6, rig.At(43, 62));
        Assert.Equal(44, rig.Context.X);
    }

    // ---- surface drawing ----

    // a 4 x 2 frame: row 0 columns 0..2 are 0x11 0x12 0x13, row 1 columns 1..2 are 0x21; 4 bytes of leading dword, the frame count, the frame table and the frame
    private static GuiBitmap SmallBitmap()
    {
        byte[] bytes =
        [
            0, 0, 0, 0, 1, 0, 10, 0, 0, 0,
            4, 0, 2, 0,
            0, 0x00, 0x80, 3, 4, 0x04, 0x11, 0x12, 0x13,
            1, 0x01, 0x80, 2, 2, 0x03, 0x21,
            0xFF,
        ];
        return new GuiBitmap(bytes);
    }

    private sealed class SurfaceRig
    {
        public SurfaceRig()
        {
            Surfaces = new GraphicsSurfaces(0x100, 0x4000);
            Surfaces.SetLeft(0, 0);
            Surfaces.SetTop(0, 0);
            Surfaces.SetRight(0, 319);
            Surfaces.SetBottom(0, 199);
            Canvases = new SurfaceCanvases(Surfaces);
            Page = new IndexedCanvas(320, 200);
            Canvases.Attach(0, Page);
            Drawing = new GuiSurfaceDrawing(Surfaces, Canvases, new SurfacePainter(Surfaces, Canvases));
        }

        public GraphicsSurfaces Surfaces { get; }

        public SurfaceCanvases Canvases { get; }

        public IndexedCanvas Page { get; }

        public GuiSurfaceDrawing Drawing { get; }

        public byte At(int x, int y) => Page.Pixels[y * 320 + x];

        public bool Drawn(int x, int y) => Page.Covered[y * 320 + x];
    }

    [Fact]
    public void ABitmapFrameIsBlittedWhereItIsCovered()
    {
        var rig = new SurfaceRig();
        rig.Drawing.DrawBitmap(0, 10, 20, 0, SmallBitmap(), 0);
        Assert.Equal(new byte[] { 0x11, 0x12, 0x13 }, Enumerable.Range(10, 3).Select(x => rig.At(x, 20)));
        Assert.False(rig.Drawn(13, 20));
        Assert.False(rig.Drawn(10, 21));
        Assert.Equal(new byte[] { 0x21, 0x21 }, Enumerable.Range(11, 2).Select(x => rig.At(x, 21)));
        Assert.Equal(7, rig.Page.Covered.Count(c => c) + 2);
    }

    [Fact]
    public void FlagBitOneMirrorsHorizontallyAndBitTwoVertically()
    {
        var horizontal = new SurfaceRig();
        horizontal.Drawing.DrawBitmap(0, 10, 20, 1, SmallBitmap(), 0);
        Assert.False(horizontal.Drawn(10, 20));
        Assert.Equal(new byte[] { 0x13, 0x12, 0x11 }, Enumerable.Range(11, 3).Select(x => horizontal.At(x, 20)));
        var vertical = new SurfaceRig();
        vertical.Drawing.DrawBitmap(0, 10, 20, 2, SmallBitmap(), 0);
        Assert.Equal(new byte[] { 0x21, 0x21 }, Enumerable.Range(11, 2).Select(x => vertical.At(x, 20)));
        Assert.Equal(new byte[] { 0x11, 0x12, 0x13 }, Enumerable.Range(10, 3).Select(x => vertical.At(x, 21)));
    }

    [Fact]
    public void ABitmapIsCutByTheSurfacesRectangle()
    {
        var rig = new SurfaceRig();
        var window = rig.Surfaces.CreateSub(0, 11, 20, 11, 20);
        rig.Drawing.DrawBitmap(window, 10, 20, 0, SmallBitmap(), 0);
        Assert.Equal(1, rig.Page.Covered.Count(c => c));
        Assert.Equal(0x12, rig.At(11, 20));
    }

    [Fact]
    public void ANegativeSurfaceANullBitmapOrAMissingFrameDrawsNothing()
    {
        var rig = new SurfaceRig();
        rig.Drawing.DrawBitmap(-1, 10, 20, 0, SmallBitmap(), 0);
        rig.Drawing.DrawBitmap(0, 10, 20, 0, null!, 0);
        rig.Drawing.DrawBitmap(0, 10, 20, 0, SmallBitmap(), 5);
        Assert.All(rig.Page.Covered, covered => Assert.False(covered));
    }

    [Fact]
    public void TheBitmapMeasuresAreTheFramesAndMinusOneForAMissingFrame()
    {
        var rig = new SurfaceRig();
        var bitmap = SmallBitmap();
        Assert.Equal((4, 2), (rig.Drawing.BitmapWidth(bitmap, 0), rig.Drawing.BitmapHeight(bitmap, 0)));
        Assert.Equal((-1, -1), (rig.Drawing.BitmapWidth(bitmap, 1), rig.Drawing.BitmapHeight(bitmap, 1)));
        Assert.Equal(1, bitmap.FrameCount);
    }

    [Fact]
    public void TheFillCoversTheRectangleWithItsEdgesAndStopsAtTheSurface()
    {
        var rig = new SurfaceRig();
        rig.Drawing.FillRect(0, 5, 6, 8, 7, 3);
        Assert.Equal(4 * 2, rig.Page.Covered.Count(c => c));
        Assert.Equal(3, rig.At(8, 7));
        var window = rig.Surfaces.CreateSub(0, 100, 100, 101, 101);
        rig.Drawing.FillRect(window, 90, 90, 120, 120, 4);
        Assert.Equal(4, rig.Page.Covered.Skip(100 * 320).Count(c => c));
    }

    // the original's exclusive-or reads the group's first pixel (plane 0) and writes the point (SurfacePainter.XorPixel, BUG): a level line is drawn from its second
    // point when the rows are equal, here right to left, so each group's first pixel is read before it changes and the first drawing is the plain exclusive-or;
    // the second drawing restores only what reads an unchanged first pixel
    [Fact]
    public void TheExclusiveOrPixelAndLineDrawTwiceDoNotRestoreColumnsReadThroughAnUntouchedGroupStart()
    {
        var rig = new SurfaceRig();
        Array.Fill(rig.Page.Pixels, (byte)0x15);
        rig.Drawing.XorPixel(0, 3, 4, 0x0F);
        Assert.Equal(0x1A, rig.At(3, 4));
        rig.Drawing.XorLine(0, 10, 10, 20, 10, 0x0F);
        rig.Drawing.XorLine(0, 30, 10, 30, 15, 0x0F);
        Assert.All(Enumerable.Range(10, 11), x => Assert.Equal(0x1A, rig.At(x, 10)));
        Assert.All(Enumerable.Range(10, 6), y => Assert.Equal(0x1A, rig.At(30, y)));
        Assert.Equal(0x15, rig.At(21, 10));
        Assert.Equal(0x15, rig.At(30, 16));
        rig.Drawing.XorPixel(0, 3, 4, 0x0F);
        rig.Drawing.XorLine(0, 10, 10, 20, 10, 0x0F);
        rig.Drawing.XorLine(0, 30, 10, 30, 15, 0x0F);
        // (3, 4), (10, 10), (11, 10) and the column x = 30 read a first pixel the drawing never touched (x = 0, 8 and 28), so they keep the exclusive-or
        Assert.Equal(0x1A, rig.At(3, 4));
        Assert.Equal(0x1A, rig.At(10, 10));
        Assert.Equal(0x1A, rig.At(11, 10));
        Assert.All(Enumerable.Range(10, 6), y => Assert.Equal(0x1A, rig.At(30, y)));
        Assert.All(Enumerable.Range(12, 9), x => Assert.Equal(0x15, rig.At(x, 10)));
        Assert.Equal(320 * 200 - 9, rig.Page.Pixels.Count(p => p == 0x15));
    }

    [Fact]
    public void ADiagonalExclusiveOrLineTouchesBothEndsOnce()
    {
        var rig = new SurfaceRig();
        rig.Drawing.XorLine(0, 10, 10, 15, 15, 0xFF);
        Assert.Equal(6, rig.Page.Pixels.Count(p => p == 0xFF));
        Assert.Equal(0xFF, rig.At(10, 10));
        Assert.Equal(0xFF, rig.At(15, 15));
        rig.Drawing.XorLine(0, 40, 40, 40, 40, 0xFF);
        Assert.Equal(0xFF, rig.At(40, 40));
    }

    // the frame's four lines through the original's exclusive-or (see above): the top line runs right to left (its rows are equal, so it starts at the second point),
    // the bottom one left to right from (10, 15), so its pixels after a changed group start read that start back and become 0
    [Fact]
    public void TheRubberBandFrameXorsItsFourEdgesThroughTheGroupStarts()
    {
        var rig = new SurfaceRig();
        var colors = new GuiColors();
        colors.Set(1, 0x14);
        colors.Set(8, 0x34);
        GuiOutline.Draw(rig.Drawing, 0, colors, 10, 10, 20, 15);
        var value = (byte)(0x14 ^ 0x34);
        Assert.All(Enumerable.Range(10, 11), x => Assert.Equal(value, rig.At(x, 10)));
        Assert.All(Enumerable.Range(11, 5), y => Assert.Equal(value, rig.At(20, y)));
        Assert.All(Enumerable.Range(11, 4), y => Assert.Equal(value, rig.At(10, y)));
        Assert.All(new[] { 10, 11, 12, 16 }, x => Assert.Equal(value, rig.At(x, 15)));
        Assert.All(new[] { 13, 14, 15, 17, 18, 19 }, x => Assert.Equal(0, rig.At(x, 15)));
        Assert.Equal(11 + 5 + 4 + 4, rig.Page.Pixels.Count(p => p == value));
        GuiOutline.Draw(rig.Drawing, 0, colors, 10, 10, 20, 15);
        // the top line's left end reads x = 8, which no edge touches: the second drawing does not erase it
        Assert.Equal(value, rig.At(10, 10));
        Assert.Equal(value, rig.At(11, 10));
    }

    // ---- the clipped painters over the real font ----

    private static GuiStack? Stack()
    {
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")))
        {
            return null;
        }
        var stack = GuiStack.Create(GuiGameResources.Open(folder));
        stack.Draw.ClipRegion.SetToRectangle(new GuiRectangle(0, 0, 319, 199));
        // the stack shows the wait cursor at (0, 0) once it is made; the drawing tests start from a blank screen
        Array.Clear(stack.Screen.Pixels);
        Array.Clear(stack.Screen.Covered);
        return stack;
    }

    private static List<(int X, int Y)> Covered(GuiStack stack, Func<int, int, bool>? within = null) =>
        Enumerable.Range(0, stack.Screen.Pixels.Length).Where(at => stack.Screen.Covered[at] && (within?.Invoke(at % 320, at / 320) ?? true)).Select(at => (at % 320, at / 320)).ToList();

    [Fact]
    public void TheWidgetPrimitivesAreShiftedByTheOriginAndCutByTheClipList()
    {
        if (Stack() is not { } stack)
        {
            return;
        }
        stack.Draw.SetOrigin(5, 5);
        stack.Draw.ClipRegion.SetToRectangle(new GuiRectangle(0, 0, 12, 12));
        stack.Widgets.FillRect(0, 0, 10, 10, 7);
        // the fill runs from (5, 5) to (15, 15) and the clip keeps columns and rows up to 12
        Assert.Equal(8 * 8, Covered(stack).Count);
        Assert.Equal((12, 12), Covered(stack).Max());
        Assert.All(Covered(stack), p => Assert.Equal(7, stack.Screen.Pixels[p.Y * 320 + p.X]));
    }

    [Fact]
    public void ALineAPointAndAFrameAreDrawnInTheirColour()
    {
        if (Stack() is not { } stack)
        {
            return;
        }
        stack.Widgets.Line(10, 10, 20, 10, 3);
        stack.Widgets.Point(40, 40, 4);
        stack.Widgets.FrameRect(100, 100, 110, 105, 5);
        Assert.Equal(11, Covered(stack, (x, y) => y == 10).Count);
        Assert.Equal(4, stack.Screen.Pixels[40 * 320 + 40]);
        Assert.Equal(5, stack.Screen.Pixels[100 * 320 + 105]);
        Assert.Equal(0, stack.Screen.Pixels[102 * 320 + 105]);
        Assert.True(stack.Screen.Covered[105 * 320 + 110]);
    }

    [Fact]
    public void ABitmapFrameThroughTheWidgetPainterIsClippedAndANullBitmapIsRefused()
    {
        if (Stack() is not { } stack)
        {
            return;
        }
        Assert.Equal(-1, stack.Widgets.DrawBitmap(0, 0, 0, null, 0));
        var icon = stack.Resources.LoadGuiBitmap("ICON", 0x32CE)!;
        Assert.Equal(0, stack.Widgets.DrawBitmap(30, 40, 0, icon, 0));
        Assert.True(Covered(stack).Count > 100);
        Assert.Equal(icon.FrameCount, stack.Widgets.FrameCount(icon));
        Assert.Equal(stack.Fonts.FontHeight, stack.Widgets.CaptionFontHeight);
    }

    [Fact]
    public void ACaptionIsDrawnInItsInkInsideTheClipAndNowhereElse()
    {
        if (Stack() is not { } stack)
        {
            return;
        }
        stack.Text.SelectUiFont();
        stack.Text.DrawText(10, 10, 0xFD, 0x2F, Encoding.Latin1.GetBytes("Hi"));
        var width = stack.Text.TextWidth("Hi"u8);
        var height = stack.Fonts.FontHeight;
        var drawn = Covered(stack);
        Assert.NotEmpty(drawn);
        Assert.All(drawn, p => Assert.True(p.X >= 10 && p.X < 10 + width && p.Y >= 10 && p.Y < 10 + height));
        Assert.All(drawn, p => Assert.Equal(0x2F, stack.Screen.Pixels[p.Y * 320 + p.X] is var colour && colour != 0 ? 0x2F : 0));
        Assert.Equal(0x2F, stack.Fonts.ColorOf(stack.Text.CaptionInk));
        Assert.Equal(0, stack.Fonts.ColorOf(0));

        var clipped = Stack()!;
        clipped.Draw.ClipRegion.SetToRectangle(new GuiRectangle(0, 0, 12, 100));
        clipped.Text.SelectUiFont();
        clipped.Text.DrawText(10, 10, 0xFD, 0x2F, Encoding.Latin1.GetBytes("Hi"));
        Assert.NotEmpty(Covered(clipped));
        Assert.All(Covered(clipped), p => Assert.True(p.X <= 12));
    }

    [Fact]
    public void TheWindowTextPrintsGlyphsAndNumbersAtThePenAndAdvancesIt()
    {
        if (Stack() is not { } stack)
        {
            return;
        }
        stack.Text.SelectUiFont();
        stack.Text.SetTextPosition(50, 60);
        stack.Text.DrawGlyph('H');
        Assert.Equal(50 + stack.Text.GlyphWidth('H'), stack.TextContext.X);
        stack.Text.DrawFormatted("%d", (short)-42);
        var digits = stack.Fonts.TextWidth("-42"u8);
        Assert.Equal(50 + stack.Text.GlyphWidth('H') + digits, stack.TextContext.X);
        Assert.Equal(60, stack.TextContext.Y);
        Assert.NotEmpty(Covered(stack));
        stack.Text.DrawFormatted("%P", null);
        stack.Text.MarkDirty(50, 60, 80, 70);
    }

    [Fact]
    public void ARemapOfTheFontColourChangesBothShapesAndThePrintedPixels()
    {
        if (Stack() is not { } stack)
        {
            return;
        }
        stack.Text.SelectUiFont();
        stack.Text.RemapFontColor(0x14, 0x77);
        Assert.Equal(0x77, stack.Fonts.ColorOf(0x14));
        Assert.Same(stack.Fonts.Text, stack.TextContext.Font);
        Assert.Equal(1, stack.TextContext.Font!.RemapCount);
        stack.Text.SetTextPosition(10, 10);
        stack.Text.DrawGlyph('H');
        Assert.Contains(Covered(stack), p => stack.Screen.Pixels[p.Y * 320 + p.X] == 0x77);
    }

    // ---- the cursor handlers ----

    [Fact]
    public void AControlsCursorHandlersAreCalledOnlyForThatControl()
    {
        var handlers = new GuiCursorHandlers();
        var window = new object();
        var control = new GuiControlRecord("APFM", 7, 0, 0, 10, 10, Callback: window);
        var other = new GuiControlRecord("APFM", 8, 0, 0, 10, 10, Callback: window);
        var drawn = new List<(int, int, int)>();
        var erased = 0;
        handlers.Draw(control, 1, 2, 3);
        Assert.False(handlers.Erase(control));
        handlers.Register(control, (page, x, y) => drawn.Add((page, x, y)), () => erased++);

        handlers.Draw(control, 1, 2, 3);
        handlers.Draw(other, 4, 5, 6);
        handlers.Draw(null, 4, 5, 6);

        Assert.Equal([(1, 2, 3)], drawn);
        Assert.True(handlers.Erase(control));
        Assert.False(handlers.Erase(other));
        Assert.False(handlers.Erase(null));
        Assert.Equal(1, erased);
        handlers.Register(control, null, null);
        Assert.False(handlers.Erase(control));
    }
}
