namespace DarkSun.Presentation;

public sealed partial class TextEngine
{
    private const byte Space = 0x20;
    private const byte NewLine = 0x0A;

    // the code-segment cells of the wrapped text: the line being drawn (first and one past the last character), its width in pixels, the room left from the cursor to the
    // right edge, and the gap and remainder a justified line distributes over its spaces
    // orig: CS:115C, CS:115E, CS:1158, CS:115A, CS:1162, CS:1163
    private int _lineStart;
    private int _lineEnd;
    private ushort _lineWidth;
    private ushort _available;
    private byte _gap;
    private byte _gapRemainder;

    // the lines still to skip before drawing starts
    // orig: CS:1164 (set to the first line number less one, counted down once per skipped line)
    private ushort _skip;

    /// <summary>The cells the wrapped text leaves in the code segment: the last line's width and room, its first and one-past-last character, and the lines still to skip.</summary>
    // orig: CS:1158, CS:115A, CS:115C, CS:115E and CS:1164 (recorded entry states 00..03)
    public (ushort Width, ushort Room, int Start, int End, ushort Skip) WrapCells => (_lineWidth, _available, _lineStart, _lineEnd, _skip);

    /// <summary>
    /// Draws the context's source text word-wrapped to its surface: each line is the words that fit between the cursor and the right edge (a line feed is a break, a
    /// word that is too wide stands on a line of its own), placed by the context's alignment, with a line feed after it.
    /// </summary>
    /// <param name="startLine">0 to draw everything (scrolling the surface when it is full); otherwise the first line to draw, counted from 1: the lines before it are laid
    /// out but not drawn, and drawing stops as soon as a scroll would be needed</param>
    // orig: gfx_draw_wrapped_text sub_1FB9B exe 0x14F9B asm, with its alignment routines (left exe 0x1519B, right exe 0x151DA, centre exe 0x151BE, justify exe 0x15200,
    // chosen by the context's alignment word through the table at exe 0x14F93); tests: WrappedTextTests
    // C: line widths and the room are 16-bit words (the room is compared unsigned); a line that ends at a line feed includes it, and the glyph draw makes the line feed; a line
    // that ends at a space has that space left out, and the spaces after it are skipped; a line wider than the room because of one long word is drawn as it is
    // BUG: when the last word of a text is too wide for a line the break is taken at the terminating zero, and the justify routine then draws on past the text looking for a
    // space; the original runs through whatever memory follows, here the first word ends at the end of the buffer
    // DIVERGENCE: a justified line whose spaces would each get more than 255 pixels raises a divide error in the original (div cl); here it throws. A line that does not
    // advance the text (a surface too narrow for one character) loops for ever in the original; here the drawing stops
    // UNVERIFIED: no original case; ported from the disassembly of the function and of its alignment routines
    public void DrawWrappedText(ushort startLine)
    {
        var context = Require();
        surfaces.Select(context.Surface);
        ScrollDeferred = startLine;
        _skip = (ushort)(startLine - 1);
        ScrollPending = 0;
        var index = 0;
        while (true)
        {
            if (ScrollDeferred != 0 && ScrollPending >= 1)
            {
                break;
            }
            context = Require();
            var text = context.Source;
            _lineStart = index;
            _lineEnd = FirstWordEnd(text, index);
            // the room: how many characters fit before the cursor passes the right edge
            var cursor = context.X;
            var scan = index;
            while (true)
            {
                var character = text.At(scan);
                if (character == 0 || character == NewLine)
                {
                    _lineEnd = scan + 1;
                    break;
                }
                if (character == Space)
                {
                    _lineEnd = scan;
                }
                scan++;
                cursor = (short)(cursor + GlyphWidth(character));
                if (cursor > (short)(surfaces.Active.Right + 1))
                {
                    break;
                }
            }
            _available = (ushort)(surfaces.Active.Right - context.X + 1);
            _lineWidth = 0;
            for (var k = _lineStart; k != _lineEnd; k++)
            {
                _lineWidth = (ushort)(_lineWidth + GlyphWidth(text.At(k)));
            }
            if (ScrollDeferred != 0 && _skip != 0)
            {
                _skip--;
                index = _lineEnd;
                if (text.At(_lineEnd - 1) == 0)
                {
                    break;
                }
                index = SkipSpaces(text, index);
                continue;
            }
            switch ((TextAlignment)(context.Alignment & 3))
            {
                case TextAlignment.Left:
                    DrawPlain();
                    break;
                case TextAlignment.Right:
                    DrawRight(text);
                    break;
                case TextAlignment.Centred:
                    DrawCentred(text);
                    break;
                default:
                    DrawJustified(text);
                    break;
            }
            text = Require().Source;
            var previous = index;
            index = _lineEnd;
            var last = text.At(index - 1);
            if (last == 0 || index <= previous)
            {
                break;
            }
            if (last != NewLine)
            {
                Sink.Draw(NewLine);
                index = SkipSpaces(Require().Source, index);
            }
        }
        ScrollDeferred = 0;
    }

