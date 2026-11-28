namespace DarkSun.Content.Graphics;

/// <summary>
/// The bytes of the original's memory that lie past a font record's own bytes: the glyph lookup is unchecked (an offset-table word or a width word
/// read at a computed 16-bit offset of the font's segment), so a lookup that leaves the record reads whatever the font's segment holds there. A font
/// carries this explicitly, as a sparse set of known bytes keyed by record-relative offset; an offset neither the record nor the neighbourhood covers
/// reads 0 (the evidence does not say what the original held there).
/// </summary>
// orig: the memory the unchecked lookups of Font.Width and Font.TextWidth read (no bound on [si + 0x108 + 2 * character] + bx, then [si]); tests: FontNeighbourhoodTests, FontTailReplayTests
// DIVERGENCE: an offset outside the record and the owned neighbourhood answers 0, where the original reads the segment. Evidence for the owned parts: differential font-tail
// (authored 16-word tail, 13,815 cases) and verification-followup real-font-text-2d929-ff (width 10650 at font + 65332, outside the 8,299-byte FONT/100).
public sealed class FontNeighbourhood
{
    /// <summary>A neighbourhood nothing is known about.</summary>
    public static readonly FontNeighbourhood Unknown = new(new Dictionary<int, byte>());

    private readonly Dictionary<int, byte> _bytes;

    private FontNeighbourhood(Dictionary<int, byte> bytes) => _bytes = bytes;

    /// <summary>The number of known bytes.</summary>
    public int Count => _bytes.Count;

    /// <summary>This neighbourhood plus the given words (little-endian) starting at a record-relative offset.</summary>
    public FontNeighbourhood WithWords(int offset, IEnumerable<ushort> words)
    {
        var bytes = new Dictionary<int, byte>(_bytes);
        var at = offset;
        foreach (var word in words)
        {
            bytes[at & 0xFFFF] = (byte)word;
            bytes[(at + 1) & 0xFFFF] = (byte)(word >> 8);
            at += 2;
        }
        return new FontNeighbourhood(bytes);
    }

    /// <summary>The byte at a 16-bit record-relative offset: the record's, else the neighbourhood's, else 0.</summary>
    public byte ByteAt(ReadOnlySpan<byte> record, int offset)
    {
        offset &= 0xFFFF;
        if (offset < record.Length)
        {
            return record[offset];
        }
        return _bytes.TryGetValue(offset, out var value) ? value : (byte)0;
    }

    /// <summary>The little-endian word at a 16-bit record-relative offset (each byte read as <see cref="ByteAt"/>).</summary>
    public int WordAt(ReadOnlySpan<byte> record, int offset) => ByteAt(record, offset) | ByteAt(record, offset + 1) << 8;
}
