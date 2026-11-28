using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the recorded-interface party and inventory/creation batches (oracle/contracts/differential/party-v1-20, party-class-acceptance and inventory-creation-v1-23,
/// the maintainers' notes (not published)): the 43 functions are bound to `dsun-headless differential`, and each retained counterexample (the cleared active window of the command bar, the
/// input flush of the three picker callbacks, the action window free and the container callback, and the creation label's lost last character) returns and leaves exactly what the
/// original did. The full replays are `python tests/differential_replay.py --label LABEL ...` (126,153, 6,269 and 103,244 cases, all equal).
/// </summary>
public sealed class DifferentialPartyTests
{
    private static string Folder(string batch)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "oracle", "contracts", "differential", batch);
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }
        throw new DirectoryNotFoundException("oracle/contracts/differential/" + batch + " was not found above the test binaries.");
    }

    // the keys whose product method reads the player's DSUN.EXE tables (the creation tables, the power groups, the dice text)
    private static readonly HashSet<string> NeedsExecutable =
    [
        "party_can_take_class", "party_list_powers", "party_gain_absent_class", "inv_dice_text", "creation_restrict_alignment",
    ];

    private static JsonObject Run(JsonArray functions, JsonArray cases, string contractsSha)
    {
        var folder = Path.Combine(Path.GetTempPath(), "dsun-differential-party-" + Guid.NewGuid().ToString("N"));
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
    [InlineData("party-v1-20", 20)]
    [InlineData("party-class-acceptance", 1)]
    [InlineData("inventory-creation-v1-23", 23)]
    public void EveryFunctionOfTheBatchIsBoundAndAnswersItsDomainCorners(string batch, int count)
    {
        var specs = JsonNode.Parse(File.ReadAllText(Path.Combine(Folder(batch), "contracts.json")))!.AsArray();
        Assert.Equal(count, specs.Count);
        var cases = new JsonArray();
        foreach (var spec in specs.Where(s => !NeedsExecutable.Contains((string)s!["key"]!)))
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
        Assert.Equal(cases.Count, answers.Length);
        Assert.All(answers, a => Assert.True((string?)a["status"] == "returned", (string?)a["id"] + ": " + (string?)a["status"] + " " + (string?)a["reason"]));
        foreach (var answer in answers)
        {
            var spec = specs.First(s => (string?)s!["key"] == (string?)answer["function"])!;
            Assert.Equal(spec["state"]!.AsArray().Select(f => (string?)f!["name"]).Order(), answer["state"]!.AsObject().Select(p => p.Key).Order());
        }
    }

    [Theory]
    [InlineData("party-v1-20")]
    [InlineData("inventory-creation-v1-23")]
    public void TheRetainedCounterexamplesLeaveWhatTheOriginalLeft(string batch)
    {
        // the retained differences are the first eight cases of each function the product once answered differently: the command bar clearing DS:11A4 when it was not up, the
        // sub_29325 queue flush after an ignored picker, action window or container message, and the label's terminator one byte early
        var report = JsonNode.Parse(File.ReadAllText(Path.Combine(Folder(batch), "report.json")))!.AsObject();
        var specs = JsonNode.Parse(File.ReadAllText(Path.Combine(Folder(batch), "contracts.json")))!.AsArray();
        var kept = report["divergences"]!.AsArray().Select(d => d!.AsObject()).ToArray();
        Assert.NotEmpty(kept);
        var keys = kept.Select(d => (string)d["function"]!).Distinct().ToArray();
        var cases = new JsonArray(kept.Select(d => (JsonNode?)d["case"]!.DeepClone()).ToArray());
        var functions = new JsonArray(specs.Where(s => keys.Contains((string)s!["key"]!)).Select(s => (JsonNode?)s!.DeepClone()).ToArray());
        var response = Run(functions, cases, (string)report["contracts_sha256"]!);

        var answers = response["cases"]!.AsArray().ToDictionary(c => (string)c!["id"]!, c => c!.AsObject());
        foreach (var d in kept)
        {
            var id = (string)d["case"]!["id"]!;
            Assert.Equal("returned", (string?)answers[id]["status"]);
            Assert.True(JsonNode.DeepEquals(d["original"]!["returned"], answers[id]["returned"]), id + ": returned value differs from the original's");
            Assert.True(JsonNode.DeepEquals(d["original"]!["state"], answers[id]["state"]), id + ": exit state differs from the original's");
        }
    }
}
