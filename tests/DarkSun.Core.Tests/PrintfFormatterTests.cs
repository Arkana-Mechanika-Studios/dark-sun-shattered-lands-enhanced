using System.Text;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>
/// The game's printf (sub_2D532): expected texts are what the symbolic assembly computes, including its three quirks (a left-justified field is padded with the
/// conversion letter, a string is copied whole whatever its precision, and %n writes an 'n').
/// </summary>
public sealed class PrintfFormatterTests
{
    private static string Fmt(string format, params FormatArgument[] arguments) =>
        Encoding.Latin1.GetString(PrintfFormatter.Format(Encoding.Latin1.GetBytes(format), arguments));

    private static FormatArgument W(int value) => FormatArgument.Word(value);

    private static FormatArgument L(long value) => FormatArgument.DoubleWord(value);

    private static FormatArgument S(string text) => FormatArgument.Text(Encoding.Latin1.GetBytes(text));

    [Fact]
    public void PlainTextAndPercentPassThrough()
    {
        Assert.Equal("", Fmt(""));
        Assert.Equal("abc def", Fmt("abc def"));
        Assert.Equal("100%", Fmt("100%%"));
        Assert.Equal("a%b", Fmt("a%%b"));
        Assert.Equal("é\u0080", Fmt("é\u0080"));
    }

    [Fact]
    public void DecimalConversionsReadTheWordAsSignedAndTheLongAsFourBytes()
    {
        Assert.Equal("42", Fmt("%d", W(42)));
        Assert.Equal("-5", Fmt("%i", W(-5)));
        Assert.Equal("0", Fmt("%d", W(0)));
        Assert.Equal("-25536", Fmt("%d", W(40000)));
        Assert.Equal("65535", Fmt("%u", W(65535)));
        Assert.Equal("65535", Fmt("%hu", W(65535)));
        Assert.Equal("-2147483648", Fmt("%ld", L(-2147483648L)));
        Assert.Equal("4294967295", Fmt("%lu", L(4294967295L)));
        Assert.Equal("2147483647", Fmt("%ld", L(2147483647L)));
    }

    [Fact]
    public void SignFlagsSetThePrefix()
    {
        Assert.Equal("+7", Fmt("%+d", W(7)));
        Assert.Equal("-7", Fmt("%+d", W(-7)));
        Assert.Equal(" 7", Fmt("% d", W(7)));
        Assert.Equal("-7", Fmt("% d", W(-7)));
        Assert.Equal("7", Fmt("% u", W(7)));
    }

    [Fact]
    public void WidthPadsOnTheLeftAndTheZeroFlagPadsWithZerosInsideTheSign()
    {
        Assert.Equal("   42", Fmt("%5d", W(42)));
        Assert.Equal("00042", Fmt("%05d", W(42)));
        Assert.Equal("-0042", Fmt("%05d", W(-42)));
        Assert.Equal("+0042", Fmt("%+05d", W(42)));
        Assert.Equal("12345", Fmt("%3d", W(12345)));          // a field never truncates
    }

    [Fact]
    public void PrecisionPadsDigitsWithZeros()
    {
        Assert.Equal("005", Fmt("%.3d", W(5)));
        Assert.Equal("  005", Fmt("%5.3d", W(5)));
        Assert.Equal("", Fmt("%.0d", W(0)));
        Assert.Equal("1", Fmt("%.0d", W(1)));
        Assert.Equal("0007", Fmt("%.*d", W(4), W(7)));
        Assert.Equal("7", Fmt("%.*d", W(-4), W(7)));            // a negative precision is no precision
        Assert.Equal("  042", Fmt("%05.3d", W(42)));            // with a precision the 0 flag no longer pads: spaces fill the width
    }

    [Fact]
    public void StarTakesTheWidthFromTheArgumentsAndANegativeOneMeansLeftJustified()
    {
        Assert.Equal("   42", Fmt("%*d", W(5), W(42)));
        Assert.Equal("42ddd", Fmt("%*d", W(-5), W(42)));
    }

    [Fact]
    public void ALeftJustifiedFieldIsPaddedWithTheConversionLetter()
    {
        // BUG reproduced: the right-hand padding is the conversion character
        Assert.Equal("42ddd", Fmt("%-5d", W(42)));
        Assert.Equal("42ddd", Fmt("%-05d", W(42)));              // the 0 flag is dropped when left-justified
        Assert.Equal("hisss", Fmt("%-5s", S("hi")));
        Assert.Equal("Accc", Fmt("%-4c", W('A')));
    }

