using System.Text.Json.Nodes;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Host.Headless;

/// <summary>
/// The product side of the attack-reach check (the recorder (not published)): <see cref="AttackReach.Reaches(int, int)"/> and
/// <see cref="ObjectGraphs.Collect"/> over the case's synthetic object world: its field layout, catalog and five pools of sixteen records.
/// </summary>
// Checks the reach_* entries (sub_281AE exe 0x1D5AE, sub_2BACD exe 0x20ECD); tests: DifferentialReachTests
internal static class DifferentialReach
{
    private const int Handles = 24;
    private const int CatalogEntry = 3;

    /// <summary>Whether this batch handles a function key.</summary>
    public static bool Supports(string key) => key.StartsWith("reach_", StringComparison.Ordinal);

    private static long L(JsonObject o, string k) => o[k]!.GetValue<long>();

    private static byte[] B(JsonObject o, string k) => DifferentialNext.B(o, k);

    private static T[] Values<T>(JsonObject o, string k, Func<long, T> convert) => [.. o[k]!.AsArray().Select(v => convert(v!.GetValue<long>()))];

    private static JsonArray Array(IEnumerable<int> values) => new([.. values.Select(v => (JsonNode)v)]);

    /// <summary>Calls the product method for a key over the case's typed state, updating the state to the exit state, and returns the value.</summary>
    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        var layout = new ObjectLayout(Values(s, "offsets", v => (short)v), Values(s, "types", v => (byte)v), Values(s, "strides", v => (int)v),
            Values(s, "edges", v => (short)v));
        var catalog = new byte[(ObjectStore.ReferenceHandle + 1) * CatalogEntry];
        B(s, "catalog").CopyTo(catalog, 0);
        B(s, "reference_entry").CopyTo(catalog, ObjectStore.ReferenceHandle * CatalogEntry);
        string[] pools = ["items", "combatants", "names", "characters", "templates"];
        var bytes = pools.Select(name => B(s, name)).ToArray();
        var store = new ObjectStore(layout, catalog, bytes);
        store.LastError = (int)L(s, "error");
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0),
            new LoggedScriptWorld(_ => throw new InvalidDataException("Unexpected script")));
        long result;
        if (key == "reach_collect")
        {
            var graph = B(s, "graph");
            result = world.Contents.Graphs.Collect((short)L(a, "handle"), graph);
            s["graph"] = Array(graph.Select(b => (int)b));
        }
        else if (key == "reach_reaches")
        {
            world.Registers.Mode = (short)L(s, "in_combat");
            B(s, "blows").CopyTo(world.CombatState.BlowsUsed, 0);
            B(s, "swings").CopyTo(world.CombatState.Swings, 0);
            world.CombatState.AmmunitionEnchant = (byte)L(s, "enchant");
            result = new AttackReach(world).Reaches((int)L(a, "record"), (short)L(a, "distance"));
            s["enchant"] = world.CombatState.AmmunitionEnchant;
        }
        else
        {
            throw new NotSupportedException(key);
        }
        s["catalog"] = Array(catalog.Take(Handles * CatalogEntry).Select(b => (int)b));
        s["reference_entry"] = Array(catalog.Skip(ObjectStore.ReferenceHandle * CatalogEntry).Take(CatalogEntry).Select(b => (int)b));
        for (var i = 0; i < pools.Length; i++)
        {
            s[pools[i]] = Array(bytes[i].Select(b => (int)b));
        }
        s["error"] = (short)store.LastError;
        if (store.TraversalOverflowed)
        {
            s["overflow"] = 1;
        }
        return result;
    }
}
