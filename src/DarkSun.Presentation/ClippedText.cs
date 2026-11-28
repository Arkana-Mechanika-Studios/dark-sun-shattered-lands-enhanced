using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;

namespace DarkSun.Presentation;

/// <summary>
/// The text primitives of the drawing context: one glyph of the active font at the text cursor, and a formatted string drawn through every clip rectangle it touches.
/// </summary>
/// <param name="context">the drawing context: origin, clip list, active font and the text cursor</param>
/// <param name="painter">the surface primitives (the pixel)</param>
/// <param name="display">the display exchange's dirty rectangle</param>
/// <typeparam name="TBitmap">the host's bitmap type (the cursor's, which the dirty rectangle tests)</typeparam>
// orig: sub_3EF20 exe 0x34320 (Glyph, matched C) and sub_3F0C4 exe 0x344C4 (Format, symbolic assembly read against the disassembly, with the switch table at exe 0x3467C);
// tests: ClippedTextTests
public sealed class ClippedText<TBitmap>(DrawContext context, SurfacePainter painter, DisplayDirtyRegion<TBitmap> display)
    where TBitmap : class
{
    // the escapes after a percent sign, in the order the original's switch table lists them (exe 0x3467C: 'C', 'P', 'c', 's'); 'P' is in the table and does nothing
    private const byte ColourEscape = (byte)'C';
    private const byte CharacterEscape = (byte)'c';
    private const byte StringEscape = (byte)'s';

    // the glyph record: the word at +0x108 + 2 * character is its offset in the font, where the width word comes first and the pixel bytes follow
    private const int GlyphTable = 264;
    private const int ColourMap = 8;

    private readonly DrawContext _context = context ?? throw new ArgumentNullException(nameof(context));
    private readonly SurfacePainter _painter = painter ?? throw new ArgumentNullException(nameof(painter));
    private readonly DisplayDirtyRegion<TBitmap> _display = display ?? throw new ArgumentNullException(nameof(display));

    // the glyph's clipped rectangle (the stack record frame20 of sub_3EF20), kept across calls
    private GuiRectangle _frame;

    /// <summary>
    /// Draws one glyph at the text cursor, cell by cell: each pixel byte of the glyph is looked up in the font's colour map and a nonzero colour is plotted on the pending
    /// image, but only where the pixel lies inside the clip rectangle of the text; the cursor then moves right by the glyph's width.
    /// </summary>
    /// <param name="character">the character (an unsigned byte here, the glyph table index)</param>
    /// <returns>0 always</returns>
    // orig: sub_3EF20 exe 0x34320 matched: the glyph at font + the word at 0x108 + 2 * character, its width (the word at the glyph) and the font's height (+2); the glyph's
    // box (sub_3F723) is intersected with the clip rectangle at DS:A368 (sub_3F6A4) and moved so the glyph's corner is (0, 0) (sub_3F64C); per row and column inside it
    // font[pixel byte + 8] is plotted with sub_1C2F4 (SurfacePainter.PutPixel) on the surface DS:3CD2 (DrawContext.PendingImage) at (column + cursor x, row + cursor y)
    // C: the row and column counters are unsigned words compared with the signed rectangle words as unsigned (a negative edge is a huge number), and the width and height are
    // the words as they are in the font; the pixel pointer is an offset that wraps inside the font's segment
    // C: when the glyph's box misses the clip rectangle sub_3F6A4 leaves the record's top and bottom as they were (the stack slot of the previous call, which is
    // what the field holds here, zero for the first), carried as the original's frame carries them
    // DIVERGENCE: a font whose bytes end before a glyph reads zeros there (UiFont.ByteAt); the original reads the rest of the segment
    public int Glyph(byte character)
    {
        var font = RequireFont();
        var glyph = (ushort)font.WordAt(2 * character + GlyphTable);
        var pixel = (ushort)(glyph + 2);
        var width = (short)font.WordAt(glyph);
        var height = (short)font.WordAt(2);
        var (x, y) = (_context.TextX, _context.TextY);
        GuiRectangles.Intersect(GuiRectangles.Set(x, y, x + width, y + height), _context.GlyphClip, ref _frame);
        var frame = GuiRectangles.Offset(_frame, -x, -y);
        for (ushort row = 0; row < (ushort)height; row++)
        {
            if (row < (ushort)frame.Top || row > (ushort)frame.Bottom)
            {
                pixel = (ushort)(pixel + width);
                continue;
            }
            for (ushort column = 0; column < (ushort)width; column++, pixel++)
            {
                if (column < (ushort)frame.Left || column > (ushort)frame.Right)
                {
                    continue;
                }
                var colour = font.ByteAt(font.ByteAt(pixel) + ColourMap);
                if (colour != 0)
                {
                    _painter.PutPixel(_context.PendingImage, (short)(column + x), (short)(row + y), colour);
                }
            }
        }
        _context.TextX = (short)(x + width);
        return 0;
    }

    /// <summary>
    /// Draws a formatted string at a point. The string's box (its raw width, controls included, by the font's height) shifted by the origin is tested against the clip
    /// list; for every clip rectangle it touches the string is drawn again from the point: plain characters are glyphs, <c>%c</c> draws the next argument as a character,
    /// <c>%s</c> draws the next argument's text, <c>%C</c> takes two arguments (a character index and a colour) and sets that character's colour in the font, and any
    /// other character after the percent sign is dropped. The area the text covered is reported to the display exchange.
    /// </summary>
    /// <param name="x">the left edge, before the origin is added</param>
    /// <param name="y">the top edge, before the origin is added</param>
    /// <param name="format">the format, a zero-terminated text</param>
    /// <param name="arguments">the arguments, typed as <see cref="FormatArguments"/> wants them</param>
    /// <returns>0 always</returns>
    // orig: sub_3F0C4 exe 0x344C4 asm: sub_3F08C (font height), sub_3F040 (the width of the raw format) and sub_3F723 make the box, sub_3F64C shifts it by the origin, sub_3F669
    // tests it against the bounds (DS:A2E0) and each clip rectangle (DS:A2E8 + 8 * slot, below the count DS:A2DE); gfx_copy_rect puts the clip rectangle in DS:A368, the
    // cursor DS:A376 / A374 is (x, y) plus the origin; the argument pointer starts again at the first argument for every rectangle; at the end sub_3F440 gets the
    // rectangle from the starting column and row to the cursor's column and the row plus the font's height minus one, when the cursor moved
    // C: the argument words are read in order, a %c takes one word (its low byte), %s a far pointer, %C two words; the percent sign's follower is a signed char matched
    // against the table in order
    // C: the dirty rectangle is reported once, after all the rectangles, from the starting column of the last pass to the cursor where the last pass left it
    // DIVERGENCE: when no clip rectangle is touched the original compares an unset stack word with the cursor and may report a stale rectangle; here nothing is reported.
    // A percent sign that is the last character makes the original step past the terminating zero and go on reading; here the text ends there.
    public int Format(int x, int y, ReadOnlySpan<byte> format, params object[] arguments)
    {
        var font = RequireFont();
        var height = _context.FontHeight;
        var width = _context.TextWidth(format);
        var box = GuiRectangles.Offset(GuiRectangles.Set(x, y, x + width, y + height), _context.OriginX, _context.OriginY);
        var region = _context.ClipRegion;
        if (!GuiRectangles.Overlap(region.Bounds, box))
        {
            return 0;
        }
        var passes = 0;
        short start = 0, top = 0, bottom = 0;
        for (var slot = 0; slot < region.Count; slot++)
        {
            if (!GuiRectangles.Overlap(region[slot], box))
            {
                continue;
            }
            _context.GlyphClip = region[slot];
            _context.TextX = start = (short)(x + _context.OriginX);
            _context.TextY = top = (short)(y + _context.OriginY);
            bottom = (short)(top + font.Height - 1);
            Pass(format, new FormatArguments(arguments));
            passes++;
        }
        if (passes != 0 && start != _context.TextX)
        {
            _display.Present(start, top, _context.TextX, bottom);
        }
        return 0;
    }

    // one walk of the format from its start
    private void Pass(ReadOnlySpan<byte> format, FormatArguments arguments)
    {
        var at = 0;
        while (at < format.Length && format[at] != 0)
        {
            if (format[at] != (byte)'%')
            {
                Glyph(format[at]);
                at++;
                continue;
            }
            at++;
            switch (at < format.Length ? format[at] : (byte)0)
            {
                case CharacterEscape:
                    Glyph((byte)arguments.Word());
                    break;
                case StringEscape:
                    foreach (var character in arguments.Text())
                    {
                        if (character == 0)
                        {
                            break;
                        }
                        Glyph(character);
                    }
                    break;
                case ColourEscape:
                    var index = arguments.Word();
                    _context.SetFontColor((short)index, (byte)arguments.Word());
                    break;
            }
            at++;
        }
    }

    private UiFont RequireFont() => _context.ActiveFont ?? throw new InvalidOperationException("No active font is set.");
}
