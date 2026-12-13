using DarkSun.Content.Graphics;

namespace DarkSun.Presentation;

/// <summary>The character sink of the text routines: prints one character at the active text context's cursor and moves the cursor.</summary>
// The glyph draw gfx_draw_glyph (sub_1F1C1) that the formatter and the wrapped text call, through a pointer (CS:1154) or directly: Font.Drawn is its glyph lookup
// UNCERTAIN: its context-bound printing is not ported (only the glyph lookup is, Font.Drawn); it is the seam where the host draws, using TextEngine.CarriageReturn
// and TextEngine.LineFeed for the characters 0x0D and 0x0A and for a glyph that would pass the surface's right edge
public interface IGlyphSink
{
    /// <summary>Prints a character word (the low byte is the glyph).</summary>
    void Draw(ushort character);
}

/// <summary>
/// The text routines that work on the active text context: the cursor, the colour map, the carriage return and line feed with their scroll, the line clear, the
/// formatted text and the word-wrapped text.
/// </summary>
/// <remarks>
/// The original keeps one active context (a far pointer in the code segment) and copies it, and the active surface's corners, into cells before it draws. Here the
/// context is a <see cref="TextContext"/> and the corners are read from the surface table when needed. The pixels go through the surface canvases.
/// </remarks>
/// <param name="surfaces">the surface table</param>
/// <param name="canvases">the pixels behind the surfaces</param>
// orig: the text half of the font and drawing primitives, from the position setter to the wrapped text; tests: TextEngineTests, TextFormatTests, WrappedTextTests
public sealed partial class TextEngine(GraphicsSurfaces surfaces, SurfaceCanvases canvases)
{
    private readonly SurfaceScroll _scroll = new(surfaces, canvases);

    /// <summary>Whether the text routines correct the original's faults (<see cref="Core.GameplayMode.Fixed"/>; see <see cref="Core.OriginalFixes"/>).</summary>
    // C: the host sets it from the game's mode; Classic by default
    public Core.GameplayMode Mode { get => ModeSource?.Invoke() ?? _mode; set => _mode = value; }

    /// <summary>Where <see cref="Mode"/> comes from when set: the running game's mode (the host sets it); otherwise the value set last.</summary>
    public Func<Core.GameplayMode>? ModeSource { get; set; }

    private Core.GameplayMode _mode;

    /// <summary>
    /// The active text context. Reading it answers the context the text routines draw with (the far pointer in the code segment); setting it makes another active.
    /// </summary>
    // orig: sub_212AB exe 0x166AB asm (answers the pointer cells gfx_text_context_pointer and gfx_text_context_seg); the setter is SetContext (gfx_set_text_context exe 0x14545)
    // UNVERIFIED: no original case; ported from the symbolic assembly
    public TextContext? Context { get; set; }

    /// <summary>Makes a text context the active one (the far pointer argument is stored in the code segment's pointer cells; a null pointer leaves no context).</summary>
    /// <param name="context">the context the text routines draw with from now on</param>
    // orig: gfx_set_text_context sub_1F145 exe 0x14545 asm (push bp; les ax,[bp+6]; cs:[gfx_text_context_pointer]=ax; cs:[gfx_text_context_seg]=es; pop bp; retf; 17 bytes); tests: TextEngineTests
    // UNVERIFIED: no original case; ported from the symbolic assembly
    public void SetContext(TextContext? context) => Context = context;

    /// <summary>The glyph sink the formatter's draw mode and the wrapped text print through.</summary>
    public IGlyphSink? Glyphs { get; set; }

    /// <summary>
    /// Nonzero while a wrapped text is drawn a page at a time (the first line number given to <see cref="DrawWrappedText"/>): a line feed that would scroll then counts
    /// itself in <see cref="ScrollPending"/> and stops, instead of scrolling.
    /// </summary>
    // orig: the code-segment word gfx_text_scroll_deferred (CS:1166), which the line feed tests and the wrapped text sets and clears
    public ushort ScrollDeferred { get; set; }

    /// <summary>The number of scrolls deferred since the wrapped text began.</summary>
    // orig: the code-segment word gfx_text_scroll_pending (CS:1168)
    public ushort ScrollPending { get; set; }

    /// <summary>Sets the cursor of the active context.</summary>
    /// <param name="x">the cursor's x in pixels</param>
    /// <param name="y">the cursor's y in pixels</param>
    // orig: gfx_set_text_position exe 0x14A2E asm (x at bp+6 to context +2, y at bp+8 to context +4); tests: TextEngineTests
    // UNVERIFIED: no original case; ported from the symbolic assembly
    public void SetPosition(short x, short y)
    {
        var context = Require();
        context.X = x;
        context.Y = y;
    }

