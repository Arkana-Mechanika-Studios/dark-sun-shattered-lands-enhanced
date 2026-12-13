using System.Globalization;

namespace DarkSun.Presentation;

public sealed partial class TextEngine
{
    // true while the formatter writes into the context's text buffer instead of drawing
    private bool _toText;

    /// <summary>
    /// Prints a format text: ordinary characters go to the character sink, %% prints a percent sign, and the controls %d %u %D %U (decimal numbers), %c (a character),
    /// %s (a text), %H and %V (the cursor's x and y), %C (a colour remap) and %P (the wrapped text) take their arguments in order. A control letter the formatter does not
    /// know is dropped together with its percent sign.
    /// </summary>
    /// <param name="mode">0 draws through the glyph sink; any other mode writes the characters into the context's text buffer, mode 2 continuing where the last write
    /// stopped and the others starting at the context's source text</param>
    /// <param name="format">the format text, ended by a zero byte or by the end of the span</param>
    /// <param name="arguments">the values the controls read, in order</param>
    // orig: gfx_format_text sub_1F92C exe 0x14D2C asm: the sink is the glyph draw (mode 0) or the buffer append (every other mode), and in the modes other than 0 and 2 the
    // context's output cursor (+20) is first set to its source pointer (+16); the loop reads a byte, lets a '%' take the next byte, finds it in the ten letters and
    // calls the handler of the same position; tests: TextFormatTests
    // C: the controls' words are read in the order the handlers run; a nonzero %c word reaches the sink whole (the glyph draw uses the low byte); the sink is chosen once per call
    // UNVERIFIED: no original case; ported from the symbolic assembly and the handler code read from the executable
    public void FormatText(ushort mode, ReadOnlySpan<byte> format, FormatArguments? arguments = null)
    {
        arguments ??= new FormatArguments();
        if (mode == 0)
        {
            _toText = false;
        }
        else
        {
            _toText = true;
            if (mode != 2)
            {
                var context = Require();
                context.Output = context.Source;
            }
        }
        var position = 0;
        while (position < format.Length)
        {
            var character = format[position++];
            if (character == 0)
            {
                return;
            }
            if (character == '%')
            {
                if (position >= format.Length || format[position] == 0)
                {
                    return;
                }
                character = format[position++];
                if (character != '%')
                {
                    Control(character, arguments);
                    continue;
                }
            }
            Put(character);
        }
    }

    // the ten letters 'duDUcsHVCP' (CS:61AE, exe 0x14DAE) and the handler words at CS:61B8 (exe 0x14DB8): the letter picks the handler; any other letter does nothing
    private void Control(byte letter, FormatArguments arguments)
    {
        switch ((char)letter)
        {
            case 'd':
                FormatSigned(arguments);
                break;
            case 'u':
                FormatUnsigned(arguments);
                break;
            case 'D':
                FormatSignedLong(arguments);
                break;
            case 'U':
                FormatUnsignedLong(arguments);
                break;
            case 'c':
                FormatCharacter(arguments);
                break;
            case 's':
                FormatString(arguments);
                break;
            case 'H':
                FormatX(arguments);
                break;
            case 'V':
                FormatY(arguments);
                break;
            case 'C':
                FormatColour(arguments);
                break;
            case 'P':
                FormatWrappedText();
                break;
        }
    }

    // the character sink: the glyph draw, or the append of the text modes
    private void Put(ushort character)
    {
        if (_toText)
        {
            AppendToText(character);
        }
        else
        {
            Sink.Draw(character);
        }
    }

