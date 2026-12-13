using System.Text;
using System.Text.Json.Nodes;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the script input differential wave (oracle/contracts/differential/script-input-v1, the maintainers' notes (not published)): the number
/// dialogs, Setvar and the machine's start answer hand-made cases. The full replay of the original's goldens is
/// `python tests/differential_replay.py --label script-input-v1 ...`.
/// </summary>
public sealed class DifferentialScriptInputTests
{
    private static readonly (string Name, int Offset, int Bytes)[] Regions =
    [
        ("global_flags", 0x0400, 101), ("global_words", 0x0480, 400), ("global_longs", 0x0620, 80), ("global_strings", 0x0680, 420),
        ("local_flags", 0x0840, 9), ("local_words", 0x0850, 64), ("local_longs", 0x08A0, 40), ("local_strings", 0x08D0, 420),
    ];

    private static JsonArray Numbers(IEnumerable<int> values) => new(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());

    // the case as the command reads it (numbers parsed from JSON text), the exit state and the result
    private static (JsonObject State, long Result) Run(string key, JsonObject arguments, JsonObject state)
    {
        var a = JsonNode.Parse(arguments.ToJsonString())!.AsObject();
        var s = JsonNode.Parse(state.ToJsonString())!.AsObject();
        var result = DifferentialScriptInput.Invoke(key, a, s);
        return (JsonNode.Parse(s.ToJsonString())!.AsObject(), result);
    }

    private static int[] Values(JsonObject s, string name) => s[name]!.AsArray().Select(x => x!.GetValue<int>()).ToArray();

    // the eight 80-byte answers, the last one repeated
    private static JsonObject Variables(params string[] answers)
    {
        var s = new JsonObject();
        foreach (var (name, _, bytes) in Regions)
        {
            s[name] = Numbers(new int[bytes]);
        }
        s["name_cells"] = Numbers(new int[60]);
        s["accumulator"] = 0;
        var data = new byte[80 * 8];
        for (var i = 0; i < 8; i++)
        {
            Encoding.ASCII.GetBytes(answers[Math.Min(i, answers.Length - 1)]).CopyTo(data, 80 * i);
        }
        s["answers"] = Numbers(data.Select(b => (int)b));
        s["dialogs"] = 0;
        return s;
    }

    [Fact]
    public void ReadNumberStoresTheTypedWordInTheNamedCell()
    {
        var s = Variables("  -7x");
        s = Run("input1_read_number", new JsonObject { ["cell"] = 0x8000_0484u }, s).State;
        // global word 2 holds -7
        Assert.Equal([0xF9, 0xFF], Values(s, "global_words")[4..6]);
        Assert.Equal(1, s["dialogs"]!.GetValue<int>());
    }

    [Fact]
    public void ReadMoneyAsksUntilTheAnswerIsAtMostTheMoney()
    {
        var s = Variables("500", "90", "30");
        s["money"] = 100;
        s = Run("input1_read_money", new JsonObject { ["cell"] = 0x3781_031Bu }, s).State;
        Assert.Equal((90, 2), (s["accumulator"]!.GetValue<int>(), s["dialogs"]!.GetValue<int>()));
    }

    [Fact]
    public void SetvarAsksForAssignmentsUntilTheMachineStops()
    {
        // kind 1 (global word) 3 = 258, then kind 3 (flag) 9 = 1; the last answer stops the machine
        var s = Variables("1", "3", "258", "3", "9", "1", "0", "0");
        s["pointers"] = new JsonArray(Regions.Reverse().Select(r => (JsonNode?)JsonValue.Create(0x8000_0000u | (uint)r.Offset)).ToArray());
        s["stop"] = 0;
        s = Run("input1_setvar", new JsonObject(), s).State;
        Assert.Equal([2, 1], Values(s, "global_words")[6..8]);
        Assert.Equal(0x02, Values(s, "global_flags")[1]);
        Assert.Equal((8, 1), (s["dialogs"]!.GetValue<int>(), s["stop"]!.GetValue<int>()));
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(-1, 0)]
    public void TheStartAnswersTheGateItLeaves(int inScriptAfter, int gate)
    {
        var s = new JsonObject
        {
            ["gate"] = 0, ["in_script"] = 5, ["alloc_error"] = 0, ["arena_setup"] = 2, ["in_script_after"] = inScriptAfter, ["pool"] = Numbers(new int[2600]),
            ["free_head"] = 7, ["arena_size"] = 0, ["master_runs"] = Numbers(new int[4]),
        };
        foreach (var (name, _, bytes) in Regions.Take(4))
        {
            s[name] = Numbers(Enumerable.Repeat(0x55, bytes));
        }
        (s, var result) = Run("input1_start", new JsonObject { ["count"] = 3, ["arena"] = 10000 }, s);
        Assert.Equal((gate, gate), ((int)result, s["gate"]!.GetValue<int>()));
        Assert.Equal([1, 99, 0, 2], Values(s, "master_runs"));
        Assert.Equal(inScriptAfter, s["in_script"]!.GetValue<int>());
        Assert.All(Values(s, "global_words"), b => Assert.Equal(0, b));
        if (gate == 2)
        {
            // the three nodes linked in order, the last ending the list
            Assert.Equal([1, 0, 2, 0, 0xFF, 0xFF], [.. Values(s, "pool")[11..13], .. Values(s, "pool")[24..26], .. Values(s, "pool")[37..39]]);
            Assert.Equal((0, 10000), (s["free_head"]!.GetValue<int>(), s["arena_size"]!.GetValue<int>()));
        }
    }
}
