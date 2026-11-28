using System.Text;

namespace DarkSun.Presentation;

/// <summary>
/// The arguments of a formatted text, read in order by the format controls the way the original reads its varargs: a word for %d %u %c %H %V, a pair of words
/// for %D %U, a far pointer for %s, and two words for %C.
/// </summary>
/// <remarks>
/// Each value is typed so that a control that reads the wrong width is refused instead of reading the neighbour's bytes: a short, ushort, byte, sbyte or char is
/// one word; an int or uint is two; a byte array or string is a far pointer to a zero-terminated text.
/// </remarks>
// orig: the BP-relative vararg cursor of the formatter and its handlers (TextEngine.FormatText): each handler takes its words at [bp] and advances bp
// DIVERGENCE: the original reads untyped words from the stack, so a control that disagrees with the caller's arguments reads garbage; here it throws
public sealed class FormatArguments(params object[] values)
{
    private int _next;

    /// <summary>The next word, as the 16 bits the original would read.</summary>
    public ushort Word() => Next() switch
    {
        short value => (ushort)value,
        ushort value => value,
        byte value => value,
        sbyte value => (ushort)value,
        char value => value,
        var other => throw Mismatch("a word", other),
    };

    /// <summary>The next two words as one 32-bit value (the low word first).</summary>
    public uint Long() => Next() switch
    {
        int value => (uint)value,
        uint value => value,
        var other => throw Mismatch("a long", other),
    };

    /// <summary>The next far pointer: a zero-terminated text.</summary>
    public byte[] Text() => Next() switch
    {
        byte[] value => value,
        string value => Encoding.Latin1.GetBytes(value),
        var other => throw Mismatch("a text", other),
    };

    private object Next() =>
        _next < values.Length ? values[_next++] : throw new InvalidOperationException("The format controls read more arguments than were given.");

    private static InvalidOperationException Mismatch(string wanted, object found) =>
        new($"A format control wanted {wanted} but the argument is {found.GetType().Name}.");
}
