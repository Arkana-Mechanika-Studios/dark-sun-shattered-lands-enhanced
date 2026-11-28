namespace DarkSun.Core.Text;

/// <summary>
/// The game's own printf: expands a format string with the flags <c>- + space # 0</c>, a width and a precision (each possibly <c>*</c>), the size letters
/// <c>h l F L</c> and the conversions <c>c d i n o p s u x X</c>, writing into a byte buffer. The game builds its message texts with it (about 110 call sites), and
/// its padding and string rules differ from .NET's, so the templates (game data) need this formatter.
/// </summary>
// orig: sub_2D532 exe 0x22932 asm (the jump table at its end, cs:0669: the fourteen conversion letters F L X c d h i l n o p s u x and their targets, read from
// the player's DSUN.EXE; the digit strings DS:1EE8 "0123456789ABCDEF" and DS:1EF9 "0123456789abcdef"); tests: PrintfFormatterTests
public static class PrintfFormatter
{
    private const string UpperDigits = "0123456789ABCDEF";
    private const string LowerDigits = "0123456789abcdef";

    /// <summary>The flags, width and precision of one conversion (the 14-byte block the original copies from a zeroed template at every <c>%</c>).</summary>
    private sealed class Spec
    {
        public bool Left;
        public bool Plus;
        public bool Alternate;
        public bool ZeroPad;
        public bool HasPrecision;
        public bool Short;
        public bool Long;
        public bool Far;
        public int Sign;
        public short Width;
        public short Precision;
    }

