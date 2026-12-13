using System.Text.Json.Nodes;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the presentation differential waves (oracle/contracts/differential/present-v1-1 and present-v1-2, the maintainers' notes (not published)): the display
/// hold, the combat background release, the plate restore and the fades are bound to `dsun-headless differential` and answer hand-made cases. The full replays of the original's
/// goldens are `python tests/differential_replay.py --label present-v1-1 ...` and `--label present-v1-2`.
/// </summary>
public sealed class DifferentialPresentTests
{
    private static string Folder(string label)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "oracle", "contracts", "differential", label);
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }
        throw new DirectoryNotFoundException($"oracle/contracts/differential/{label} was not found above the test binaries.");
    }

    private static JsonObject Spec(string label, string key) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(Folder(label), "contracts.json")))!.AsArray().First(s => (string?)s!["key"] == key)!.AsObject();

    // every field at its first choice, or 0 clamped into its range
    private static JsonObject Fresh(JsonArray fields)
    {
        var values = new JsonObject();
        foreach (var field in fields.Select(f => f!.AsObject()))
        {
            var value = field["choices"] is JsonArray choices ? choices[0]!.GetValue<long>()
                : Math.Max(field["minimum"]!.GetValue<long>(), Math.Min(0, field["maximum"]!.GetValue<long>()));
            var count = field["count"]!.GetValue<int>();
            values[(string)field["name"]!] = count > 1 ? new JsonArray(Enumerable.Range(0, count).Select(_ => (JsonNode?)JsonValue.Create(value)).ToArray()) : value;
        }
        return values;
    }

    private static JsonArray Numbers(IEnumerable<int> values) => new(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());

    // a surface table whose every slot is free (flag 80h), the two pages at A000h and A400h
    private static void Table(JsonObject s)
    {
        s["surface_flags"] = Numbers(Enumerable.Range(0, 256).Select(h => h < 2 ? 0 : 0x80));
        s["surface_base"] = Numbers(Enumerable.Range(0, 256).Select(h => h switch { 0 => 0xA000, 1 => 0xA400, _ => 0 }));
        s["surface_right"] = Numbers(Enumerable.Range(0, 256).Select(h => h < 2 ? 319 : 0));
        s["surface_bottom"] = Numbers(Enumerable.Range(0, 256).Select(h => h < 2 ? 199 : 0));
        s["arena_next"] = 0xA800;
        s["arena_limit"] = 0xAC00;
    }

    private static JsonObject Answer(string label, string key, Action<JsonObject, JsonObject> set)
    {
        var spec = Spec(label, key);
        var arguments = Fresh(spec["arguments"]!.AsArray());
        var state = Fresh(spec["state"]!.AsArray());
        set(arguments, state);
        var folder = Path.Combine(Path.GetTempPath(), "dsun-differential-present-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var request = new JsonObject
        {
            ["schema"] = DifferentialCommand.RequestSchema,
            ["original_exe_sha256"] = "00",
            ["contracts_sha256"] = "00",
            ["seed"] = 1,
            ["functions"] = new JsonArray(spec.DeepClone()),
            ["cases"] = new JsonArray(new JsonObject { ["id"] = "hand", ["function"] = key, ["arguments"] = arguments, ["state"] = state }),
        };
        File.WriteAllText(Path.Combine(folder, "request.json"), request.ToJsonString());
        DifferentialCommand.Run(Path.Combine(folder, "request.json"), Path.Combine(folder, "response.json"));
        var answer = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "response.json")))!["cases"]![0]!.AsObject();
        Directory.Delete(folder, true);
        Assert.True((string?)answer["status"] == "returned", answer.ToJsonString());
        return answer;
    }

    private static int[] Values(JsonObject answer, string name) => answer["state"]![name]!.AsArray().Select(x => x!.GetValue<int>()).ToArray();

    private static int Value(JsonObject answer, string name) => answer["state"]![name]!.GetValue<int>();

    [Theory]
    [InlineData(2, 0, 1, 0)]
    [InlineData(1, 0, 0, 1)]
    [InlineData(5, 1, 0, 1)]
    [InlineData(-1, 0, -1, 0)]
    public void TheHoldIsCountedDownAndTheDisplayExchangedOnlyAtZero(int hold, int reset, int left, int exchanges)
    {
        var answer = Answer("present-v1-1", "present1_display_hold", (a, s) =>
        {
            a["reset"] = reset;
            s["hold"] = hold;
            s["redraw"] = 7;
            s["exchange_enabled"] = 7;
        });
        Assert.Equal(left, Value(answer, "hold"));
        Assert.Equal(exchanges, Values(answer, "exchanges")[0]);
        Assert.Equal(exchanges == 1 ? 1 : 7, Value(answer, "redraw"));
        Assert.Equal(exchanges == 1 ? 1 : 7, Value(answer, "exchange_enabled"));
    }

    [Fact]
    public void TheReleaseFreesTheDigitsAndReleasesTheScratchSubSurface()
    {
        var answer = Answer("present-v1-1", "present1_combat_release", (a, s) =>
        {
            Table(s);
            var flags = Values(new JsonObject { ["state"] = s.DeepClone() }, "surface_flags");
            flags[5] = 0x40;
            s["surface_flags"] = Numbers(flags);
            s["numbers"] = 0x8401_0004L;
            s["scratch_surface"] = 5;
        });
        Assert.Equal(0, Value(answer, "numbers"));
        Assert.Equal(-1, Value(answer, "scratch_surface"));
        Assert.Equal(0xC0, Values(answer, "surface_flags")[5]);
    }

    [Fact]
    public void ThePlateIsCopiedOntoBothPagesOnceAfterItWasDrawn()
    {
        var answer = Answer("present-v1-1", "present1_plate", (a, s) =>
        {
            Table(s);
            // slot 2: a 101 x 35 sub-surface of page 1 below the plate, its pixels colour 9
            var flags = Values(new JsonObject { ["state"] = s.DeepClone() }, "surface_flags");
            flags[2] = 0x40;
            s["surface_flags"] = Numbers(flags);
            s["surface_base"]![2] = 2;
            s["surface_top"]![2] = 100;
            s["surface_right"]![2] = 100;
            s["surface_bottom"]![2] = 134;
            s["page1"] = Numbers(Enumerable.Range(0, 64000).Select(i => i / 320 is >= 100 and <= 134 && i % 320 <= 100 ? 9 : 0));
            s["plate_drawn"] = 1;
            s["plate_background"] = 2;
        });
        Assert.Equal(0, Value(answer, "plate_drawn"));
        Assert.Equal(9, Values(answer, "page0")[4 * 320 + 215]);
        Assert.Equal(9, Values(answer, "page1")[38 * 320 + 315]);
        Assert.Equal(0, Values(answer, "page0")[3 * 320 + 215]);
    }

    [Fact]
    public void AFadeToColourWritesEveryUsedColourAPassAndEndsOnTheTarget()
    {
        var answer = Answer("present-v1-2", "present2_fade_to_colour", (a, s) =>
        {
            Table(s);
            s["page0"] = Numbers(Enumerable.Range(0, 64000).Select(i => i % 2 == 0 ? 3 : 4));
            var palette = new int[768];
            (palette[9], palette[10], palette[11]) = (2, 0, 0);
            (palette[12], palette[13], palette[14]) = (0, 1, 0);
            s["palette"] = Numbers(palette);
            a["surface"] = 0;
            a["colour"] = 0;
        });
        var palette = Values(answer, "palette");
        Assert.Equal([0, 0, 0, 0, 0, 0], palette[9..15]);
        // two passes (the largest distance), each writing colours 3 and 4: the index and three components each
        var log = Values(answer, "dac_log");
        Assert.Equal(16, log[0]);
        Assert.Equal([0xC8, 3, 0xC9, 1, 0xC9, 0, 0xC9, 0, 0xC8, 4, 0xC9, 0, 0xC9, 1, 0xC9, 0], log[2..18]);
    }
}
