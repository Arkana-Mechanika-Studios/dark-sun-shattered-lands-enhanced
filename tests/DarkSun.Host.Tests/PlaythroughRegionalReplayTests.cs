using DarkSun.Host.Headless.Playthrough;
using Xunit;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The second regional playthrough: The recording track's 172-event original recording
/// (oracle/contracts/overland_playthrough/desert-sequence.json: a party teleport to region 5, the automap, an inventory trade with the friendly
/// Renegade, the walk into combat with two Mastyrials, a psionic cast and its cancel, scripted spells, the level gain at the end of the fight and an experience
/// award, a save through the selector, a one-hour rest and a load) replayed by the C# playthrough host with the regional-native-services.v1 extension and the
/// party-character-experience.v1 projection, compared after the load and after every event (<see cref="PlaythroughReplayHarness"/>). The save is written to a
/// private folder under build/tmp, never the game folder or test saves folder.
/// </summary>
[Collection("PlaythroughReplay")]
public sealed class PlaythroughRegionalReplayTests(ITestOutputHelper output)
{
    private static readonly Cause[] Causes = [];

    [Fact]
    public void TheRegionalSequenceReplaysWithOnlyDeclaredDifferences()
    {
        var (c, reason) = PlaythroughCase.Load("desert-sequence.json", "overland_playthrough");
        if (c is null)
        {
            output.WriteLine("NOT REPLAYABLE: " + reason);
            return;
        }
        Assert.Equal(PlaythroughRequest.FrozenLoadClock, (string?)c.Root["bootstrap_clock_extension"]);
        var folder = PlaythroughCase.PrivateSaveFolder("replay-regional-saves");
        try
        {
            var counts = PlaythroughReplayHarness.Replay(c, c.Request(), c.Open(folder), Causes.Concat(PlaythroughReplayHarness.LoadPath).Concat(PlaythroughReplayHarness.Common),
                output, out _);
            // the private slot the save wrote, against the file the original wrote (the receipt's hash): informational, the byte layout of a save is the persistence part's
            if (Environment.GetEnvironmentVariable("DSUN_REPLAY_KEEP_SAVE") is { Length: > 0 } keep)
            {
                File.Copy(Path.Combine(folder, "SAVE01.SAV"), keep, true);
            }
            var written = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, "SAVE01.SAV")));
            output.WriteLine($"private SAVE01.SAV sha256 {Convert.ToHexStringLower(written)}; the original's {(string?)c.Root["persistence_receipt"]!["private_save_sha256"]}");
            var original = File.ReadAllBytes((TestInputs.Save("desert-d22a474c.SAV") ?? Path.Combine(Path.GetDirectoryName(PlaythroughCase.SavePath())!, "desert-d22a474c.SAV")));
            var differences = SaveComparison.Compare(original, File.ReadAllBytes(Path.Combine(folder, "SAVE01.SAV")));
            foreach (var d in differences)
            {
                output.WriteLine($"SAVE {d.Chunk}: {d.What}");
            }
            var unexplained = SaveComparison.Unexplained(differences);
            Assert.True(unexplained.Count == 0, "the saved game differs from the original's in: " + string.Join("; ", unexplained.Select(d => d.Chunk + " " + d.What)));
            Assert.True(counts.Undeclared.Count == 0, $"{counts.Undeclared.Count} undeclared differences, first: {string.Join("; ", counts.Undeclared.Take(20))}");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
