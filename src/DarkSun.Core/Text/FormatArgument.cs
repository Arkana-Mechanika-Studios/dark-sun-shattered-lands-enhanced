namespace DarkSun.Core.Text;

/// <summary>What one argument of the formatter's variable list holds.</summary>
public enum FormatArgumentKind
{
    /// <summary>A 16-bit stack word: an int, a char, a field width or precision taken by <c>*</c>.</summary>
    Word,

    /// <summary>A 32-bit stack double word: a long, or a far pointer printed by <c>%p</c>.</summary>
    DoubleWord,

    /// <summary>A string: the near or far pointer a <c>%s</c> reads.</summary>
    Text,

    /// <summary>A place the count of characters written so far is stored to (<c>%n</c>).</summary>
    Counter,
}

/// <summary>
/// One argument of <see cref="PrintfFormatter"/>. The original reads its arguments straight off the stack by the size the conversion implies (two bytes, four with
/// <c>l</c> or <c>F</c>), so a caller that passes the wrong size silently shifts every later argument; here each argument is typed and a mismatch throws.
/// </summary>
// orig: the variable argument list of the formatter (the pointer at bp+0Eh stepping by 2 or 4)
// DIVERGENCE: typed arguments instead of stack words and pointers; a near and a far string are both <see cref="Text"/>.
public readonly struct FormatArgument
{
    private readonly long _value;
    private readonly byte[]? _text;
    private readonly Action<int, int>? _store;

    private FormatArgument(FormatArgumentKind kind, long value, byte[]? text, Action<int, int>? store)
    {
        Kind = kind;
        _value = value;
        _text = text;
        _store = store;
    }

    /// <summary>The kind of the argument.</summary>
    public FormatArgumentKind Kind { get; }

    /// <summary>A 16-bit word; only its low 16 bits are kept.</summary>
    public static FormatArgument Word(int value) => new(FormatArgumentKind.Word, (ushort)value, null, null);

    /// <summary>A 32-bit double word; only its low 32 bits are kept.</summary>
    public static FormatArgument DoubleWord(long value) => new(FormatArgumentKind.DoubleWord, (uint)value, null, null);

    /// <summary>A string as bytes; the conversion reads up to the first zero byte, or to the end of the array.</summary>
    // DIVERGENCE: the end of the array stands for the zero terminator the original string carries.
    public static FormatArgument Text(byte[] bytes) => new(FormatArgumentKind.Text, 0, bytes, null);

    /// <summary>
    /// A place for <c>%n</c>: it is called with the number of characters written so far (the stored value) and the width of the store in bytes (2, or 4 with
    /// <c>l</c>; the 32-bit value is the 16-bit count sign-extended).
    /// </summary>
    public static FormatArgument Counter(Action<int, int> store) => new(FormatArgumentKind.Counter, 0, null, store);

    internal int AsWord() => Kind == FormatArgumentKind.Word ? (ushort)_value : throw Mismatch("a 16-bit word");

    internal uint AsDoubleWord() => Kind == FormatArgumentKind.DoubleWord ? (uint)_value : throw Mismatch("a 32-bit double word");

    internal byte[] AsText() => Kind == FormatArgumentKind.Text ? _text! : throw Mismatch("a string");

    internal Action<int, int> AsCounter() => Kind == FormatArgumentKind.Counter ? _store! : throw Mismatch("a counter");

    private FormatException Mismatch(string wanted) => new($"The conversion reads {wanted}, but the argument is a {Kind}.");
}
