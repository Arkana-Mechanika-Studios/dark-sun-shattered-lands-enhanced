namespace DarkSun.Core.World;

/// <summary>
/// Memory around the live map's allocation, as far as it is known: the bytes the original's unbounded map reads find past the
/// 128 x 98 grid. The map is reached through a far pointer (DS:0556) whose offset is <see cref="PointerOffset"/>; a point x, y reads
/// the byte at segment offset (PointerOffset + y * 128 + x) mod 65536, which lies in whatever the far heap placed next to the map.
/// </summary>
/// <remarks>
/// In the native captures that block is the UI font, FONT/100 of RESOURCE.GFF, allocated after the map: it begins
/// <see cref="FontDistance"/> bytes after the map's first byte (the map's 12,544 bytes, then a 16-byte gap), and every one of the 1,753 recorded
/// reads past the grid falls inside the font record and equals the resource's byte (the maintainers' notes (not published);
/// oracle/contracts/sweep/getlos-verification/map-font-alias.json). Explicit bytes (a lockstep request's <c>map_neighbourhood</c>) take
/// precedence over the font; a byte that is neither stops the script.
/// </remarks>
// The data the per-point read of GameWorld.Obstructed reaches; not a port of its own.
public sealed class MapNeighbourhood(ushort pointerOffset, IReadOnlyDictionary<ushort, byte> bytes, ReadOnlyMemory<byte> font = default)
{
    /// <summary>The distance in bytes from the map's first byte to the font record that follows it in the native heap.</summary>
    public const int FontDistance = 12_560;

    /// <summary>
    /// The neighbourhood of a freshly loaded game: the UI font record (FONT/100 as the player's RESOURCE.GFF holds it) after the map.
    /// </summary>
    // C: the layout is the one of the captured cold save loads (arena, desert, Whitesands: the font 12,560 bytes after the map, its bytes those of
    // the resource). The native regeneration stages read the map's far pointer DS:0556, the 16 bytes at map + 12544 and the hash of the 16 after them (cr16_reads map_gap and font_head_sha256):
    // 7DD2:0004 and the same bytes after the cold loads of regen02-n2 (region 2) and regen21-n2 (region 33) and after a party
    // teleport into region 4 (regen02-tport04-n2, the map reallocated by the region change), so the block after the map is the same there.
    // The 16 bytes between the two blocks are the map block's 12 padding bytes (zero but the last, 0x77) and the next block's 4-byte far heap header:
    // its size in paragraphs (0x0207, the font record's 8,299 bytes and the header) and the previous block's segment (0x7DD2, the map's)
    // DIVERGENCE: the font's header is mutable in the original (drawing remaps its colour map, the maintainers' notes (not published)) where
    // here it stays the resource's: the hash of the font's first 16 bytes is the same in all three stages but not the resource's
    public static MapNeighbourhood FontAfterMap(ReadOnlyMemory<byte> fontRecord) => new(4, Gap(4), fontRecord);

    /// <summary>The bytes the native heap holds between the map's 12,544 bytes and the font record, by segment offset.</summary>
    // orig: the 16 bytes at map + 12544 in the native regeneration stages (oracle/contracts/sweeps/regenerations, controlled-entries.json reads map_gap)
    private static Dictionary<ushort, byte> Gap(ushort pointerOffset)
    {
        byte[] gap = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x77, 0x07, 0x02, 0xD2, 0x7D];
        var bytes = new Dictionary<ushort, byte>();
        for (var i = 0; i < gap.Length; i++)
        {
            bytes[(ushort)(pointerOffset + RegionGrid.Cells + i)] = gap[i];
        }
        return bytes;
    }

    /// <summary>The offset of the map pointer within its segment (4 in the native captures).</summary>
    public ushort PointerOffset { get; } = pointerOffset;

    /// <summary>Known bytes by segment offset.</summary>
    public IReadOnlyDictionary<ushort, byte> Bytes { get; } = bytes ?? throw new ArgumentNullException(nameof(bytes));

    /// <summary>The font record that follows the map, or empty when it is not known.</summary>
    public ReadOnlyMemory<byte> Font { get; } = font;

    /// <summary>This neighbourhood's explicit bytes over another's font: a request's recorded reads on the game's own layout.</summary>
    public MapNeighbourhood Over(MapNeighbourhood? layout) => layout is null ? this : new(PointerOffset, Bytes, layout.Font);

    /// <summary>The segment offset the read of point x, y reaches.</summary>
    public ushort Offset(int x, int y) => (ushort)(PointerOffset + y * RegionGrid.Width + x);

    /// <summary>The byte the read of point x, y finds; a byte that is not known stops the script.</summary>
    public byte Read(int x, int y)
    {
        var offset = Offset(x, y);
        if (Bytes.TryGetValue(offset, out var value))
        {
            return value;
        }
        var inFont = (ushort)(offset - PointerOffset) - FontDistance;
        return inFont >= 0 && inFont < Font.Length ? Font.Span[inFont]
            : throw new Scripting.ScriptUnsupportedException($"The line of sight reads the map point {x},{y} outside the grid (segment offset {offset}), a byte past the map's allocation that is not known.");
    }
}
