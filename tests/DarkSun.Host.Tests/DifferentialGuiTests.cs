using System.Text.Json.Nodes;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the first GUI differential batch (oracle/contracts/differential/gui-v1-20, the maintainers' notes (not published)): the twenty functions are
/// bound to `dsun-headless differential`, and the retained vertical-popup counterexamples return what the original returned. The full 142,006-case replay
/// is `python tests/differential_replay.py --label gui-v1-20 ...` (it regenerates the inputs and compares every return and exit-state hash).
/// </summary>
public sealed class DifferentialGuiTests
{
    private static string Folder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "oracle", "contracts", "differential", "gui-v1-20");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }
        throw new DirectoryNotFoundException("oracle/contracts/differential/gui-v1-20 was not found above the test binaries.");
    }

    private static JsonObject Run(JsonArray functions, JsonArray cases, string contractsSha, out int exit)
    {
        var folder = Path.Combine(Path.GetTempPath(), "dsun-differential-gui-" + Guid.NewGuid().ToString("N"));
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
        exit = DifferentialCommand.Run(Path.Combine(folder, "request.json"), Path.Combine(folder, "response.json"));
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
        var response = Run(specs, cases, "00", out _);

        var answers = response["cases"]!.AsArray().Select(c => c!.AsObject()).ToArray();
        Assert.Equal(40, answers.Length);
        Assert.DoesNotContain(answers, a => (string?)a["status"] == "unsupported");
        Assert.All(answers, a => Assert.True((string?)a["status"] == "returned", (string?)a["id"] + ": " + (string?)a["reason"]));
        foreach (var answer in answers)
        {
            var spec = specs.First(s => (string?)s!["key"] == (string?)answer["function"])!;
            Assert.Equal(spec["state"]!.AsArray().Select(f => (string?)f!["name"]).Order(), answer["state"]!.AsObject().Select(p => p.Key).Order());
        }
    }

    [Fact]
    public void TheRetainedVerticalPopupCounterexamplesReturnWhatTheOriginalReturned()
    {
        // the oracle kept eight of the 513 first differences, each with the original's return; the jge after the add of the two words compares the unwrapped sum
        var report = JsonNode.Parse(File.ReadAllText(Path.Combine(Folder(), "report.json")))!.AsObject();
        var specs = JsonNode.Parse(File.ReadAllText(Path.Combine(Folder(), "contracts.json")))!.AsArray();
        var kept = report["divergences"]!.AsArray().Select(d => d!.AsObject()).Where(d => (string?)d["function"] == "gui_popup_vertical").ToArray();
        Assert.NotEmpty(kept);
        var cases = new JsonArray(kept.Select(d => (JsonNode?)d["case"]!.DeepClone()).ToArray());
        var functions = new JsonArray(specs.Where(s => (string?)s!["key"] == "gui_popup_vertical").Select(s => (JsonNode?)s!.DeepClone()).ToArray());
        var response = Run(functions, cases, (string)report["contracts_sha256"]!, out var exit);

        Assert.Equal(0, exit);
        var answers = response["cases"]!.AsArray().ToDictionary(c => (string)c!["id"]!, c => (int)c!["returned"]!);
        foreach (var d in kept)
        {
            Assert.Equal((int)d["original"]!["returned"]!, answers[(string)d["case"]!["id"]!]);
        }
    }
}
