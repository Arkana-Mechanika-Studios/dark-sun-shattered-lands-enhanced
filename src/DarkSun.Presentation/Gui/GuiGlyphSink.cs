namespace DarkSun.Presentation.Gui;

/// <summary>
/// The context-bound glyph draw the text formatter and the window text writer print through: it prints one character at the active text context's cursor, wraps to the next line
/// when the glyph would pass the surface's right edge, and moves the cursor.
/// </summary>
/// <param name="engine">the text engine whose active context is drawn with and whose carriage return and line feed are used</param>
/// <param name="surfaces">the surface table</param>
/// <param name="canvases">the pixels behind the surfaces</param>
/// <param name="waitRetrace">called once for each unit of the context's character delay (the original waits for a vertical retrace); none means no wait</param>
// orig: gfx_draw_glyph sub_1F1C1 exe 0x145C1 (symbolic assembly the unpublished byte-exact C reconstruction, 598 bytes): the context and the active and backing surfaces are cached; 0x0A is the
// line feed and 0x0D the carriage return (before any glyph test); a character at or above the font's glyph count or a glyph of width 0 draws nothing; a glyph that would end past the
// active right edge (width + x - 1 above it) first makes the line feed, and when the line feed is refused (the carry flag) nothing is drawn; the glyph is written column by column,
// row-major source, with no clipping against the surface other than the line feed; the raw pixel bytes when the font's remap count (+6) is 0, else the colour map entry (+8) with 0xFF
// transparent; the cursor then moves right by the glyph width, held at the active right edge, and the character delay is waited out; tests: GuiGlyphSinkTests
// DIVERGENCE: the pixels go through the surface canvases (the canvas pixel of the backing surface's origin) and a pixel outside the canvas is dropped; the original writes the
// planes at the offset the pitch gives, whatever lies there. The vertical retrace wait is the callback.
public sealed class GuiGlyphSink(TextEngine engine, GraphicsSurfaces surfaces, SurfaceCanvases canvases, Action? waitRetrace = null) : IGlyphSink
{
    private const ushort LineFeedCharacter = 0x0A;
    private const ushort CarriageReturnCharacter = 0x0D;
    private const byte Transparent = 0xFF;

    private readonly TextEngine _engine = engine ?? throw new ArgumentNullException(nameof(engine));
    private readonly GraphicsSurfaces _surfaces = surfaces ?? throw new ArgumentNullException(nameof(surfaces));
    private readonly SurfaceCanvases _canvases = canvases ?? throw new ArgumentNullException(nameof(canvases));

    /// <inheritdoc />
    public void Draw(ushort character)
    {
        var context = _engine.Context ?? throw new InvalidOperationException("No text context is active.");
        _surfaces.Select(context.Surface);
        if (character == LineFeedCharacter)
        {
            _engine.LineFeed();
            return;
        }
        if (character == CarriageReturnCharacter)
        {
            _engine.CarriageReturn();
            return;
        }
        var font = context.Font ?? throw new InvalidOperationException("The text context has no font.");
        if (character >= font.Glyphs.Count)
        {
            return;
        }
        var glyph = font.Glyphs[character];
        var width = glyph.Width;
        if (width == 0)
        {
            return;
        }
        if ((short)(width + context.X - 1) > _surfaces.Active.Right)
        {
            if (_engine.LineFeed())
            {
                return;
            }
            context = _engine.Context ?? context;
        }
        _surfaces.Select(context.Surface);
        var backing = _surfaces.Backing;
        var canvas = _canvases.Canvas(context.Surface);
        var raw = font.RemapCount == 0;
        var height = font.Height;
        var (x, y) = (context.X, context.Y);
        for (var column = 0; column < width; column++)
        {
            var canvasX = x + column - backing.Left;
            for (var row = 0; row < height; row++)
            {
                var pixel = glyph.Pixels[row * width + column];
                var colour = raw ? pixel : font.ColorMap[pixel];
                var canvasY = y + row - backing.Top;
                if ((!raw && colour == Transparent) || (uint)canvasX >= (uint)canvas.Width || (uint)canvasY >= (uint)canvas.Height)
                {
                    continue;
                }
                canvas.Pixels[canvasY * canvas.Width + canvasX] = colour;
                canvas.Covered[canvasY * canvas.Width + canvasX] = true;
            }
        }
        var next = (short)(width + context.X);
        context.X = next < _surfaces.Active.Right ? next : _surfaces.Active.Right;
        for (var wait = context.Delay; wait != 0; wait--)
        {
            waitRetrace?.Invoke();
        }
    }
}
