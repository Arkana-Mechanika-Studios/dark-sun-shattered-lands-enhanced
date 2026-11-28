using DarkSun.Host.Headless.Playthrough;
using Xunit;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The party's own arena bout: The recording track's 442-event original recording
/// (oracle/contracts/party_arena/party-first-bout.json: the spectator bout, the party's own fight with its approach orders and attacks,
/// victory, the phase-4 continuation and the ordinary slavepens exit into region 41) replayed by the C# playthrough host on one loaded world
/// with the party-character-experience.v1 extension, and compared after the load and after every event (<see cref="PlaythroughReplayHarness"/>).
/// Request 14 makes the party neutral in the original; the host assigns no allegiance early.
/// </summary>
[Collection("PlaythroughReplay")]
public sealed class PlaythroughArenaReplayTests(ITestOutputHelper output)
{
    private static readonly Cause[] Causes = [];

    [Fact]
    public void TheArenaBoutReplaysWithOnlyDeclaredDifferences()
    {
        var (c, reason) = PlaythroughCase.Load("party-first-bout.json", "party_arena");
        if (c is null)
        {
            output.WriteLine("NOT REPLAYABLE: " + reason);
            return;
        }
        Assert.Equal(PlaythroughRequest.FrozenLoadClock, (string?)c.Root["bootstrap_clock_extension"]);
        var counts = PlaythroughReplayHarness.Replay(c, c.Request(), c.Open(), Causes.Concat(PlaythroughReplayHarness.LoadPath).Concat(PlaythroughReplayHarness.Common),
            output, out _);
        Assert.True(counts.Undeclared.Count == 0, $"{counts.Undeclared.Count} undeclared differences, first: {string.Join("; ", counts.Undeclared.Take(20))}");
    }
}
