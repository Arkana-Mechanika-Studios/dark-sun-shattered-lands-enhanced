using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Gui;

/// <summary>
/// The drawing the widget routines (frames, buttons, menus) do: lines, filled and outlined rectangles, points and bitmap frames, each cut by the clip list, shifted by the draw
/// origin and reported to the display exchange as changed.
/// </summary>
/// <param name="shapes">the clipped line, fill, outline and point draws</param>
/// <param name="bitmaps">the clipped bitmap draw</param>
/// <param name="fonts">the UI font, whose height the caption leaves room for</param>
// orig: sub_3E9B4 exe 0x33DB4 (Line), sub_3EAFD exe 0x33EFD (FillRect), sub_3EC46 exe 0x34046 (FrameRect), sub_3F28C exe 0x3468C (Point), sub_3ED8F exe 0x3418F (DrawBitmap), sub_1FF06
// exe 0x15306 (FrameCount) and sub_38473 exe 0x2D873 (CaptionFontHeight), all behind ClippedShapeDraw and ClippedBitmapDraw; tests: GuiWidgetPainterTests
// orig: the caption font is the font record at DS:A06D, not the resident GUI font record the text draw uses; sub_3531B stores FONT/100 into DS:A06D
public sealed class GuiWidgetPainter(ClippedShapeDraw<GuiBitmap> shapes, ClippedBitmapDraw<GuiBitmap> bitmaps, GuiFontSet fonts) : IGuiWidgetPainter
{
    private readonly ClippedShapeDraw<GuiBitmap> _shapes = shapes ?? throw new ArgumentNullException(nameof(shapes));
    private readonly ClippedBitmapDraw<GuiBitmap> _bitmaps = bitmaps ?? throw new ArgumentNullException(nameof(bitmaps));
    private readonly GuiFontSet _fonts = fonts ?? throw new ArgumentNullException(nameof(fonts));

    /// <inheritdoc />
    public void Line(int x0, int y0, int x1, int y1, int color) => _shapes.Line(x0, y0, x1, y1, color);

    /// <inheritdoc />
    public void FillRect(int x0, int y0, int x1, int y1, int color) => _shapes.FillRect(x0, y0, x1, y1, color);

    /// <inheritdoc />
    public void FrameRect(int x0, int y0, int x1, int y1, int color) => _shapes.Outline(x0, y0, x1, y1, color);

    /// <inheritdoc />
    public void Point(int x, int y, int color) => _shapes.Plot(x, y, color);

    /// <inheritdoc />
    public int DrawBitmap(int x, int y, int mode, object? bitmap, int frame) => _bitmaps.Draw(x, y, mode, bitmap as GuiBitmap, frame);

    /// <inheritdoc />
    public int FrameCount(object bitmap) => ((GuiBitmap)bitmap).FrameCount;

    /// <inheritdoc />
    public int CaptionFontHeight => _fonts.FontHeight;
}
