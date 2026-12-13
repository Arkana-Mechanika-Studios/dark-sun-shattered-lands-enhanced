using System.Text.Json.Nodes;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the cinematic-scene differential campaign (oracle/contracts/differential/cine-v1-3, the maintainers' notes (not published)): the scrolls, the block
/// dissolve, the stream frame, the sound cue and the stop of the colour cycles are bound to `dsun-headless differential` and answer hand-made cases. The full replay of the
/// original's goldens is `python tests/differential_replay.py --label cine-v1-3 ...`.
/// </summary>
public sealed class DifferentialCineScenesTests
{
    private const int Slots = 256;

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
        throw new DirectoryNotFoundException("oracle/contracts/differential/" + label + " was not found above the test binaries.");
    }

    private static JsonObject Spec(string key, string label = "cine-v1-3") =>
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

    // the two screen pages as the roots of slots 0 and 1, every other slot free; page 0 holds 1 + its column, page 1 is clear
    private static void Pages(JsonObject s)
    {
        s["surface_base"] = Words(Slots, h => h switch { 0 => 0xA000, 1 => 0xA3E8, _ => 0 });
        s["surface_right"] = Words(Slots, h => h < 2 ? 319 : 0);
        s["surface_bottom"] = Words(Slots, h => h < 2 ? 199 : 0);
        s["surface_flags"] = Words(Slots, h => h < 2 ? 0 : 0x80);
        s["page0"] = Words(320 * 200, i => 1 + i % 320 % 255);
    }

    private static JsonArray Words(int count, Func<int, int> value) => new(Enumerable.Range(0, count).Select(i => (JsonNode?)JsonValue.Create(value(i))).ToArray());

    private static JsonObject Answer(JsonObject spec, Action<JsonObject, JsonObject> set)
    {
        var arguments = Fresh(spec["arguments"]!.AsArray());
        var state = Fresh(spec["state"]!.AsArray());
        set(arguments, state);
        var folder = Path.Combine(Path.GetTempPath(), "dsun-differential-cine3-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var request = new JsonObject
        {
            ["schema"] = DifferentialCommand.RequestSchema,
            ["original_exe_sha256"] = "00",
            ["contracts_sha256"] = "00",
            ["seed"] = 1,
            ["functions"] = new JsonArray(spec.DeepClone()),
            ["cases"] = new JsonArray(new JsonObject { ["id"] = "hand", ["function"] = (string)spec["key"]!, ["arguments"] = arguments, ["state"] = state }),
        };
        File.WriteAllText(Path.Combine(folder, "request.json"), request.ToJsonString());
        DifferentialCommand.Run(Path.Combine(folder, "request.json"), Path.Combine(folder, "response.json"));
        var answer = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "response.json")))!["cases"]![0]!.AsObject();
        Assert.Equal("returned", (string?)answer["status"]);
        return answer;
    }

    private static int[] Values(JsonObject answer, string name) => answer["state"]![name]!.AsArray().Select(x => x!.GetValue<int>()).ToArray();

    [Fact]
    public void StoppingTheColourCyclesClearsOnlyTheRunningBitOfEverySlotAndStopsARunningTimer()
    {
        var answer = Answer(Spec("cine3_stop_cycles"), (a, s) =>
        {
            // slot 0 running and defined (flags 3), slot 1 defined only (2), slot 2 running only (1); the timer of handle 1 running (state 2)
            s["cycle_slots"] = Words(128, i => i switch { 0 => 3, 8 => 2, 16 => 1, 6 => 0x40, 7 => 8, _ => 0 });
            s["timers"] = Words(18, i => i == 3 ? 2 : 0);
            s["timer_handle"] = 1;
            s["cycling"] = 1;
        });
        var slots = Values(answer, "cycle_slots");
        Assert.Equal([2, 2, 0], new[] { slots[0], slots[8], slots[16] });
        // the slot's colour range stays as it was
        Assert.Equal([0x40, 8], slots.Skip(6).Take(2));
        Assert.Equal(1, Values(answer, "timers")[3]);
    }

    [Fact]
    public void ASoundCueOnADeviceThatRefusesSoundsCallsThePlayRequestOnceAndStoresTheCue()
    {
        var answer = Answer(Spec("cine3_sound_cue"), (a, s) =>
        {
            s["script_length"] = 10;
            s["script_position"] = 0;
            s["script_words"]![1] = 0x41;
            var descriptor = new int[16];
            descriptor[8] = 0x71;
            s["descriptor_bytes"] = Words(16, i => descriptor[i]);
            s["device_state"] = 2;
        });
        Assert.Equal(0x41, answer["state"]!["sound_cue"]!.GetValue<int>());
        var plays = Values(answer, "plays");
        Assert.Equal(1, plays[0]);
        Assert.Equal(1, plays[1]);
    }
}
