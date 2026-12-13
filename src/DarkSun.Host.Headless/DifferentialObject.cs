using System.Text.Json.Nodes;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Host.Headless;

/// <summary>
/// The product side of the object-action check (the recorder (not published)): <see cref="ItemTrade.ActAt"/> over a world of eight objects, eight item
/// records and eight templates, its steps replaced by doubles that record each call as the original's traced callee (1 the instantiation, 2 the pick-up, 3 the
/// tile flag, 4 the drop, 5 the use-with, 6 the trade) and answer as the harness answers the original's.
/// </summary>
// Checks the object_* entries (sub_7BF4B exe 0x7359B); tests: DifferentialObjectTests
internal static class DifferentialObject
{
    private const int Objects = 8;
    private const int Records = 6;
    private const int Width = 4;

    /// <summary>Whether this batch handles a function key.</summary>
    public static bool Supports(string key) => key.StartsWith("object_", StringComparison.Ordinal);

    private static long L(JsonObject o, string k) => o[k]!.GetValue<long>();

    private static byte[] B(JsonObject o, string k) => DifferentialNext.B(o, k);

    /// <summary>Calls the product method for a key over the case's typed state, updating the state to the exit state, and returns the value.</summary>
    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        if (key != "object_act_at")
        {
            throw new NotSupportedException(key);
        }
        var catalog = new byte[3 * Objects];
        B(s, "kinds").CopyTo(catalog, 0);
        var layout = new ObjectLayout(new short[ObjectLayout.Kinds * ObjectLayout.FieldCount], new byte[ObjectLayout.FieldCount], [21, 58, 25, 71, 20]);
        var items = new byte[21 * Objects];
        var templates = new byte[20 * Objects];
        B(s, "items").CopyTo(items, 0);
        B(s, "templates").CopyTo(templates, 0);
        var world = new GameWorld(new ObjectStore(layout, catalog, new byte[]?[] { items, new byte[58], new byte[25], new byte[71], templates }),
            new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0),
            new LoggedScriptWorld(_ => throw new InvalidDataException("Unexpected script")));
        world.Registers.SelectedActor = (short)L(s, "actor");
        world.Inventory.State.HeldNode = (short)L(s, "held_node");
        world.Inventory.State.HeldOwner = (short)L(s, "held_owner");
        var calls = new List<int[]>();
        var useWith = (L(s, "use_answer") & 0xFF) != 0;
        var flag = (int)(L(s, "flag_answer") & 0xFFFF);
        world.ItemTrade.Steps = new ActAtSteps(
            handle => { calls.Add([1, handle]); return 0; },
            handle => calls.Add([2, handle]),
            (x, y) => { calls.Add([3, x, y]); return flag; },
            (x, y) => calls.Add([4, x, y]),
            (actor, owner, target) => { calls.Add([5, actor, owner, target]); return useWith; },
            (x, y, handle) => calls.Add([6, x, y, handle]));
        // the caller (RegionClicks) passes the object under the point and the point with the view's origin added
        var handle = (short)(L(s, "object_answer") & 0xFFFF);
        var px = (short)(L(a, "x") + L(s, "view_x"));
        var py = (short)(L(a, "y") + L(s, "view_y"));
        var result = world.ItemTrade.ActAt(handle, px, py) ? 1 : 0;
        var values = new List<long> { calls.Count };
        foreach (var call in calls)
        {
            values.Add(call[0]);
            values.AddRange(call.Skip(1).Select(v => (long)(v & 0xFFFF)));
            values.AddRange(Enumerable.Repeat(0L, Width - call.Length));
        }
        values.AddRange(Enumerable.Repeat(0L, Width * (Records - calls.Count)));
        s["steps"] = new JsonArray([.. values.Select(v => (JsonNode)v)]);
        return result;
    }
}
