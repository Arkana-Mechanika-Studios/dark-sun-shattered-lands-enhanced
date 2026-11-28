namespace DarkSun.Core.World;

/// <summary>
/// The classification of effect kinds the effect scans filter by: one bit per kind in a table of ten bytes (kind k is bit k % 8 of byte k / 8),
/// read from the player's DSUN.EXE.
/// </summary>
// orig: sub_7F3D1 exe 0x76C81 (matched, ovl_179): 1 << (kind & 7) against byte kind / 8 of the ten constant bytes at 3BF6:0000 (exe 0x41360,
// the label mechanic_item_1a8889); tests: EffectListOperationsTests
// UNCERTAIN: what a set bit means. The bytes are initial data that nothing in the matched code writes; sub_7F280 compares the bit with the
// caller's filter (-1 any, 0 or 1), so a set bit marks one of two classes of kind, probably the harmful ones
public sealed class EffectKindFlags
{
    /// <summary>The table's size in bytes (80 kinds).</summary>
    public const int Size = 10;

    private const int TableAt = 267104;

    private readonly byte[] _bits;

    /// <summary>A table from its ten bytes.</summary>
    public EffectKindFlags(ReadOnlySpan<byte> bits)
    {
        _bits = bits.Length == Size ? bits.ToArray() : throw new ArgumentException($"The kind table is {Size} bytes.", nameof(bits));
    }

    /// <summary>Reads the table out of an executable image (the whole DSUN.EXE).</summary>
    public static EffectKindFlags FromExecutable(byte[] exe)
    {
        ArgumentNullException.ThrowIfNull(exe);
        return exe.Length >= TableAt + Size
            ? new EffectKindFlags(exe.AsSpan(TableAt, Size))
            : throw new InvalidDataException("The executable is too short for the effect kind table.");
    }

    /// <summary>Whether the kind's bit is set.</summary>
    // orig: sub_7F3D1 exe 0x76C81 (kind as a signed word)
    // C: the byte index is the signed quotient kind / 8 (truncating toward zero), so the kinds -7..-1 test byte 0 as the original does
    // DIVERGENCE: a kind below -7 (the original reads the bytes before the table) or of 80 or more (the bytes after it) answers false
    public bool Has(int kind)
    {
        var at = kind / 8;
        return (uint)at < Size && (_bits[at] & (1 << (kind & 7))) != 0;
    }
}
