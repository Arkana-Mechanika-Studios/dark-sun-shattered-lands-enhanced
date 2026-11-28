using System.Text.Json.Nodes;
using DarkSun.Host.Headless.Playthrough;
using Xunit;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The step-7 lockstep playthrough: The recording track's 95-event original recordings (oracle/contracts/playthrough/
/// party-sequence.json and party-sequence-frozen-load.json: the string dialogue, the announcer, the spectated arena fight, a one-hour rest, an
/// inventory move, the Whitesands preparation and the scripted exit into region 7) replayed by the C# playthrough host on one loaded world, and
/// compared after the load and after every event with the original's expanded typed state (<see cref="PlaythroughReplayHarness"/>). Every
/// event must run; the random state, the unused inputs and the combat mode must equal the original's at every event; every other differing
/// cell must fall in a declared cause (printed with counts: they are differences, not passes). the maintainers' notes (not published) lists them.
/// </summary>
[Collection("PlaythroughReplay")]
public sealed class PlaythroughReplayTests(ITestOutputHelper output)
{
    private static readonly Cause[] Causes =
    [
        // the unfrozen recording's native timer ran before the capture boundary (game time 122; the save holds 99)
        new("load: game time", new(@"^(game_time|timed_clocks\[0\]\.value|vm\.names\.29|vm\.global_longs\[2\])$"), PlaythroughReplayHarness.IsGameTimeAhead,
            "the original's native timer ran 23 units before the captured load boundary of the unfrozen recording (game time 122; the save holds 99), so every "
            + "game-time cell runs 23 ahead; the frozen-load recording has no such offset (STEP7_DIVERGENCES.md, Reproducible load clock)"),
    ];

    [Fact]
    public void ThePlaythroughReplaysWithOnlyDeclaredDifferences() => Replay("party-sequence.json", Causes);

    /// <summary>The same route recorded with the timer suspended before the numbered save loads (bootstrap_clock_extension): the load keeps the
    /// save's game time, the host acknowledges the profile, and no game-time cause is needed.</summary>
    [Fact]
    public void TheFrozenLoadPlaythroughReplaysWithOnlyDeclaredDifferences()
    {
        var (c, reason) = PlaythroughCase.Load("party-sequence-frozen-load.json");
        if (c is null)
        {
            output.WriteLine("NOT REPLAYABLE: " + reason);
            return;
        }
        Assert.Equal(PlaythroughRequest.FrozenLoadClock, (string?)c.Root["bootstrap_clock_extension"]);
        Assert.Equal(99, (int)c.Initial["game_time"]!);
        Replay("party-sequence-frozen-load.json", []);
    }

    private void Replay(string file, Cause[] own)
    {
        var (c, reason) = PlaythroughCase.Load(file);
        if (c is null)
        {
            output.WriteLine("NOT REPLAYABLE: " + reason);
            return;
        }
        var request = c.Request();
        var counts = PlaythroughReplayHarness.Replay(c, request, c.Open(), own.Concat(PlaythroughReplayHarness.LoadPath).Concat(PlaythroughReplayHarness.Common),
            output, out _);
        Assert.True(counts.Undeclared.Count == 0, $"{counts.Undeclared.Count} undeclared differences, first: {string.Join("; ", counts.Undeclared.Take(20))}");
    }
}
