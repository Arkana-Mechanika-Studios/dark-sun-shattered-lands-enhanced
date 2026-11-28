using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Host.Headless;
using DarkSun.Persistence;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The crash run (a tool of the maintainers (not published), docs/verification/script-run.json): the table keeps only the faults the original has too
/// or that a state no game reaches produces, and each of the state-dependent ones is shown to depend on that state.
/// </summary>
public sealed class CrashRunTests(ITestOutputHelper output)
{
    private const string Table = "script-run.json";

    private static string? TablePath()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var path = Path.Combine(folder.FullName, "docs", "verification", Table);
            if (File.Exists(path))
            {
                return path;
            }
        }
        return null;
    }

    [Fact]
    public void TheTableHoldsOnlyTheKnownFaults()
    {
        var path = TablePath();
        Assert.NotNull(path);
        var table = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        string[] known =
        [
            "Script global calls nest deeper than 16 contexts.",
        ];
        foreach (var kind in new[] { "scripts", "fights" })
        {
            foreach (var stop in table[kind]!["stops"]!.AsArray())
            {
                var (outcome, reason) = ((string)stop!["outcome"]!, (string)stop["reason"]!);
                Assert.True(outcome == "fatal" ? known.Contains(reason) : outcome == "input exhausted" || outcome == "unsupported" && reason.StartsWith("invalid input", StringComparison.Ordinal),
                    $"{kind}: unexpected stop {outcome}: {reason}");
            }
        }
        Assert.True(table["fights"]!["fights_started"]!.GetValue<int>() > 0);
    }

    [Theory]
    [InlineData(2, 1, "ran", "")]
    [InlineData(14, 1581, "fatal", "Script global calls nest deeper than 16 contexts.")]
    // the four below ran into faults the original has too, and run on as the original does (2026-11-22): an owner write for a visible index of -1
    // is skipped, a Give to a handle past the catalog moves nothing, and an empty menu waits for an answer no item matches
    [InlineData(51, 5487, "ran", "")]
    [InlineData(62, 5749, "ran", "")]
    [InlineData(69, 1, "unsupported", "invalid input: menu answer 1 is not an item of the menu (1..0)")]
    [InlineData(72, 1, "unsupported", "invalid input: menu answer 1 is not an item of the menu (1..0)")]
    public void TheRunnerEndsTheKnownEntriesAsTheTableSays(int chunk, int entry, string outcome, string reason)
    {
        var game = GameDirectory.Locate();
        var path = TestInputs.Save("SAVE01.SAV");
        if (game is null || path is null || !File.Exists(Path.Combine(game, "DSUN.EXE")))
        {
            output.WriteLine("NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var save = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(path)));
        var row = CrashRun.RunOne(game, save, "test", chunk, entry, false, false, Path.GetTempFileName(), 0, 1);
        Assert.Equal(outcome, (string?)row["outcome"]);
        Assert.Equal(reason, (string?)row["reason"] ?? "");
    }

    [Fact]
    public void AMenuThatReturnsToItselfNeedsLaterItemsThanTheFirst()
    {
        // GPL 66:1 loops on its menu until an item other than the first ends it: the first-item run exhausts its answers, a later item does
        var game = GameDirectory.Locate();
        var path = TestInputs.Save("SAVE01.SAV");
        if (game is null || path is null || !File.Exists(Path.Combine(game, "DSUN.EXE")))
        {
            output.WriteLine("NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var save = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(path)));
        Assert.Equal("input exhausted", (string?)CrashRun.RunOne(game, save, "test", 66, 1, false, false, Path.GetTempFileName(), 0, 1)["outcome"]);
        Assert.Equal("ran", (string?)CrashRun.RunOne(game, save, "test", 66, 1, false, false, Path.GetTempFileName(), 0, 2)["outcome"]);
    }
}
