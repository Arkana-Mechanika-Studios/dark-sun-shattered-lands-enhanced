using System.Text.Json.Nodes;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the world hooks differential wave (oracle/contracts/differential/world-hooks-v1, the maintainers' notes (not published)): the door action
/// trigger, the tile matcher, the window scroll, the queued-effect event, the item made in a slot and the taken summon answer hand-made cases. The full
/// replay of the original's goldens is `python tests/differential_replay.py --label world-hooks-v1 ...`.
/// </summary>
public sealed class DifferentialWorldHooksTests
{
    private static (JsonObject State, long Result) Run(string key, JsonObject arguments, JsonObject state)
    {
        var a = JsonNode.Parse(arguments.ToJsonString())!.AsObject();
        var s = JsonNode.Parse(state.ToJsonString())!.AsObject();
        var result = DifferentialWorldHooks.Invoke(key, a, s);
        return (JsonNode.Parse(s.ToJsonString())!.AsObject(), result);
    }

    private static int[] Values(JsonObject s, string name) => s[name]!.AsArray().Select(x => x!.GetValue<int>()).ToArray();

    private static JsonArray Numbers(IEnumerable<int> values) => new(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());

    // three nodes: 2 -> 0 -> -1; node 0 waits for the key 7 at the tile (7, 9) with priority 5, runs chunk 3 entry 0x20
    private static JsonObject Pool()
    {
        var pool = new int[16 * 13];
        int[] node0 = [0x20, 0, 3, 0, 7, 0, 9, 0, 0, 0, 5, 0xFF, 0xFF];
        int[] node2 = [0x10, 0, 4, 0, 8, 0, 9, 0, 0, 0, 5, 0, 0];
        node0.CopyTo(pool, 0);
        node2.CopyTo(pool, 26);
        return new JsonObject { ["pool_pointer"] = 0x8000_2000u, ["pool"] = Numbers(pool), ["runs"] = Numbers(new int[4]) };
    }

    [Fact]
    public void TheDoorActionNamesTheEventAndRunsTheTargetsTrigger()
    {
        var s = Pool();
        (s["gate"], s["door_head"], s["id"], s["names"], s["external_id"]) = (2, 2, 0, Numbers([0, 0, 0]), 7);
        (s["id_calls"], s["binds"]) = (Numbers([0, 0]), Numbers([0, 0]));
        var (exit, result) = Run("hooks1_door", new JsonObject { ["actor"] = 1, ["target"] = 5 }, s);
        Assert.Equal(1, result);
        Assert.Equal([5, 5, 1], Values(exit, "names"));
        Assert.Equal([1, 3, 0x20, 1], Values(exit, "runs"));
    }

    [Fact]
    public void AClosedGateRunsNothing()
    {
        var s = Pool();
        (s["gate"], s["door_head"], s["id"], s["names"], s["external_id"]) = (0, 2, 0, Numbers([4, 5, 6]), 7);
        (s["id_calls"], s["binds"]) = (Numbers([0, 0]), Numbers([0, 0]));
        var (exit, result) = Run("hooks1_door", new JsonObject { ["actor"] = 1, ["target"] = 5 }, s);
        Assert.Equal(0, result);
        Assert.Equal([4, 5, 6], Values(exit, "names"));
        Assert.Equal([0, 0, 0, 0], Values(exit, "runs"));
    }

    [Theory]
    [InlineData(5, 1)]
    [InlineData(6, 0)]
    public void TheTileMatcherNeedsThePriority(int priority, int ran)
    {
        var s = Pool();
        (s["event_x"], s["event_y"], s["priority"]) = (7, 9, priority);
        var (exit, result) = Run("hooks1_tile", new JsonObject { ["head"] = 2 }, s);
        Assert.Equal(ran, result);
        Assert.Equal(ran == 1 ? [1, 3, 0x20, 1] : new[] { 0, 0, 0, 0 }, Values(exit, "runs"));
    }

    [Fact]
    public void TheQueuedEffectEventShowsTheOwnersVisual()
    {
        var s = new JsonObject { ["payload_bytes"] = Numbers([0xFE, 0xFF, 3]), ["visuals"] = Numbers([0, 0, 0]) };
        var (exit, _) = Run("hooks1_effect_event", new JsonObject { ["payload"] = 0x8000_0000u }, s);
        Assert.Equal([1, 0xFFFE, 0], Values(exit, "visuals"));
    }

    [Fact]
    public void AnItemForNoObjectShowsTheNotice()
    {
        var s = new JsonObject { ["gives"] = Numbers(new int[6]), ["give_result"] = 0, ["notices"] = Numbers([0, 0]) };
        var (exit, result) = Run("hooks1_item_in_slot", new JsonObject { ["count"] = 1, ["template"] = 9, ["receiver"] = -3, ["giver"] = 9999, ["slot"] = 3 }, s);
        Assert.Equal(0, result);
        Assert.Equal([1, 0x1E89], Values(exit, "notices"));
    }

    [Fact]
    public void ATakenSummonHandleShowsTheNotice()
    {
        var s = new JsonObject { ["handle4_kind"] = 2, ["notices"] = Numbers([0, 0]) };
        var (exit, _) = Run("hooks1_summon_taken", new JsonObject { ["descriptor"] = 42, ["x"] = 10, ["y"] = 20, ["side"] = 1 }, s);
        Assert.Equal([1, 0x1EC7], Values(exit, "notices"));
    }
}
