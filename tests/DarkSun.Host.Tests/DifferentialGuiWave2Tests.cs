using System.Text.Json.Nodes;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the second GUI differential batch (oracle/contracts/differential/gui-v1-wave2-20, the maintainers' notes (not published)): the twenty functions are
/// bound to `dsun-headless differential`, and the retained counterexamples (the stored control corners of sub_39E62 and the button record word of sub_3ADC8) return and
/// leave exactly what the original did. The full 147,773-case replay is `python tests/differential_replay.py --label gui-v1-wave2-20 ...`.
/// </summary>
public sealed class DifferentialGuiWave2Tests
{
    private static string Folder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "oracle", "contracts", "differential", "gui-v1-wave2-20");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }
        throw new DirectoryNotFoundException("oracle/contracts/differential/gui-v1-wave2-20 was not found above the test binaries.");
    }

    private static JsonObject Run(JsonArray functions, JsonArray cases, string contractsSha)
    {
        var folder = Path.Combine(Path.GetTempPath(), "dsun-differential-gui2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var request = new JsonObject
        {
            ["schema"] = DifferentialCommand.RequestSchema,
            ["original_exe_sha256"] = "00",
            ["contracts_sha256"] = contractsSha,
            ["seed"] = 1,
            ["functions"] = functions,
            ["cases"] = cases,
        };
        File.WriteAllText(Path.Combine(folder, "request.json"), request.ToJsonString());
        DifferentialCommand.Run(Path.Combine(folder, "request.json"), Path.Combine(folder, "response.json"));
        return JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "response.json")))!.AsObject();
    }

    private static JsonObject Fill(JsonArray fields, bool maximum)
    {
        var values = new JsonObject();
        foreach (var field in fields)
        {
            var count = (int)field!["count"]!;
            var pick = field["choices"] is JsonArray choices ? choices[0]!.GetValue<long>() : (maximum ? field["maximum"] : field["minimum"])!.GetValue<long>();
            values[(string)field["name"]!] = count == 1 ? JsonValue.Create(pick) : new JsonArray(Enumerable.Range(0, count).Select(_ => (JsonNode?)JsonValue.Create(pick)).ToArray());
        }
        return values;
    }

    [Fact]
    public void EveryFunctionOfTheBatchIsBoundAndAnswersItsDomainCorners()
    {
        var specs = JsonNode.Parse(File.ReadAllText(Path.Combine(Folder(), "contracts.json")))!.AsArray();
        Assert.Equal(20, specs.Count);
        var cases = new JsonArray();
        foreach (var spec in specs)
        {
            foreach (var maximum in new[] { false, true })
            {
                cases.Add(new JsonObject
                {
                    ["id"] = (string)spec!["key"]! + (maximum ? "-max" : "-min"),
                    ["function"] = (string)spec["key"]!,
                    ["arguments"] = Fill(spec["arguments"]!.AsArray(), maximum),
                    ["state"] = Fill(spec["state"]!.AsArray(), maximum),
                });
            }
        }
        var response = Run(specs, cases, "00");

        var answers = response["cases"]!.AsArray().Select(c => c!.AsObject()).ToArray();
        Assert.Equal(40, answers.Length);
        Assert.All(answers, a => Assert.True((string?)a["status"] == "returned", (string?)a["id"] + ": " + (string?)a["status"] + " " + (string?)a["reason"]));
        foreach (var answer in answers)
        {
            var spec = specs.First(s => (string?)s!["key"] == (string?)answer["function"])!;
            Assert.Equal(spec["state"]!.AsArray().Select(f => (string?)f!["name"]).Order(), answer["state"]!.AsObject().Select(p => p.Key).Order());
        }
    }

    [Theory]
    [InlineData("gui_lookup_control_rectangle")]
    [InlineData("gui_shortcut_button")]
    public void TheRetainedCounterexamplesLeaveWhatTheOriginalLeft(string function)
    {
        // the oracle kept eight differences of each: the rectangle query copies the stored corners (it does not rebuild the right and bottom from the size);
        // the button lookup writes the record's own word at +0x5A (not the entry's id)
        var report = JsonNode.Parse(File.ReadAllText(Path.Combine(Folder(), "report.json")))!.AsObject();
        var specs = JsonNode.Parse(File.ReadAllText(Path.Combine(Folder(), "contracts.json")))!.AsArray();
        var kept = report["divergences"]!.AsArray().Select(d => d!.AsObject()).Where(d => (string?)d["function"] == function).ToArray();
        Assert.NotEmpty(kept);
        var cases = new JsonArray(kept.Select(d => (JsonNode?)d["case"]!.DeepClone()).ToArray());
        var functions = new JsonArray(specs.Where(s => (string?)s!["key"] == function).Select(s => (JsonNode?)s!.DeepClone()).ToArray());
        var response = Run(functions, cases, (string)report["contracts_sha256"]!);

        var answers = response["cases"]!.AsArray().ToDictionary(c => (string)c!["id"]!, c => c!.AsObject());
        foreach (var d in kept)
        {
            var id = (string)d["case"]!["id"]!;
            Assert.Equal("returned", (string?)answers[id]["status"]);
            Assert.Equal((int)d["original"]!["returned"]!, (int)answers[id]["returned"]!);
            Assert.True(JsonNode.DeepEquals(d["original"]!["state"], answers[id]["state"]), id + ": exit state differs from the original's");
        }
    }

    [Fact]
    public void TheChildQueryPacketOfTheMenuIdFunctionIsBoundAndAnswersItsCorners()
    {
        // oracle/contracts/differential/gui-query-child: 8,253 more native calls of gui_menu_find_id (a guaranteed root miss, linked children whose ids can match the word query).
        // The goldens hold the original's state hashes only; the full replay (all 8,253 equal) is `python the recorder (not published) --label gui-query-child --replay --host-verb differential ...`
        var folder = Path.Combine(Path.GetDirectoryName(Folder())!, "gui-query-child");
        var specs = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "contracts.json")))!.AsArray();
        var report = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "report.json")))!.AsObject();
        Assert.Single(specs);
        var cases = new JsonArray();
        foreach (var maximum in new[] { false, true })
        {
            cases.Add(new JsonObject
            {
                ["id"] = "q" + maximum,
                ["function"] = (string)specs[0]!["key"]!,
                ["arguments"] = Fill(specs[0]!["arguments"]!.AsArray(), maximum),
                ["state"] = Fill(specs[0]!["state"]!.AsArray(), maximum),
            });
        }
        var response = Run(specs, cases, (string)report["contracts_sha256"]!);
        var answers = response["cases"]!.AsArray().Select(c => c!.AsObject()).ToArray();
        Assert.Equal(2, answers.Length);
        Assert.All(answers, a => Assert.True((string?)a["status"] == "returned", (string?)a["id"] + ": " + (string?)a["status"] + " " + (string?)a["reason"]));
    }
}
