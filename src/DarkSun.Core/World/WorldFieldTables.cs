using System.Buffers.Binary;

namespace DarkSun.Core.World;

/// <summary>
/// The typed cells of the actor and order records, under the names the oracle fixtures project them
/// (the maintainers' notes (not published), the maintainers' notes (not published)). The replay tests rebuild and compare worlds with these tables and the
/// lockstep host projects them, so a recorded original state and a C# state compare field for field.
/// </summary>
public static class WorldFieldTables
{
    /// <summary>The actor record's typed cells: name, offset, width, signed.</summary>
    public static readonly Dictionary<string, (int Offset, int Width, bool Signed)> ActorFields = new()
    {
        ["flags"] = (0, 1, false), ["visible_index"] = (1, 2, true), ["sprite_x"] = (3, 2, true), ["sprite_y"] = (5, 2, true),
        ["anchor_x"] = (7, 1, true), ["anchor_y"] = (8, 1, true), ["cached_x"] = (9, 2, false), ["cached_y"] = (11, 2, false),
        ["z"] = (13, 1, true), ["direction"] = (14, 1, false), ["bitmap_cache_index"] = (15, 2, true), ["bitmap_frame"] = (17, 1, false),
        ["width"] = (18, 1, true), ["height"] = (19, 1, true), ["animation_state"] = (20, 1, false), ["animation"] = (21, 2, true),
        ["animation_frame"] = (23, 1, false), ["bitmap_id"] = (24, 2, false), ["template"] = (26, 2, true), ["animation_tick"] = (28, 4, false),
    };

    /// <summary>The order record's fields: name, offset, width, signed. The runtime_triggers captures use the older names
    /// (clear_word, noorders_entry, noorders_chunk) for words the newer captures call visibility, idle_entry and idle_chunk.</summary>
    public static readonly (string Name, int Offset, int Width, bool Signed)[] OrderFields =
    [
        ("target_or_x", 0, 2, true), ("y", 2, 2, true), ("kind", 4, 2, true), ("visibility", 6, 2, true),
        ("clear_word", 6, 2, true), ("idle_entry", 8, 2, false), ("noorders_entry", 8, 2, false), ("visible_entry", 10, 2, false),
        ("idle_chunk", 12, 2, true), ("noorders_chunk", 12, 2, true), ("visible_chunk", 14, 2, true), ("flags", 16, 1, false),
        ("previous", 17, 1, false), ("next", 18, 1, true),
    ];

    private static readonly HashSet<string> OlderOrderNames = ["clear_word", "noorders_entry", "noorders_chunk"];

    /// <summary>The order fields without the older aliases: one name per cell.</summary>
    public static IEnumerable<(string Name, int Offset, int Width, bool Signed)> CanonicalOrderFields =>
        OrderFields.Where(f => !OlderOrderNames.Contains(f.Name));

    /// <summary>A little-endian cell of 1, 2 or 4 bytes.</summary>
    public static long Read(ReadOnlySpan<byte> at, int width, bool signed) => (width, signed) switch
    {
        (1, false) => at[0],
        (1, true) => (sbyte)at[0],
        (2, false) => BinaryPrimitives.ReadUInt16LittleEndian(at),
        (2, true) => BinaryPrimitives.ReadInt16LittleEndian(at),
        (4, false) => BinaryPrimitives.ReadUInt32LittleEndian(at),
        _ => BinaryPrimitives.ReadInt32LittleEndian(at),
    };
}