    /// <summary>
    /// Expands a format given as text, with the arguments as .NET values: an integer is passed as a word (its low 16 bits, as the interface routines push
    /// their ints), a string or a byte array as a text; the result is read back as Latin-1.
    /// </summary>
    /// <param name="format">the template</param>
    /// <param name="arguments">the arguments in order</param>
    /// <returns>the text written</returns>
    // a convenience over the byte form below for the interface routines' formats (%d, %+d, %u, %s, %Fs, widths); a %l conversion needs the byte form
    public static string Format(string format, params object[] arguments)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(arguments);
        var typed = new FormatArgument[arguments.Length];
        for (var i = 0; i < arguments.Length; i++)
        {
            typed[i] = arguments[i] switch
            {
                string text => FormatArgument.Text(System.Text.Encoding.Latin1.GetBytes(text)),
                byte[] bytes => FormatArgument.Text(bytes),
                var value => FormatArgument.Word((int)Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture)),
            };
        }
        return System.Text.Encoding.Latin1.GetString(Format(System.Text.Encoding.Latin1.GetBytes(format), typed));
    }

    /// <summary>
    /// Expands a format. The output is the characters before the zero terminator the original appends and returns the length of; the caller adds a terminator if
    /// its buffer needs one.
    /// </summary>
    /// <param name="format">the template, read up to its first zero byte (or its end)</param>
    /// <param name="arguments">the variable arguments in order, each consumed by the conversion that reads it</param>
    /// <returns>the bytes written</returns>
    /// <exception cref="FormatException">when a conversion reads more arguments than were passed or an argument of another kind</exception>
    // orig: sub_2D532 exe 0x22932 asm
    // C: width and precision are 16-bit signed words (digits accumulate modulo 65536); characters of the template are signed bytes, so a byte of 0x80 or more
    // is negative and never matches a letter; the digit loops divide an unsigned 32-bit value, so -2147483648 prints as 2147483648.
    // DIVERGENCE: the original writes the digits into a 512-byte stack buffer with no bound, so a width or precision of about 500 or more overruns its frame;
    // the managed buffer grows instead.
    public static byte[] Format(ReadOnlySpan<byte> format, ReadOnlySpan<FormatArgument> arguments)
    {
        var output = new List<byte>();
        var next = 0;
        var position = 0;
        var ch = CharAt(format, position);
        while (ch != 0)
        {
            if (ch != '%')
            {
                output.Add((byte)ch);
                position++;
                ch = CharAt(format, position);
                continue;
            }
            var spec = new Spec();
            while (true)
            {
                position++;
                ch = CharAt(format, position);
                if (ch == '-')
                {
                    spec.Left = true;
                }
                else if (ch == '+')
                {
                    spec.Plus = true;
                }
                else if (ch == ' ')
                {
                    spec.Sign = ' ';
                }
                else if (ch == '#')
                {
                    spec.Alternate = true;
                }
                else if (ch == '0')
                {
                    spec.ZeroPad = true;
                }
                else
                {
                    break;
                }
            }
            if (ch == '*')
            {
                spec.Width = (short)Take(arguments, ref next).AsWord();
                if (spec.Width < 0)
                {
                    spec.Left = true;
                    spec.Width = (short)-spec.Width;
                }
                position++;
                ch = CharAt(format, position);
            }
            else
            {
                while (ch is >= '0' and <= '9')
                {
                    spec.Width = (short)(spec.Width * 10 + ch - '0');
                    position++;
                    ch = CharAt(format, position);
                }
            }
            if (ch == '.')
            {
                position++;
                ch = CharAt(format, position);
                if (ch == '*')
                {
                    spec.Precision = (short)Take(arguments, ref next).AsWord();
                    position++;
                    ch = CharAt(format, position);
                }
                else
                {
                    while (ch is >= '0' and <= '9')
                    {
                        spec.Precision = (short)(spec.Precision * 10 + ch - '0');
                        position++;
                        ch = CharAt(format, position);
                    }
                }
                if (spec.Precision >= 0)
                {
                    spec.HasPrecision = true;
                }
            }
            if (spec.Left)
            {
                spec.ZeroPad = false;
            }
            // the size letters repeat until the conversion letter; any other character ends the format (a '%' is written as itself)
            var consumed = false;
            while (!consumed)
            {
                switch (ch)
                {
                    case 'h':
                        spec.Short = true;
                        position++;
                        ch = CharAt(format, position);
                        break;
                    case 'l':
                        spec.Long = true;
                        position++;
                        ch = CharAt(format, position);
                        break;
                    case 'F' or 'L':
                        spec.Far = true;
                        position++;
                        ch = CharAt(format, position);
                        break;
                    case 'd' or 'i' or 'u' or 'o' or 'x' or 'X' or 'p' or 'c' or 's' or 'n':
                        consumed = true;
                        break;
                    case '%':
                        output.Add((byte)ch);
                        position++;
                        ch = CharAt(format, position);
                        goto nextCharacter;
                    default:
                        return [.. output];
                }
            }
            if (ch == 'n')
            {
                var store = Take(arguments, ref next).AsCounter();
                var written = (short)output.Count;
                if (spec.Short)
                {
                    store(written, 2);
                }
                else if (spec.Long)
                {
                    store((int)written, 4);
                }
                else
                {
                    store(written, 2);
                }
                // BUG: the store jumps back to the test of the current character without stepping past the 'n', so the 'n' is written to the output as if it
                // were ordinary text.
                continue;
            }
            WriteConversion(output, spec, ch, arguments, ref next);
            position++;
            ch = CharAt(format, position);
        nextCharacter:;
        }
        return [.. output];
    }

    // the conversion's text is built last digit first and read back reversed, as the original fills its buffer from the end down
    private static void WriteConversion(List<byte> output, Spec spec, int ch, ReadOnlySpan<FormatArgument> arguments, ref int next)
    {
        var reversed = new List<byte>();
        var count = 0;
        byte[]? tail = null;
        switch (ch)
        {
            case 'd' or 'i':
            {
                var value = spec.Long ? (int)Take(arguments, ref next).AsDoubleWord() : (short)Take(arguments, ref next).AsWord();
                if (spec.Short)
                {
                    value = (short)value;
                }
                uint magnitude;
                if (value < 0)
                {
                    magnitude = (uint)-value;
                    spec.Sign = '-';
                }
                else
                {
                    magnitude = (uint)value;
                    if (spec.Plus)
                    {
                        spec.Sign = '+';
                    }
                }
                DecimalDigits(reversed, ref count, spec, magnitude, spec.Sign != 0);
                if (spec.Sign != 0)
                {
                    reversed.Add((byte)spec.Sign);
                    count++;
                }
                break;
            }
            case 'u':
            {
                var value = Unsigned(spec, arguments, ref next);
                spec.Sign = 0;
                DecimalDigits(reversed, ref count, spec, value, false);
                break;
            }
            case 'o':
            {
                var value = Unsigned(spec, arguments, ref next);
                if (!spec.HasPrecision)
                {
                    if (spec.ZeroPad)
                    {
                        spec.Precision = spec.Width;
                    }
                    if (spec.Precision < 1)
                    {
                        spec.Precision = 1;
                    }
                }
                for (; value != 0; value >>= 3)
                {
                    reversed.Add((byte)('0' + (int)(value & 7)));
                    count++;
                }
                if (spec.Alternate && count != 0 && reversed[^1] != '0')
                {
                    reversed.Add((byte)'0');
                    count++;
                }
                while (count < spec.Precision)
                {
                    reversed.Add((byte)'0');
                    count++;
                }
                break;
            }
            case 'p' or 'x' or 'X':
            {
                if (ch == 'p')
                {
                    spec.Long = true;
                    spec.HasPrecision = true;
                    spec.Precision = 8;
                }
                var digits = ch == 'x' ? LowerDigits : UpperDigits;
                var value = Unsigned(spec, arguments, ref next);
                if (!spec.HasPrecision)
                {
                    if (spec.ZeroPad)
                    {
                        spec.Precision = spec.Width;
                        if (spec.Alternate)
                        {
                            spec.Precision -= 2;
                        }
                    }
                    if (spec.Precision < 1)
                    {
                        spec.Precision = 1;
                    }
                }
                for (; value != 0; value >>= 4)
                {
                    reversed.Add((byte)digits[(int)(value & 0xF)]);
                    count++;
                }
                while (count < spec.Precision)
                {
                    reversed.Add((byte)'0');
                    count++;
                }
                if (spec.Alternate)
                {
                    reversed.Add((byte)ch);
                    reversed.Add((byte)'0');
                    count += 2;
                }
                break;
            }
            case 'c':
                reversed.Add((byte)Take(arguments, ref next).AsWord());
                count = 1;
                break;
            case 's':
            {
                var text = Take(arguments, ref next).AsText();
                var start = 0;
                if (spec.Alternate)
                {
                    // a counted string: the first byte is its length and the text follows
                    count = text.Length > 0 ? text[0] : 0;
                    start = 1;
                    if (spec.HasPrecision && count > spec.Precision)
                    {
                        count = spec.Precision;
                    }
                }
                else if (!spec.HasPrecision)
                {
                    count = LengthOf(text, int.MaxValue);
                }
                else
                {
                    count = LengthOf(text, spec.Precision);
                }
                tail = Rest(text, start);
                break;
            }
            default:
                throw new InvalidOperationException("Only the conversion letters the format loop accepts reach here.");
        }
        if (tail is null)
        {
            reversed.Reverse();
            tail = [.. reversed];
        }
        Pad(output, spec, ch, count, tail);
    }

    private static uint Unsigned(Spec spec, ReadOnlySpan<FormatArgument> arguments, ref int next)
    {
        var value = spec.Long ? Take(arguments, ref next).AsDoubleWord() : (uint)Take(arguments, ref next).AsWord();
        return spec.Short ? (ushort)value : value;
    }

    // the d, i and u digit loop: the precision defaults to 1, or to the width (less the sign) under the 0 flag, and the digits are padded with zeros to it
    private static void DecimalDigits(List<byte> reversed, ref int count, Spec spec, uint magnitude, bool signed)
    {
        if (!spec.HasPrecision)
        {
            if (spec.ZeroPad)
            {
                spec.Precision = spec.Width;
                if (signed)
                {
                    spec.Precision--;
                }
            }
            if (spec.Precision < 1)
            {
                spec.Precision = 1;
            }
        }
        for (; magnitude != 0; magnitude /= 10)
        {
            reversed.Add((byte)('0' + (int)(magnitude % 10)));
            count++;
        }
        while (count < spec.Precision)
        {
            reversed.Add((byte)'0');
            count++;
        }
    }

    // the common output stage: pad on the left with spaces, copy the text up to its zero byte, then (left-justified) pad on the right
    private static void Pad(List<byte> output, Spec spec, int ch, int count, byte[] text)
    {
        var width = (int)spec.Width;
        if (count < width && !spec.Left)
        {
            do
            {
                output.Add((byte)' ');
                width--;
            }
            while (width > count);
        }
        foreach (var b in text)
        {
            if (b == 0)
            {
                break;
            }
            output.Add(b);
        }
        // BUG: the right-hand padding of a left-justified field is the conversion letter ('d' for "%-5d"), not a space.
        // BUG: a string is copied whole up to its zero byte whatever the precision; the precision only decides how much padding the field gets.
        while (count < width)
        {
            output.Add((byte)ch);
            count++;
        }
    }

    // the bytes of a string from an index to its first zero (or its end)
    private static byte[] Rest(byte[] text, int start) => start >= text.Length ? [] : text[start..];

    // strlen, or memchr(text, 0, limit) when a precision is given: the index of the first zero within the limit, else the limit
    private static int LengthOf(byte[] text, int limit)
    {
        var length = 0;
        while (length < limit && length < text.Length && text[length] != 0)
        {
            length++;
        }
        return length;
    }

    private static FormatArgument Take(ReadOnlySpan<FormatArgument> arguments, ref int next)
    {
        if (next >= arguments.Length)
        {
            throw new FormatException("The format reads more arguments than were passed.");
        }
        return arguments[next++];
    }

    private static int CharAt(ReadOnlySpan<byte> format, int position) => position < format.Length ? (sbyte)format[position] : 0;
}