    // the end of the first word of a line: the zero, one past a line feed, or the space (the loop stops at the first of them)
    private static int FirstWordEnd(TextPointer text, int index)
    {
        var scan = index;
        while (true)
        {
            var character = text.At(scan);
            if (character == 0)
            {
                return scan;
            }
            scan++;
            if (character == NewLine)
            {
                return scan;
            }
            if (character == Space)
            {
                return scan - 1;
            }
        }
    }

    private static int SkipSpaces(TextPointer text, int index)
    {
        while (text.At(index) == Space)
        {
            index++;
        }
        return index;
    }

    // the glyph width of gfx_glyph_width (sub_1F19E), which is Font.Width, through the active context's font
    private int GlyphWidth(byte character) => Require().Font!.Width(character);

    // orig: wrapped-text routine, left alignment exe 0x1519B asm: the line's characters, up to its end or its zero, through the glyph sink
    private void DrawPlain()
    {
        for (var k = _lineStart; k < _lineEnd; k++)
        {
            var character = Require().Source.At(k);
            if (character == 0)
            {
                return;
            }
            Sink.Draw(character);
        }
    }

    // orig: wrapped-text routine, right alignment exe 0x151DA asm: the cursor goes to the surface's right edge less the line's width, or stays at the left edge when the
    // line is wider than the room or the text is empty there
    private void DrawRight(TextPointer text)
    {
        var x = surfaces.Active.Left;
        if (_lineWidth <= _available && text.At(_lineStart) != 0)
        {
            x = (short)(surfaces.Active.Right - _lineWidth + 1);
        }
        Require().X = x;
        DrawPlain();
    }

    // orig: wrapped-text routine, centre alignment exe 0x151BE asm: half of the room the line leaves, rounded up, is added to the cursor when the line is narrower than the
    // room and the text is not empty there
    private void DrawCentred(TextPointer text)
    {
        if (_available > _lineWidth && text.At(_lineStart) != 0)
        {
            var spare = (ushort)(_available - _lineWidth);
            var context = Require();
            context.X = (short)(context.X + (ushort)(spare + 1 >> 1));
        }
        DrawPlain();
    }

    // orig: wrapped-text routine, justified alignment exe 0x15200 asm: a line that ends at a space (not at a line feed or the end of the text) and is narrower than the room is
    // drawn with its leading spaces and first word as they are, and the room that is left is spread over the spaces of the rest: each gets the quotient, and the first
    // few the remainder as one pixel more
    private void DrawJustified(TextPointer text)
    {
        var sink = Sink;
        if (_lineWidth >= _available || text.At(_lineEnd - 1) == 0 || text.At(_lineEnd - 1) == NewLine)
        {
            DrawPlain();
            return;
        }
        while (Require().Source.At(_lineStart) == Space)
        {
            sink.Draw(Space);
            _lineWidth = (ushort)(_lineWidth - GlyphWidth(Space));
            _lineStart++;
        }
        while (true)
        {
            var source = Require().Source;
            if (!source.Contains(_lineStart))
            {
                break;
            }
            var character = source.At(_lineStart);
            if (character == Space)
            {
                break;
            }
            // FIX(sub_1FB9B-justify-past-text): the first word ends at the text's terminating zero too
            if (character == 0 && Mode == Core.GameplayMode.Fixed)
            {
                break;
            }
            sink.Draw(character);
            _lineWidth = (ushort)(_lineWidth - GlyphWidth(character));
            _lineStart++;
        }
        var context = Require();
        var room = (ushort)(surfaces.Active.Right - context.X + 1 - _lineWidth);
        var spaces = 0;
        for (var k = _lineStart; k < _lineEnd; k++)
        {
            if (context.Source.At(k) == Space)
            {
                spaces++;
            }
        }
        if (spaces == 0 || spaces > 255)
        {
            DrawPlain();
            return;
        }
        var quotient = room / spaces;
        if (quotient > 255)
        {
            throw new InvalidOperationException("The original divides the room by the number of spaces in a byte register and raises a divide error.");
        }
        _gap = (byte)quotient;
        _gapRemainder = (byte)(room % spaces);
        for (var k = _lineStart; k < _lineEnd; k++)
        {
            var character = Require().Source.At(k);
            if (character == 0)
            {
                break;
            }
            sink.Draw(character);
            if (character == Space)
            {
                context = Require();
                context.X = (short)(context.X + _gap);
                if (_gapRemainder != 0)
                {
                    context.X++;
                    _gapRemainder--;
                }
            }
        }
    }
}
