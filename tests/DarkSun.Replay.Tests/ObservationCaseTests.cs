using System.Text.Json.Nodes;
using DarkSun.Content;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Every travel and front-end case listed as complete in its scene index loads, binds to the player's files and the lockstep party save, and expands
/// every checkpoint to its recorded state hash (the shared reader <see cref="Step6Case"/>).
/// </summary>
public sealed class ObservationCaseTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("travel", "dsun.travel-observation.v1")]
    [InlineData("frontend", "dsun.frontend-observation.v1")]
    public void Complete_cases_expand_to_their_hashes(string contracts, string schema)
    {
        var folder = GameDirectory.Locate();
        var save = Save();
        if (folder is null || save is null)
        {
            output.WriteLine($"{contracts}: NOT REPLAYABLE, the player's game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var scenes = JsonNode.Parse(File.ReadAllText(Path.Combine(Step6Case.Directory(contracts), "scenes.json")))!;
        var complete = scenes["cases"]!.AsArray().Where(c => c!["status"]?.GetValue<string>() == "complete").ToList();
        Assert.NotEmpty(complete);
        foreach (var entry in complete)
        {
            var file = entry!["file"]!.GetValue<string>();
            var (c, reason) = Step6Case.Load(file, folder, save, contracts, schema);
            Assert.True(c is not null, $"{file}: {reason}");
            Assert.Equal(c!.Checkpoints.Count, c.States.Count);
            output.WriteLine($"{file}: {c.States.Count} checkpoints, {c.Calls.Count} calls");
        }
    }

    private static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }
}
