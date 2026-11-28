using System.Text.Json.Nodes;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the third and fourth GUI differential batches (oracle/contracts/differential/gui-v1-wave3-20, gui-v1-wave4-10 and gui-v1-wave4-edges,
/// the maintainers' notes (not published)): the 30 functions are bound to `dsun-headless differential` and answer their domain corners. The full replays
/// (99,510 + 39,125 + 8,464 cases, all equal) are `python tests/differential_replay.py --label <label> ...`.
/// </summary>
public sealed class DifferentialGuiWave3Tests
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
        throw new DirectoryNotFoundException("oracle/contracts/differential/" + label + " was not found above the test binaries.");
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

    [Theory]
    [InlineData("gui-v1-wave3-20", 20)]
    [InlineData("gui-v1-wave4-10", 10)]
    [InlineData("gui-v1-wave4-edges", 2)]
    public void EveryFunctionOfTheBatchIsBoundAndAnswersItsDomainCorners(string label, int count)
    {
        var specs = JsonNode.Parse(File.ReadAllText(Path.Combine(Folder(label), "contracts.json")))!.AsArray();
        Assert.Equal(count, specs.Count);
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
        var answers = response["cases"]!.AsArray();
        Assert.Equal(cases.Count, answers.Count);
        foreach (var answer in answers)
        {
            var id = (string?)answer!["id"];
            var status = (string?)answer["status"];
            // a corner outside a guarded profile (for example a state the profile's domain excludes) is rejected, never a crash
            Assert.True(status is "returned" or "rejected", id + ": " + status);
        }
        Assert.Contains(answers, a => (string?)a!["status"] == "returned");
    }

    [Fact]
    public void TheWaveThreeCursorWrappersLeaveTheSixWordsAsTheOriginalDid()
    {
        // sub_39AF0 with the page equal to the request draws and restores the page words; the locked profile leaves every word unchanged
        var specs = JsonNode.Parse(File.ReadAllText(Path.Combine(Folder("gui-v1-wave3-20"), "contracts.json")))!.AsArray();
        var spec = specs.First(s => (string?)s!["key"] == "gui3_cursor_draw_on_page")!;
        var state = Fill(spec["state"]!.AsArray(), false);
        var cases = new JsonArray
        {
            new JsonObject
            {
                ["id"] = "locked", ["function"] = "gui3_cursor_draw_on_page",
                ["arguments"] = new JsonObject { ["requested_page"] = 3 }, ["state"] = state,
            },
        };
        var before = state.ToJsonString();
        var response = Run(new JsonArray((JsonNode?)spec.DeepClone()), cases, "00");
        var answer = response["cases"]![0]!.AsObject();
        Assert.Equal("returned", (string?)answer["status"]);
        Assert.Equal(before, answer["state"]!.ToJsonString());
    }
}