    [Fact]
    public void OctalAndHexadecimalConversions()
    {
        Assert.Equal("10", Fmt("%o", W(8)));
        Assert.Equal("010", Fmt("%#o", W(8)));
        Assert.Equal("0", Fmt("%#o", W(0)));
        Assert.Equal("0010", Fmt("%#.4o", W(8)));
        Assert.Equal("ff", Fmt("%x", W(255)));
        Assert.Equal("FF", Fmt("%X", W(255)));
        Assert.Equal("0xff", Fmt("%#x", W(255)));
        Assert.Equal("0XFF", Fmt("%#X", W(255)));
        Assert.Equal("0x0", Fmt("%#x", W(0)));
        Assert.Equal("000000ff", Fmt("%08x", W(255)));
        Assert.Equal("0x0000ff", Fmt("%#08x", W(255)));
        Assert.Equal("ffff", Fmt("%x", W(-1)));
        Assert.Equal("ffffffff", Fmt("%lx", L(-1)));
        Assert.Equal("1234abcd", Fmt("%lx", L(0x1234ABCD)));
    }

    [Fact]
    public void PointersAreEightUppercaseHexDigits()
    {
        Assert.Equal("12345678", Fmt("%p", L(0x12345678)));
        Assert.Equal("000ABCDE", Fmt("%p", L(0xABCDE)));
        Assert.Equal("00000000", Fmt("%p", L(0)));
    }

    [Fact]
    public void CharactersTakeTheLowByteOfAWord()
    {
        Assert.Equal("A", Fmt("%c", W('A')));
        Assert.Equal("  A", Fmt("%3c", W('A')));
        Assert.Equal("A", Fmt("%c", W(0x1241)));
    }

    [Fact]
    public void StringsAreMeasuredByTheirZeroByteAndPadded()
    {
        Assert.Equal("hi", Fmt("%s", S("hi")));
        Assert.Equal("   hi", Fmt("%5s", S("hi")));
        Assert.Equal("hi", Fmt("%Fs", S("hi")));
        Assert.Equal("hi", Fmt("%ls", S("hi")));
        Assert.Equal("", Fmt("%s", S("")));
        Assert.Equal("ab", Fmt("%s", FormatArgument.Text([(byte)'a', (byte)'b', 0, (byte)'c'])));
        Assert.Equal("[ab]", Fmt("[%s]", S("ab")));
    }

    [Fact]
    public void AStringPrecisionOnlyDecidesThePaddingTheWholeStringIsCopied()
    {
        // BUG reproduced: the copy loop runs to the zero byte
        Assert.Equal("abc", Fmt("%.1s", S("abc")));
        Assert.Equal("    abc", Fmt("%5.1s", S("abc")));
        Assert.Equal("  ab", Fmt("%4.2s", S("ab")));
        Assert.Equal("ab", Fmt("%.5s", S("ab")));
    }

    [Fact]
    public void ACountedStringSkipsItsLengthByte()
    {
        byte[] counted = [3, (byte)'a', (byte)'b', (byte)'c'];
        Assert.Equal("abc", Fmt("%#s", FormatArgument.Text(counted)));
        Assert.Equal("  abc", Fmt("%#5s", FormatArgument.Text(counted)));
        Assert.Equal("   abc", Fmt("%#5.2s", FormatArgument.Text(counted)));      // the precision caps the counted length, not the copy
    }

    [Fact]
    public void AnUnknownConversionEndsTheOutput()
    {
        Assert.Equal("ab", Fmt("ab%qcd"));
        Assert.Equal("ab", Fmt("ab%"));
        Assert.Equal("1", Fmt("%d%f", W(1)));
    }

    [Fact]
    public void CountStoresTheLengthSoFarAndWritesAnN()
    {
        var stored = new List<(int Value, int Width)>();
        // BUG reproduced: the 'n' of "%n" is written to the output
        Assert.Equal("abncd", Fmt("ab%ncd", FormatArgument.Counter((v, w) => stored.Add((v, w)))));
        Assert.Equal((2, 2), stored[0]);
        stored.Clear();
        Fmt("abc%ln", FormatArgument.Counter((v, w) => stored.Add((v, w))));
        Assert.Equal([(3, 4)], stored);
        stored.Clear();
        Fmt("abc%hn", FormatArgument.Counter((v, w) => stored.Add((v, w))));
        Assert.Equal([(3, 2)], stored);
    }

    [Fact]
    public void ArgumentsOfTheWrongKindOrTooFewAreRefused()
    {
        Assert.Throws<FormatException>(() => Fmt("%d", S("x")));
        Assert.Throws<FormatException>(() => Fmt("%ld", W(1)));
        Assert.Throws<FormatException>(() => Fmt("%d"));
        Assert.Throws<FormatException>(() => Fmt("%s", W(1)));
        Assert.Throws<FormatException>(() => Fmt("%*d", W(3)));
    }

    [Fact]
    public void ManyConversionsInOneTemplate()
    {
        Assert.Equal("Bob has 12 of 20 HP (60%)", Fmt("%s has %d of %d HP (%d%%)", S("Bob"), W(12), W(20), W(60)));
    }
}