    /// <summary>The colour a colour index is drawn as: the active font's colour map entry for its low byte, the high byte passing through.</summary>
    /// <param name="colour">the colour word</param>
    // orig: gfx_translate_font_color sub_1F417 exe 0x14817 asm (xlat through the map at font +8: only AL is translated, AH keeps the argument's high byte); tests: TextEngineTests
    // UNVERIFIED: no original case; ported from the symbolic assembly
    public ushort TranslateColor(ushort colour) => (ushort)((colour & 0xFF00) | Require().Font!.ColorMap[(byte)colour]);

    /// <summary>Moves the cursor to the left edge of its surface.</summary>
    /// <returns>the x the cursor had</returns>
    // orig: gfx_text_carriage_return sub_1F42C exe 0x1482C asm: the context's surface becomes the active one and the context's x is exchanged with the surface's left
    // corner, the old x being left in CX for the line feed; tests: TextEngineTests
    // UNVERIFIED: no original case; ported from the symbolic assembly
    public short CarriageReturn()
    {
        var context = Require();
        surfaces.Select(context.Surface);
        var old = context.X;
        context.X = surfaces.Active.Left;
        return old;
    }

    /// <summary>
    /// Moves the cursor to the start of the next line. When the line below would not fit, the overflow callback is asked, and the surface scrolls up by a line (or, in
    /// a page-at-a-time wrapped text, the scroll is only counted).
    /// </summary>
    /// <returns>whether the line feed was refused or deferred (the carry flag): the callback answered zero, or the scroll was deferred</returns>
    // orig: gfx_text_line_feed sub_1F4DE exe 0x148DE asm: the carriage return, then y + font height when a second line of the font's height still fits above the surface's
    // bottom; otherwise the callback (the old x restored while it runs), the deferral, and the scroll of the surface by (0, -height) filled with the font's background;
    // tests: TextEngineTests
    // C: the fit test is y + 2 * height - 1 against the active bottom, signed words; the callback's answer is the AX it leaves, and the context is read again after it
    // because the callback may change the active context
    // UNVERIFIED: no original case; ported from the symbolic assembly
    public bool LineFeed()
    {
        var context = Require();
        var oldX = CarriageReturn();                           // CX: the x before the carriage return
        var next = (short)(context.Y + context.Font!.Height);
        if ((short)(next + context.Font.Height - 1) <= surfaces.Active.Bottom)
        {
            context.Y = next;
            return false;
        }
        if (context.Overflow is { } overflow)
        {
            context.X = oldX;                                   // the old x is back in the context while the callback runs
            var surfaceLeft = surfaces.Active.Left;
            if (!overflow())
            {
                return true;
            }
            context = Require();
            context.X = surfaceLeft;
        }
        if (ScrollDeferred != 0)
        {
            ScrollPending++;
            return true;
        }
        var font = context.Font!;
        _scroll.Scroll(context.Surface, 0, (short)-font.Height, false, font.BackgroundColor);
        surfaces.Select(context.Surface);
        return false;
    }

    /// <summary>
    /// Clears the text line the cursor is on, from the cursor to the surface's right edge and one font height down, to the font's background colour.
    /// </summary>
    // orig: sub_1F646 exe 0x14A46 asm: a sub-surface of the context's surface (from the cursor's x and y to the active right edge and y + height - 1), filled with the
    // font's background colour through the colour map, then released; tests: TextEngineTests
    // DIVERGENCE: when the table refuses the sub-surface (the line lies outside the surface) the original fills and releases the slot the handle 0xFFFF points at; here
    // nothing happens
    // differential present-v1-1: lines inside the surface (128 of 128 equal)
    public void ClearLine()
    {
        var context = Require();
        surfaces.Select(context.Surface);
        var font = context.Font!;
        var top = context.Y;
        var line = surfaces.CreateSub(context.Surface, context.X, top, surfaces.Active.Right, (short)(top + font.Height - 1));
        if (line == 0xFFFF)
        {
            return;
        }
        canvases.Fill((short)line, (byte)TranslateColor(font.BackgroundColor));
        surfaces.Delete(line);
    }

    private IGlyphSink Sink => Glyphs ?? throw new InvalidOperationException("There is no glyph sink.");

    private TextContext Require() => Context ?? throw new InvalidOperationException("There is no active text context.");
}
