namespace DarkSun.Core.Scripting;

/// <summary>The decimal number reading the original's script input opcodes use on a typed line.</summary>
public static class LegacyNumber
{
    /// <summary>
    /// Reads a signed 32-bit number from the start of a text: leading white space is skipped, one sign is accepted, then decimal digits
    /// accumulate until the first other character. A text with no digits reads as 0.
    /// </summary>
    // orig: sub_1231D exe 0x771D asm (Borland atol); tests: ScriptInputOpcodeTests, LegacyGeometryReplayTests (the 9 decimal cases of the original)
    // C: Borland atol (not replaced by the host: the .NET parsers differ on trailing text, overflow and an empty text). The accumulator is
    // 32 bits and wraps; the sign negates the wrapped value. The text ends at its first 0 byte or at its end. White space is the C library's
    // isspace set (9..13 and 32).
    public static int ParseLong(ReadOnlySpan<byte> text)
    {
        var at = 0;
        while (at < text.Length && text[at] is 32 or (>= 9 and <= 13))
        {
            at++;
        }
        var negative = at < text.Length && text[at] == '-';
        if (at < text.Length && text[at] is (byte)'+' or (byte)'-')
        {
            at++;
        }
        uint value = 0;
        while (at < text.Length && text[at] is >= (byte)'0' and <= (byte)'9')
        {
            value = unchecked(value * 10 + (uint)(text[at] - '0'));
            at++;
        }
        return unchecked((int)(negative ? 0u - value : value));
    }
}