    // orig: the text-mode character sink exe 0x14A12 (28 bytes between the line feed and the cursor setter, not on this step's list): the low byte is written at the
    // output pointer followed by a zero byte (a stosw of the character with AH cleared) and the pointer advances by one, so the buffer is always terminated
    // DIVERGENCE: a buffer too short for the character throws; the original writes past it, and the zero after the last character is skipped at the end of a buffer
    private void AppendToText(ushort character)
    {
        var context = Require();
        var output = context.Output;
        if (output.Buffer is null || output.Offset >= output.Buffer.Length)
        {
            throw new InvalidOperationException("The text buffer is full or missing.");
        }
        output.Buffer[output.Offset] = (byte)character;
        if (output.Offset + 1 < output.Buffer.Length)
        {
            output.Buffer[output.Offset + 1] = 0;
        }
        context.Output = output with { Offset = output.Offset + 1 };
    }

    // the digits of a number go to the sink one character at a time (the buffer at CS:11BC is printed up to its zero)
    private void PutDigits(string digits)
    {
        foreach (var digit in digits)
        {
            Put(digit);
        }
    }

    // orig: %d handler sub_1FA4E exe 0x14E4E asm: the next word sign-extended to a long and printed in radix 10 by the signed conversion (a '-' for a negative number)
    // The radix conversion sub_1FAD4 exe 0x14ED4 and its wrappers sub_1FB54 exe 0x14F54 and sub_1FB6E exe 0x14F6E are replaced by .NET integer formatting
    // (docs/source-map/replaced.csv)
    private void FormatSigned(FormatArguments arguments) =>
        PutDigits(((short)arguments.Word()).ToString(CultureInfo.InvariantCulture));

    // orig: %u handler sub_1FA27 exe 0x14E27 asm: the next word as an unsigned long (high word 0) in radix 10
    private void FormatUnsigned(FormatArguments arguments) => PutDigits(arguments.Word().ToString(CultureInfo.InvariantCulture));

    // orig: %D handler sub_1FA6E exe 0x14E6E asm: the next two words as a signed long in radix 10
    private void FormatSignedLong(FormatArguments arguments) =>
        PutDigits(((int)arguments.Long()).ToString(CultureInfo.InvariantCulture));

    // orig: %U handler sub_1FA8E exe 0x14E8E asm: the next two words as an unsigned long in radix 10
    private void FormatUnsignedLong(FormatArguments arguments) => PutDigits(arguments.Long().ToString(CultureInfo.InvariantCulture));

    // orig: %c handler sub_1F9CC exe 0x14DCC asm: the next word, whole, to the character sink
    private void FormatCharacter(FormatArguments arguments) => Put(arguments.Word());

    // orig: %s handler sub_1F9DB exe 0x14DDB asm: the far pointer's bytes up to the zero to the character sink, one at a time
    // DIVERGENCE: a text with no zero ends at the end of its array
    private void FormatString(FormatArguments arguments)
    {
        foreach (var character in arguments.Text())
        {
            if (character == 0)
            {
                return;
            }
            Put(character);
        }
    }

    // orig: %H handler sub_1F9F8 exe 0x14DF8 asm: the next word is the active context's x (+2)
    private void FormatX(FormatArguments arguments) => Require().X = (short)arguments.Word();

    // orig: %V handler sub_1FA07 exe 0x14E07 asm: the next word is the active context's y (+4)
    private void FormatY(FormatArguments arguments) => Require().Y = (short)arguments.Word();

    // orig: %C handler sub_1FA16 exe 0x14E16 asm: the next two words (a colour and the colour it becomes) go to the font colour remap
    // C: the remap takes word indices and writes the destination's low byte without a range check; here both are taken as bytes
    private void FormatColour(FormatArguments arguments)
    {
        var (from, to) = (arguments.Word(), arguments.Word());
        var context = Require();
        context.Font = context.Font!.Remap((byte)from, (byte)to);
    }

    /// <summary>The %P directive: the active context's source text drawn word-wrapped from its first line.</summary>
    // orig: %P handler sub_1FAC2 exe 0x14EC2 asm: the wrapped text from the first line (the argument pushed is 0); differential present-v1-2
    public void FormatWrappedText() => DrawWrappedText(0);
}
