namespace DarkSun.Core;

/// <summary>Text built within the fixed buffers the original's screens give it.</summary>
public static class BoundedText
{
    /// <summary>
    /// Appends a text to another so that the whole fits a buffer of a limit (its zero terminator included): nothing is appended when the
    /// destination is already as long as the limit, and a text that does not fit is cut so that the result is one character short of the limit.
    /// </summary>
    /// <param name="destination">the text in the buffer</param>
    /// <param name="source">the text to append</param>
    /// <param name="limit">the buffer's size in characters</param>
    // orig: sub_2D2EB exe 0x226EB (matched C, seg 1a0a): strlen(destination) < limit (signed words) else the destination is returned as it is;
    // when the two lengths together reach the limit, limit - length - 1 characters are copied and the buffer is ended there, else strcat
    // (SaveMenu.Append is the use that cuts a whole path, at the 80-byte file name); tests: WorldTablesTests, InterfaceTextTests
    // C: the callers' limits seen are 0x15 and 0x1F (a name drawn in capitals), 0x32 (a list row) and 0x50 (message and number text)
    public static string Append(string destination, string source, int limit)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(source);
        var length = destination.Length;
        if (length >= (short)limit)
        {
            return destination;
        }
        return length + source.Length >= (short)limit ? destination + source[..((short)limit - length - 1)] : destination + source;
    }
}
