using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Host.Headless;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// Replays the loader's lockstep evidence (oracle/contracts/loader/region02-event-load.json): the original loaded the
/// region 2 save through its disk loader (exe 0x69218, whole: copy, scene suspend, bank restore, wrapper pass, rebuild), then ran
/// GPL 3:68 twice. The contract keeps the original's values of every cell where the first C# loader differed (62 deltas) and of
/// the six cells the comparison excluded (8): the C# host runs the same request now and every one of those 70 values must be the
/// C#'s too. The cells they do not list agreed already (the contract's "agreement"), and the retained 8,214-field comparison of
/// region02-event-load-replay.json is hash-bound only; this test compares the values the contract keeps.
/// </summary>
// orig: save_copy_from_disk exe 0x69218; the lockstep host: EventLockstep (docs/LOCKSTEP_HOST.md)
public sealed class LoaderEventReplayTests(ITestOutputHelper output)
{
    private static string? Ancestor(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, relative)) || Directory.Exists(Path.Combine(dir.FullName, relative)))
            {
                return Path.Combine(dir.FullName, relative);
            }
        }
        return null;
    }

    [Fact]
    public void TheCellsTheOriginalShowsAfterItsLoadAndTwoEventsAreTheCSharpsToo()
    {
        var evidence = Ancestor(Path.Combine("oracle", "contracts", "loader", "region02-event-load.json"));
        var replay = Ancestor(Path.Combine("oracle", "contracts", "loader", "region02-event-load-replay.json"));
        var save = TestInputs.Save("region02-contract.SAV");
        if (evidence is null || replay is null || save is null || GameDirectory.Locate() is null)
        {
            output.WriteLine("NOT REPLAYABLE: contract, game or the region 2 save (the maintainers' saved game region02-contract.SAV (not published)) not at hand");
            Assert.False(Environment.GetEnvironmentVariable("DSUN_REQUIRE_REPLAY") == "1");
            return;
        }
        var contract = JsonNode.Parse(File.ReadAllText(evidence))!.AsObject();
        var request = JsonNode.Parse(File.ReadAllText(replay))!["request"]!.AsObject();
        if (Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(save))) != (string)contract["save_sha256"]!)
        {
            output.WriteLine("NOT REPLAYABLE: the maintainers' saved game region02-contract.SAV (not published) is not the contract's save");
            Assert.False(Environment.GetEnvironmentVariable("DSUN_REQUIRE_REPLAY") == "1");
            return;
        }
        request["save"]!["path"] = save;
        var folder = Path.Combine(Path.GetDirectoryName(save)!, "..", "loader-events");
        Directory.CreateDirectory(folder);
        var requestPath = Path.Combine(folder, "request.json");
        var responsePath = Path.Combine(folder, "response.json");
        var requestBytes = System.Text.Encoding.UTF8.GetBytes(request.ToJsonString());
        File.WriteAllBytes(requestPath, requestBytes);
        Assert.Equal(0, EventLockstep.Run(requestBytes, request, requestPath, responsePath));
        var states = JsonNode.Parse(File.ReadAllText(responsePath))!["events"]!.AsArray().ToDictionary(e => (string)e!["id"]!, e => e!["state"]!);

        var checkedCells = 0;
        var differ = new List<string>();
        foreach (var delta in contract["unexpected_deltas"]!.AsArray().Concat(contract["excluded_divergences"]!.AsArray()))
        {
            var state = states[(string)delta!["id"]!];
            var field = (string)delta["field"]!;
            var original = delta["original"]!;
            // "global_flags[2]" names one cell of an array field; the excluded fields give whole arrays (the free list heads are a
            // prefix of the C#'s four, the original's are the first three words the contract shows)
            JsonNode? ours;
            if (field.EndsWith(']'))
            {
                var open = field.IndexOf('[');
                ours = state[field[..open]]![int.Parse(field[(open + 1)..^1])];
            }
            else
            {
                ours = state[field];
                if (original is JsonArray prefix && ours is JsonArray all)
                {
                    ours = new JsonArray([.. all.Take(prefix.Count).Select(n => JsonNode.Parse(n!.ToJsonString()))]);
                }
            }
            checkedCells++;
            if (original.ToJsonString() != ours!.ToJsonString())
            {
                differ.Add($"{delta["id"]} {field}: original {original.ToJsonString()}, C# {ours.ToJsonString()}");
            }
        }
        output.WriteLine($"{checkedCells} cells the original shows after its load and events: {differ.Count} differ in the C#");
        Assert.Equal(contract["unexpected_deltas"]!.AsArray().Count + contract["excluded_divergences"]!.AsArray().Count, checkedCells);
        Assert.Empty(differ);
    }
}
