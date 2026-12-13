using System.Text.Json.Nodes;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the attack-reach check (oracle/contracts/differential/attack-reach-v1, the maintainers' notes (not published)): the reach test and the
/// graph collection over a hand-made synthetic world. The full replay of the original's goldens is
/// `python tests/differential_replay.py --label attack-reach-v1 ...`.
/// </summary>
public sealed class DifferentialReachTests
{
    private const int None = 9999;
    private const int Handles = 24;
    private static readonly int[] Strides = [21, 58, 25, 71, 20];

    private static JsonArray Numbers(IEnumerable<int> values) => new([.. values.Select(v => (JsonNode)v)]);

    private static void Put(int[] data, int at, int value) => (data[at], data[at + 1]) = (value & 0xFF, (value >> 8) & 0xFF);

    // the module's synthetic layout: items follow next (1, +6), pack (0x4F, +12) and name (2, +18); combatants armour (0x4D, +10), weapon
    // (0x4E, +12), pack (0x4F, +14), an empty slot, a hand (0x50, +16) and the character (71, +20)
    private static JsonObject World(int[] catalog, int[] items, int[] combatants, int[] templates)
    {
        var offsets = Enumerable.Repeat(-1, 5 * 99).ToArray();
        var types = new int[99];
        var edges = new int[5 * 17];
        (types[1], types[2], types[71], types[0x4D], types[0x4E], types[0x4F], types[0x50]) = (0x16, 3, 4, 0x15, 0x15, 0x15, 0x15);
        (offsets[1], offsets[0x4F], offsets[2]) = (6, 12, 18);
        (offsets[99 + 0x4D], offsets[99 + 0x4E], offsets[99 + 0x4F], offsets[99 + 0x50], offsets[99 + 71]) = (10, 12, 14, 16, 20);
        int[] itemEdges = [1, 0x4F, 2];
        int[] combatEdges = [0x4D, 0x4E, 0x4F, 0, 0x50, 71];
        itemEdges.CopyTo(edges, 0);
        edges[16] = itemEdges.Length - 1;
        combatEdges.CopyTo(edges, 17);
        edges[17 + 16] = combatEdges.Length - 1;
        return new JsonObject
        {
            ["offsets"] = Numbers(offsets), ["types"] = Numbers(types), ["strides"] = Numbers(Strides), ["edges"] = Numbers(edges),
            ["pool_table"] = Numbers(new int[5]), ["record_pointers"] = Numbers(new int[5]), ["reference_handle"] = 0x208,
            ["catalog"] = Numbers(catalog), ["reference_entry"] = Numbers(new int[3]),
            ["items"] = Numbers(items), ["combatants"] = Numbers(combatants), ["names"] = Numbers(new int[16 * 25]),
            ["characters"] = Numbers(new int[16 * 71]), ["templates"] = Numbers(templates),
            ["error"] = 0, ["overflow"] = 0, ["address_latch"] = 0, ["format_latch"] = 0,
        };
    }

    // handle 0 a combatant (record 0) holding the item handle 4 (record 0, template 1) in its weapon hand and the handle 5 (record 1, an
    // item of slot 1 with the given count) in its pack; template 1 has the given range and flags
    private static JsonObject Archer(int range, int flags, int ammunition, bool pack = true)
    {
        var catalog = new int[3 * Handles];
        (catalog[0], catalog[1]) = (2, 0);
        (catalog[12], catalog[13]) = (1, 0);
        (catalog[15], catalog[16]) = (1, 1);
        var items = new int[16 * 21];
        var combatants = new int[16 * 58];
        var templates = new int[16 * 20];
        foreach (var record in new[] { 0, 1 })
        {
            Put(items, record * 21 + 6, None);
            Put(items, record * 21 + 12, None);
            Put(items, record * 21 + 18, None);
        }
        Put(items, 10, 1);
        Put(items, 21 + 10, 2);
        items[21 + 17] = 1;
        items[21 + 20] = 3;
        Put(items, 21 + 2, ammunition);
        Put(combatants, 4, 0);
        Put(combatants, 10, None);
        Put(combatants, 12, 4);
        Put(combatants, 14, pack ? 5 : None);
        Put(combatants, 16, None);
        Put(combatants, 20, None);
        (templates[20], templates[30]) = (flags, range);
        var s = World(catalog, items, combatants, templates);
        s["in_combat"] = 0;
        s["blows"] = Numbers(new int[42]);
        s["swings"] = Numbers(new int[42]);
        s["enchant"] = 0;
        return s;
    }

    // the state as the runner gives it (numbers parsed from text), updated in place to the exit state
    private static long Run(string key, JsonObject arguments, JsonObject state)
    {
        var a = JsonNode.Parse(arguments.ToJsonString())!.AsObject();
        var s = JsonNode.Parse(state.ToJsonString())!.AsObject();
        var result = DifferentialReach.Invoke(key, a, s);
        foreach (var name in s.Select(p => p.Key).ToArray())
        {
            state[name] = JsonNode.Parse(s[name]!.ToJsonString());
        }
        return result;
    }

    private static long Reach(JsonObject s, int distance) => Run("reach_reaches", new JsonObject { ["record"] = 0, ["distance"] = distance }, s);

    [Fact]
    public void AMissileWeaponWithAmmunitionReachesItsRange()
    {
        var s = Archer(range: 5, flags: 8, ammunition: 12);
        Assert.Equal(1, Reach(s, 5));
        Assert.Equal(3, s["enchant"]!.GetValue<int>());
        Assert.Equal(0, Reach(Archer(5, 8, 12), 6));
    }

    [Fact]
    public void AMissileWeaponWithoutAmmunitionDoesNotReach()
    {
        Assert.Equal(0, Reach(Archer(5, 8, 0), 2));
        Assert.Equal(0, Reach(Archer(5, 8, 12, pack: false), 2));
    }

    [Fact]
    public void AThrownWeaponNeedsNoAmmunitionAndAMeleeWeaponIsNotFound()
    {
        Assert.Equal(1, Reach(Archer(3, 0, 0, pack: false), 3));
        Assert.Equal(0, Reach(Archer(1, 0, 0), 1));
    }

    [Fact]
    public void InCombatACombatantThatHasSwungDoesNotReach()
    {
        var s = Archer(5, 8, 12);
        s["in_combat"] = 1;
        s["swings"]!.AsArray()[0] = 1;
        Assert.Equal(0, Reach(s, 2));
    }

    [Fact]
    public void TheCollectionListsTheCombatantAndItsThings()
    {
        var s = Archer(5, 8, 12);
        s["graph"] = Numbers(new int[800]);
        Assert.Equal(3, Run("reach_collect", new JsonObject { ["handle"] = 0 }, s));
        var graph = s["graph"]!.AsArray().Select(v => v!.GetValue<int>()).ToArray();
        // the root (operation 1, the count in its parent byte, its stride at +8), the weapon, then the pack's item (operation 2, parent 0,
        // the item kind, the record and the property that leads to it); the absent character reference adds no entry
        Assert.Equal([1, 3, 2, 0, 0, 0, 0, 0, 58, 0], graph[..10]);
        Assert.Equal([2, 0, 1, 0, 0, 0, 0x4E, 0, 21, 0], graph[10..20]);
        Assert.Equal([2, 0, 1, 0, 1, 0, 0x4F, 0, 21, 0], graph[20..30]);
        Assert.Equal(0xFF, graph[30]);
    }
}
