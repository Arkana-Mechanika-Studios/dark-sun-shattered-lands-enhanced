using System.Text.Json.Nodes;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// Recorded-session stage 1 (oracle/contracts/playthrough/cr12-stage1, the maintainers' notes (not published)) on the wired SDL game booted cold (<see cref="SdlColdStartRig"/>): all 35 events
/// (the eight opening returns, the title, the four members' creation, the arena-introduction returns, Start and the checkpoint save) replayed in order, each compared with the original's
/// projection after it (<see cref="ColdStartProjection"/>). Later recorded-session stages reuse <see cref="Replay"/> with their own contract folder and ratchet.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class SdlColdStartTests(ITestOutputHelper output)
{
    /// <summary>The ratchet for stage 1: events whose projection differs from the original's. None: all 35 are equal.</summary>
    private const int AllowedDifferingEvents = 0;

    /// <summary>The last event whose clock is still the manual one (replay.json clock_extension: the title's Start restarts the native timer).</summary>
    private const string LastManualClockEvent = "cr12-s1-opening-scene-10";

    private static string Stage(string stage)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "oracle", "contracts", "playthrough", stage);
            if (File.Exists(Path.Combine(path, "replay.json")))
            {
                return path;
            }
        }
        throw new DirectoryNotFoundException(stage);
    }

    private static string ScratchFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DarkSun.slnx")))
            {
                return Path.Combine(dir.FullName, "build", "tmp", "coldstart-" + Guid.NewGuid().ToString("N")[..8]);
            }
        }
        throw new DirectoryNotFoundException("rewrite");
    }

    /// <summary>Replays a cold-start stage: per event, the id and the cells that differ.</summary>
    internal static List<(int Index, string Id, List<string> Rows)> Replay(string stage, string saveFolder, Action<string>? progress = null) =>
        ReplayFolder(Stage(stage), saveFolder, progress);

    /// <summary>
    /// Replays the cold-start packet in a folder (its replay.json): a recorded-session stage or a recorded-session creation stage (oracle/contracts/sweeps/creations, whose replay names its
    /// <c>last_manual_clock_event</c> and holds the creation reads <c>cr16_reads</c> beside each projection).
    /// </summary>
    internal static List<(int Index, string Id, List<string> Rows)> ReplayFolder(string folder, string saveFolder, Action<string>? progress = null, List<ScreenWitnessReplay>? screens = null)
    {
        var replay = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "replay.json")))!;
        // contracts/<group>/<stage> or contracts/sweeps/creations/<stage>: the frontend types are contracts/frontend/types.json
        var contracts = new DirectoryInfo(folder);
        while (contracts is not null && contracts.Name != "contracts")
        {
            contracts = contracts.Parent;
        }
        var types = JsonNode.Parse(File.ReadAllText(Path.Combine(contracts!.FullName, "frontend", "types.json")))!.AsObject();
        var lastManual = (string?)replay["last_manual_clock_event"] ?? LastManualClockEvent;
        var manual = replay["manual_clock_start"]!;
        var expected = screens is null ? null : ScreenWitness.Load(folder);
        using var rig = SdlColdStartRig.Open(saveFolder, ScreenWitness.Pointer(expected));
        rig.ManualRandom = (uint)manual["random_state"]!;
        rig.ManualClock = (uint)manual["tick"]!;
        // a creation packet's screen witness: the page the session presented last after each witnessed event against the original's displayed page and DAC
        ScreenWitnessReplay? witness = null;
        if (screens is not null && expected is not null)
        {
            witness = new ScreenWitnessReplay(rig.Gui, expected);
            screens.Add(witness);
        }
        var result = new List<(int, string, List<string>)>();
        var compareClock = true;
        var events = replay["events"]!.AsArray();
        for (var i = 0; i < events.Count; i++)
        {
            var e = events[i]!["event"]!.AsObject();
            var id = (string)e["id"]!;
            rig.Run(e);
            var rows = ColdStartProjection.Compare(rig, events[i]!["expected_projection"]!.AsObject(), types, compareClock);
            witness?.After(id, null);
            progress?.Invoke($"{i} {id}: " + (rows.Count == 0 ? "equal" : string.Join("; ", rows.Take(10)) + (rows.Count > 10 ? $" (+{rows.Count - 10})" : "")));
            result.Add((i, id, rows));
            if (id == lastManual)
            {
                compareClock = false;
            }
        }
        return result;
    }

    [Fact]
    public void TheColdStageOneEventsReplayOnTheWiredSdlGame()
    {
        var folder = DarkSun.Content.GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "DSUN.EXE")))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game is not at hand");
            return;
        }
        var saves = ScratchFolder();
        try
        {
            var result = Replay("cr12-stage1", saves, output.WriteLine);
            Assert.Equal(35, result.Count);
            var differing = result.Count(r => r.Rows.Count > 0);
            var first = result.FirstOrDefault(r => r.Rows.Count > 0);
            Assert.True(differing <= AllowedDifferingEvents,
                $"{differing} of {result.Count} events differ from the original (allowed {AllowedDifferingEvents}), first: {first.Id}: {first.Rows?.FirstOrDefault()}");
        }
        finally
        {
            if (Directory.Exists(saves))
            {
                Directory.Delete(saves, true);
            }
        }
    }

    // Recorded-session stage 0 (oracle/contracts/playthrough/cr14-stage00-new-party, the recorder (not published)): the full playthrough's party created natively
    // from a cold boot (every score and the hit points stepped to their maximum with the creation screen's own arrows), Start and a menu save
    [Fact]
    public void TheNewPartyStageReplaysOnTheWiredSdlGame()
    {
        var folder = DarkSun.Content.GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "DSUN.EXE")))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game is not at hand");
            return;
        }
        var saves = ScratchFolder();
        try
        {
            var result = Replay("cr14-stage00-new-party", saves, output.WriteLine);
            Assert.Equal(312, result.Count);
            var differing = result.Count(r => r.Rows.Count > 0);
            var first = result.FirstOrDefault(r => r.Rows.Count > 0);
            Assert.True(differing <= AllowedDifferingEvents,
                $"{differing} of {result.Count} events differ from the original (allowed {AllowedDifferingEvents}), first: {first.Id}: {first.Rows?.FirstOrDefault()}");
        }
        finally
        {
            if (Directory.Exists(saves))
            {
                Directory.Delete(saves, true);
            }
        }
    }
}
