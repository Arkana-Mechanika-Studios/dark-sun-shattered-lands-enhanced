using System.Text.Json.Nodes;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Host.Headless;

/// <summary>
/// The projection dsun.world-state.v1 (docs/LOCKSTEP_HOST.md): the C# world's state under the names and widths of the
/// oracle fixtures, so a recorded original state compares field for field. Numbers are JSON integers, arrays JSON integer
/// arrays, and the byte tables the protocol names (catalog, pools, effects, map flags) lower-case hex. A field the C# does not
/// hold is left out and listed in <see cref="Result.Unmodelled"/>, never invented.
/// </summary>
internal static class WorldStateProjection
{
    public const string Name = "dsun.world-state.v1";

    /// <summary>The name slots the projection carries: mode, event tile, context, actors, times, money, result.</summary>
    private const int FirstName = 0x20, LastName = 0x2C;

    /// <summary>What a load still does not reproduce. Every cell of this projection equals the original's at its restore return
    /// (six contracts, ~10,000 cells each) and after its whole load plus two events (70 cells, region02-event-load.json), the free
    /// lists, catalog counts, order head, registers, time and triggers included; the gaps are state outside the projection.
    /// <paramref name="rebuilt"/> tells whether the actors were rebuilt (the request named SEGOBJEX.GFF).</summary>
    public static IReadOnlyList<string> LoadDivergences(bool rebuilt) =>
    [
        "save blocks 19, 20, 21, 22, 24, 26, 27, 28 (unnamed engine state, among it the queued-event tables of segment 4010): not read",
        "party slot UI cells (DS:0546.., sub_24638), guest object graph and presence word (sub_2BACD, DS:17A0), combat block heap re-allocation, DS:1654: not modelled; none is in this projection",
        "scene suspend and rebuild around the restore (sub_27B2A, sub_27F55): display only, not modelled; with no scene open it changes none of the projected cells (contract region02-event-load.json); a load with a scene open has no original observation. A v2 request does open the scene after its load (region_open_scene sub_277F3 as RegionTransition.OpenScene: the combatants placed with their footprints, the party's tile events, the first draw's bitmap cache slots; GameSetup.OpenSceneAfterLoad), a v1 request does not",
        .. rebuilt ? Array.Empty<string>() : ["actor rebuild (sub_2F087 per visible actor), item word +12 clear, bitmap cache invalidation: not done, the request does not name SEGOBJEX.GFF"],
    ];

    /// <summary>The projected world state as JSON, with the notes on what the projection does not model.</summary>
    public sealed record Result(JsonObject State, IReadOnlyList<string> Unmodelled);

    public static Result Project(GameWorld world, ScriptVariables variables, uint randomState)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(variables);
        var state = new JsonObject();
        var unmodelled = new List<string>();

        for (var slot = FirstName; slot <= LastName; slot++)
        {
            state[$"name_{slot:x2}"] = world.Registers.Read(slot);
        }

        state["global_flags"] = Ints(variables.GlobalFlags.Select(x => (long)x));
        state["global_words"] = Ints(variables.GlobalWords.Select(x => (long)x));
        state["global_longs"] = Ints(variables.GlobalLongs.Select(x => (long)x));
        state["global_strings"] = Ints(variables.GlobalStrings.Select(x => (long)x));
        state["local_flags"] = Ints(variables.LocalFlags.Select(x => (long)x));
        state["local_words"] = Ints(variables.LocalWords.Select(x => (long)x));
        state["local_longs"] = Ints(variables.LocalLongs.Select(x => (long)x));
        state["local_strings"] = Ints(variables.LocalStrings.Select(x => (long)x));

        state["object_catalog"] = Hex(world.Objects.Catalog);
        for (var kind = 1; kind <= ObjectLayout.Kinds; kind++)
        {
            if (world.Objects.Pool((ObjectKind)kind) is { } pool)
            {
                state[$"pool_{kind}"] = Hex(pool);
            }
            else
            {
                unmodelled.Add($"pool_{kind}");
            }
        }

        var records = world.Actors.Records;
        for (var actor = 0; actor < ActorTable.Capacity; actor++)
        {
            foreach (var (field, (offset, width, signed)) in WorldFieldTables.ActorFields)
            {
                state[$"actor_{actor}_{field}"] = WorldFieldTables.Read(records[(actor * ActorTable.RecordSize + offset)..], width, signed);
            }
        }
        for (var index = 0; index < VisibleObjects.Capacity; index++)
        {
            state[$"visible_{index}_actor"] = world.Resolver.Visible.Owner(index);
        }

        var orders = world.Orders.Records;
        for (var slot = 0; slot < OrderTable.Slots; slot++)
        {
            foreach (var (field, offset, width, signed) in WorldFieldTables.CanonicalOrderFields)
            {
                state[$"order_{slot}_{field}"] = WorldFieldTables.Read(orders[(slot * OrderTable.RecordSize + offset)..], width, signed);
            }
        }
        state["active_order_head"] = world.Orders.Head;
        var lists = world.Resolver.FreeLists;
        // DS:4D70, 4D72, 4D74 and the item records' head DS:4D76
        state["free_lists"] = Ints([lists.Head(CatalogList.OrderSlots), lists.Head(CatalogList.Reserved), lists.Head(CatalogList.Actors),
            world.Objects.FreeItemRecord]);
        state["catalog_counts"] = Ints([lists.Count(CatalogList.Reserved), lists.Count(CatalogList.Actors)]);

        if (world.Effects is { } effects)
        {
            state["effects"] = Hex(effects.Table.Bytes[..EffectTable.BlockSize]);
            state["effect_count"] = effects.Table.Count;
        }
        else
        {
            unmodelled.Add("effects");
            unmodelled.Add("effect_count");
        }

        if (world.Map is { } map)
        {
            state["map_flags"] = Hex(MapFlagPlanes(map));
        }
        else
        {
            unmodelled.Add("map_flags");
        }

        state["party_guest_joined"] = world.Objects.Party.GuestJoined ? 1 : 0;
        state["party_guest_handle"] = world.Objects.Party.GuestHandle;
        state["random_state"] = randomState;
        return new Result(state, unmodelled);
    }

    private const int PlaneSize = 1568;

    /// <summary>The two bitplanes of the SAVE/9 layout: bit x * 98 + y (least significant first) of the first plane is the
    /// map flag 0x40, of the second 0x80. The inverse of SavedWorld.LiveMap.</summary>
    // orig: save_unpack_visibility_bits exe 0x6A054 (the save routine packs the same bits)
    public static byte[] MapFlagPlanes(RegionGrid map)
    {
        var planes = new byte[2 * PlaneSize];
        var bit = 0;
        for (var x = 0; x < RegionGrid.Width; x++)
        {
            for (var y = 0; y < RegionGrid.Height; y++, bit++)
            {
                if ((map[x, y] & RegionGrid.Flag40) != 0)
                {
                    planes[bit / 8] |= (byte)(1 << (bit % 8));
                }
                if ((map[x, y] & RegionGrid.Flag80) != 0)
                {
                    planes[PlaneSize + bit / 8] |= (byte)(1 << (bit % 8));
                }
            }
        }
        return planes;
    }

    private static JsonArray Ints(IEnumerable<long> values) => new([.. values.Select(v => (JsonNode)JsonValue.Create(v))]);

    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(bytes);
}
