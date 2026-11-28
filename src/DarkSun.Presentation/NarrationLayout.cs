using DarkSun.Content.Graphics;

namespace DarkSun.Presentation;

/// <summary>A laid-out line: its characters (a leading CR or LF is part of the line, zero wide) and its height.</summary>
public sealed record NarrationLine(byte[] Text, int Height);

/// <summary>
/// The text box's line breaking: a character, a space included, fits while x + its width stays within the wrap
/// width; on overflow the line breaks before the current word when a complete word precedes it, otherwise before the
/// character. CR and LF always break and begin the next line (so CR LF leaves an empty line). "%" and
/// the character after it are a format code, not drawn. A zero-width character ends the layout; at most 64 lines.
/// </summary>
// orig: the EBOX text layout of the text window (EBOX 4002, wrap width 228; specified from overlay 185's window code
// and the GUI framework it calls, see docs/TEXT_WINDOW.md)
// (exe 0x315E2); checked against the original's captured GPL 186 lines (oracle/contracts/ebox-wrap-186.json)
// C: test-only (no game path calls it); a space overflowing a line with no complete word before it begins the next line here
public static class NarrationLayout
{
    public const int WrapWidth = 228;
    public const int MaxLines = 64;
    public const int LineHeight = 9;
    public const int EmptyLineHeight = 7;

    public static IReadOnlyList<NarrationLine> Lay(Font font, ReadOnlySpan<byte> text, int width = WrapWidth)
    {
        ArgumentNullException.ThrowIfNull(font);
        var lines = new List<NarrationLine>();
        var line = new List<byte>();
        var x = 0;
        var wordStart = 0;           // where the current word begins in the line
        var wordBefore = false;      // a complete word precedes the current one on this line
        void Break(List<byte> next)
        {
            lines.Add(new NarrationLine([.. line], line.Exists(c => Printable(font, c)) ? LineHeight : EmptyLineHeight));
            line = next;
            x = next.Sum(b => b is (byte)'\r' or (byte)'\n' ? 0 : font.Width(b));
            wordStart = 0;
            wordBefore = false;
        }
        for (var i = 0; i < text.Length && lines.Count < MaxLines; i++)
        {
            var c = text[i];
            if (c is (byte)'\r' or (byte)'\n')
            {
                Break([c]);
                wordStart = 1;
                continue;
            }
            if (c == (byte)'%' && i + 1 < text.Length)
            {
                line.Add(c);
                line.Add(text[++i]);
                continue;
            }
            var w = font.Width(c);
            if (w == 0)
            {
                break;
            }
            // C: the check is the same for spaces: a space that overflows moves the word it ends to the next line
            if (x + w > width && line.Count > 0)
            {
                if (wordBefore && wordStart > 0)
                {
                    var word = line.GetRange(wordStart, line.Count - wordStart);
                    line.RemoveRange(wordStart, line.Count - wordStart);
                    Break(word);
                }
                else
                {
                    Break([]);
                }
            }
            line.Add(c);
            x += w;
            if (c == (byte)' ')
            {
                wordBefore |= line.Take(line.Count - 1).Skip(wordStart).Any(b => b != (byte)' ');
                wordStart = line.Count;
            }
        }
        if (line.Count > 0 && lines.Count < MaxLines)
        {
            Break([]);
        }
        return lines;
    }

    /// <summary>The characters a line draws: without CR, LF and "%" format codes.</summary>
    public static byte[] Drawn(ReadOnlySpan<byte> line)
    {
        var drawn = new List<byte>(line.Length);
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == (byte)'%')
            {
                i++;
            }
            else if (line[i] is not ((byte)'\r' or (byte)'\n'))
            {
                drawn.Add(line[i]);
            }
        }
        return [.. drawn];
    }

    private static bool Printable(Font font, byte c) => c is not ((byte)'\r' or (byte)'\n' or (byte)' ') && font.Width(c) > 0;
}
