using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.Scripting;
using DarkSun.Content.World;
using DarkSun.Host.Headless;
using DarkSun.Persistence;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The two native manual 96 Hz combat cases (oracle/contracts/combat/manual96-announcer-zero.json and -two.json, the maintainers' notes (not published)
/// "Manual 96 Hz combat boundary v2") replayed by the C# lockstep host. The case's own v2 request (arena announcer GPL2:1 with one explicit
/// acknowledgement, then eight frame events) is run through <see cref="EventLockstep.Execute"/> with the save path pointed at the test saves folder
/// (its hash checked against the request's), and the host's answer is compared with the original's, event by event:
/// <list type="bullet">
/// <item>the announcer event, which the original completed: status, the whole timing object (clock, flags, frames, the five answer counters),
/// the unused inputs, and every cell of the combat projection (the names of <see cref="CombatWorld"/>, native states expanded and hash-checked
/// as the combat cases are);</item>
/// <item>combat-frame-1, which the original did not complete (it stops in sub_8A13E at a 40-tick clock wait, a declared native limit, and its
/// state is a mid-frame snapshot): only the timing the two sides share is compared, the rest is reported NOT EQUIVALENT, never as a pass;</item>
/// <item>combat-frame-2..8, which the original skipped: nothing to compare.</item>
/// </list>
/// A cell the C# differs on is allowed only when it falls in a declared category with its cause (<see cref="LoadCauses"/>, <see cref="EventCauses"/>);
/// anything else fails the test. The declared differences are printed with their counts; they are differences, not passes.
/// </summary>
public sealed class EventLockstepV2Manual96ReplayTests(ITestOutputHelper output)
{
    /// <summary>Cells that already differ between the native initial state and the C# world right after the load (before any event):
    /// they are not the doing of the replayed events.</summary>
    private static readonly (Regex Cell, string Cause)[] LoadCauses =
    [
        // the scene opening of the load (EventLockstep.OpenSceneAfterLoad: placement, the party's tile events, the first draw's bitmap cache slots) removed the
        // former causes: the animation cache slots (30 cells), the camera, the combat scratch and the Request 14 actor count now equal the original's
        (new(@"^game_time$"), "the original's scene has run frames before the captured boundary (game time 115/122); the C# keeps the saved 99 (an excluded load difference in the lockstep comparator; the frozen-load protocol of the maintainers' notes (not published) removes it)"),
    ];

    /// <summary>Cells that differ after the announcer event and not at the load: the announcer's own doing. None are declared any more.</summary>
    private static readonly (Regex Cell, string Cause)[] EventCauses = [];

    private sealed record Replay(JsonObject Native, JsonObject Response, Dictionary<string, SortedDictionary<string, string>> Cells, List<JsonObject> States,
        List<string> Ids);

    private static (string Game, string Save)? Inputs() =>
        GameDirectory.Locate() is { } game && CombatWorld.SavePath() is { } save && File.Exists(Path.Combine(game, "RGN02.GFF")) ? (game, save) : null;

    /// <summary>Runs the case's request on the C# host; null (with the reason printed) when the case cannot be replayed on this machine.</summary>
    private Replay? Run(string name)
    {
        if (Inputs() is not var (game, save))
        {
            output.WriteLine($"{name}: NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return null;
        }
        var folder = CombatCase.ContractFolder();
        var bytes = File.ReadAllBytes(Path.Combine(folder, name + ".json"));
        var index = JsonNode.Parse(File.ReadAllBytes(Path.Combine(folder, "scheduled.json")))!["cases"]!.AsArray()
            .FirstOrDefault(c => (string)c!["file"]! == name + ".json");
        if (index is null || CombatCase.Sha(bytes) != (string)index["sha256"]!)
        {
            output.WriteLine($"{name}: NOT REPLAYABLE: the case differs from the hash in scheduled.json");
            return null;
        }
        var native = JsonNode.Parse(bytes)!.AsObject();
        var request = (JsonObject)native["request"]!.DeepClone();
        var exe = Path.Combine(game, "DSUN.EXE");
        if ((string)request["exe_sha256"]! != CombatCase.Sha(File.ReadAllBytes(exe)) || (string)request["save"]!["sha256"]! != CombatCase.Sha(File.ReadAllBytes(save)))
        {
            output.WriteLine($"{name}: NOT REPLAYABLE: the player's DSUN.EXE or the maintainers' saved game SAVE01.SAV (not published) is not the one the case was captured from");
            return null;
        }
        foreach (var (archive, hash) in request["archives"]!.AsObject())
        {
            var path = Path.Combine(game, archive);
            if (File.Exists(path) && CombatCase.Sha(File.ReadAllBytes(path)) != (string)hash!)
            {
                output.WriteLine($"{name}: NOT REPLAYABLE: the player's {archive} is not the captured archive");
                return null;
            }
        }
        request["save"]!["path"] = save;                       // the case names its capture folder; the same bytes live in test saves folder
        var bank = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(save))).Banks[0];
        GffArchive Read(string file) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, file)));
        var (gpl, region, segobj, resource) = (Read("GPLDATA.GFF"), Read("RGN02.GFF"), Read("SEGOBJEX.GFF"), Read("RESOURCE.GFF"));
        var cells = new Dictionary<string, SortedDictionary<string, string>>();
        var response = EventLockstep.Execute(EventRequest.Parse(request), "replay", bank, gpl, region, new GameResources(segobj, resource),
            new BitmapSizes(resource, segobj, gpl, region), null, (id, world, update) => cells[id] = CombatWorld.Attach(world, update!).Project(),
            game, SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(save))));

        // the native states: the initial state, then each event's state merged over the previous one, each checked against its recorded hash
        var states = new List<JsonObject> { native["initial_state"]!.AsObject() };
        var ids = new List<string> { "<loaded>" };
        Assert.Equal((string)native["initial_state_sha256"]!, CombatCase.CanonicalHash(states[0]));
        foreach (var e in native["events"]!.AsArray().Where(e => e!["state"] is not null))
        {
            var state = CombatCase.Merge(states[^1], e!["state"]!.AsObject());
            Assert.Equal((string)e["state_sha256"]!, CombatCase.CanonicalHash(state));
            states.Add(state);
            ids.Add((string)e["id"]!);
        }
        return new Replay(native, response, cells, states, ids);
    }

    private static JsonObject NativeEvent(Replay r, string id) => r.Native["events"]!.AsArray().Select(e => e!.AsObject()).First(e => (string)e["id"]! == id);

    private static JsonObject ResponseEvent(Replay r, string id) => r.Response["events"]!.AsArray().Select(e => e!.AsObject()).First(e => (string)e["id"]! == id);

    private static bool Same(JsonNode? a, JsonNode? b) => CombatCase.CanonicalHash(a ?? new JsonObject()) == CombatCase.CanonicalHash(b ?? new JsonObject());

    /// <summary>The cells of one native state that differ from the C# world's after the event: (cell, native, C#).</summary>
    private static List<(string Key, string Native, string Csharp)> Differences(Replay r, string id) =>
        [.. CombatCase.Cells(r.States[r.Ids.IndexOf(id)]).Where(p => r.Cells[id].TryGetValue(p.Key, out var v) && v != p.Value).Select(p => (p.Key, p.Value, r.Cells[id][p.Key]))];

    private List<string> Explain(string title, List<(string Key, string Native, string Csharp)> differences, (Regex Cell, string Cause)[] causes)
    {
        var unexplained = new List<string>();
        foreach (var group in differences.GroupBy(d => causes.FirstOrDefault(c => c.Cell.IsMatch(d.Key)).Cause ?? "(unexplained)"))
        {
            var sample = group.First();
            output.WriteLine($"    {title}: {group.Count()} cells: {group.Key}\n      e.g. {sample.Key} original {sample.Native}, C# {sample.Csharp}");
            if (group.Key == "(unexplained)")
            {
                unexplained.AddRange(group.Select(d => $"{d.Key} original {d.Native}, C# {d.Csharp}"));
            }
        }
        return unexplained;
    }

    [Theory]
    [InlineData("manual96-announcer-zero")]
    [InlineData("manual96-announcer-two")]
    public void TheAnnouncerEventReplaysWithOnlyDeclaredDifferences(string name)
    {
        if (Run(name) is not { } r)
        {
            return;
        }
        var native = NativeEvent(r, "announcer");
        var actual = ResponseEvent(r, "announcer");
        output.WriteLine($"{name} announcer: native {native["status"]}, C# {actual["status"]}");

        // what the original completed, the C# must equal exactly
        Assert.Equal("ran", (string)native["status"]!);
        Assert.Equal("ran", (string)actual["status"]!);
        Assert.True(Same(native["timing"], actual["timing"]), $"timing differs:\n native {native["timing"]!.ToJsonString()}\n C#     {actual["timing"]!.ToJsonString()}");
        Assert.Equal(Canonical(native["unused_inputs"]), Canonical(actual["unused_inputs"]));
        Assert.Equal(1, (int)actual["timing"]!["answers"]!["acknowledgements"]!);
        output.WriteLine($"    timing equal: ticks {actual["timing"]!["start_tick"]}->{actual["timing"]!["end_tick"]}, tick pending {actual["timing"]!["end_tick_pending"]}, "
            + $"palette due {actual["timing"]!["end_palette_due"]}, {actual["timing"]!["scheduled_frames"]} frames scheduled, answers {actual["timing"]!["answers"]!.ToJsonString()}");

        // the world: at the load, then after the event
        var native0 = CombatCase.Cells(r.States[0]);
        var atLoad = Differences(r, "<loaded>");
        var unexplained = Explain("after the load (before any event)", atLoad, LoadCauses);
        var loadKeys = atLoad.Select(d => d.Key).ToHashSet();
        var after = Differences(r, "announcer");
        var compared = CombatCase.Cells(r.States[1]).Count(p => r.Cells["announcer"].ContainsKey(p.Key));
        var persisting = after.Where(d => loadKeys.Contains(d.Key)).ToList();
        var fresh = after.Where(d => !loadKeys.Contains(d.Key)).ToList();
        unexplained.AddRange(Explain("after the announcer, already different at the load", persisting, LoadCauses));
        unexplained.AddRange(Explain("after the announcer, new differences", fresh, EventCauses));
        var notModelled = CombatCase.Cells(r.States[1]).Keys.Count(k => !r.Cells["announcer"].ContainsKey(k));
        output.WriteLine($"    {name} announcer: {compared} projected cells compared, {after.Count} differ ({persisting.Count} also at the load, {fresh.Count} new), "
            + $"{notModelled} cells the C# does not hold (formation, queued effects)");
        output.WriteLine("    PARTIAL: not equivalent (the declared differences above)");
        Assert.True(unexplained.Count == 0, "differences with no declared cause:\n  " + string.Join("\n  ", unexplained.Take(40)));
        // the changed cells the C# does not hold must be unchanged by the original (else they would hide a difference)
        var unheld = CombatCase.Cells(r.States[1]).Where(p => !r.Cells["announcer"].ContainsKey(p.Key) && native0.TryGetValue(p.Key, out var was) && was != p.Value).Select(p => p.Key).ToList();
        Assert.True(unheld.Count == 0, "the original changed cells the C# does not hold: " + string.Join(", ", unheld.Take(20)));
    }

    private static string Canonical(JsonNode? node) => CombatCase.CanonicalHash(node ?? new JsonObject());

    [Theory]
    [InlineData("manual96-announcer-zero")]
    [InlineData("manual96-announcer-two")]
    public void TheFirstCombatFrameIsNotEquivalentBecauseTheOriginalStopsAtItsClockWait(string name)
    {
        if (Run(name) is not { } r)
        {
            return;
        }
        var native = NativeEvent(r, "combat-frame-1");
        var actual = ResponseEvent(r, "combat-frame-1");
        var (nativeTiming, timing) = (native["timing"]!.AsObject(), actual["timing"]!.AsObject());

        // the declared native limit: sub_8A13E (overlay 192, exe 0x8269E) spins until the clock reaches its saved tick + 40, and the
        // accepted schedule supplies no ticks inside a frame (manual96-wait-analysis.json); the case records an unsupported frame
        Assert.Equal("unsupported", (string)native["status"]!);
        Assert.Contains("wall guard", (string)native["reason"]!, StringComparison.Ordinal);
        Assert.Equal(0, (int)nativeTiming["completed_frames"]!);
        Assert.Equal(0, (int)nativeTiming["frames"]![0]!["completed"]!);

        // the C# has no such wait (overlay 192's sub_8A13E is not ported): its frame returns. Everything else of the timing is shared
        Assert.Equal("ran", (string)actual["status"]!);
        Assert.Equal(1, (int)timing["completed_frames"]!);
        Assert.Equal(1, (int)timing["frames"]![0]!["completed"]!);
        foreach (var field in new[] { "start_tick", "end_tick", "start_tick_pending", "end_tick_pending", "start_palette_due", "end_palette_due", "scheduled_frames", "answers" })
        {
            Assert.True(Same(nativeTiming[field], timing[field]), $"timing.{field}: original {nativeTiming[field]?.ToJsonString()}, C# {timing[field]?.ToJsonString()}");
        }
        var (nativeRow, row) = (nativeTiming["frames"]![0]!.AsObject(), timing["frames"]![0]!.AsObject());
        foreach (var field in new[] { "kind", "index", "ordinal", "ticks", "before_tick", "after_tick" })
        {
            Assert.True(Same(nativeRow[field], row[field]), $"frames[0].{field}: original {nativeRow[field]?.ToJsonString()}, C# {row[field]?.ToJsonString()}");
        }
        // the original's state is a snapshot inside the frame (mode, orders, paths and the round are half written), so a cell comparison with the
        // finished C# frame is not a comparison of equals: counted, not judged
        var differing = Differences(r, "combat-frame-1");
        output.WriteLine($"{name} combat-frame-1: NOT EQUIVALENT. Native limit: the original stops inside sub_8A13E at its 40-tick clock wait (saved tick "
            + $"{timing["start_tick"]}, required +40), completed_frames 0, status unsupported; the C# frame completes (no wait). Timing apart from completed/status is equal "
            + $"(ticks {timing["start_tick"]}->{timing["end_tick"]}, tick pending {timing["start_tick_pending"]}->{timing["end_tick_pending"]}, palette due {timing["end_palette_due"]}). "
            + $"{differing.Count} projected cells differ from the mid-frame snapshot (not attributed).");
        Assert.NotEmpty(differing);
    }

    [Theory]
    [InlineData("manual96-announcer-zero")]
    [InlineData("manual96-announcer-two")]
    public void TheFramesAfterTheNativeStopAreSkippedNativelyAndNothingIsCompared(string name)
    {
        if (Run(name) is not { } r)
        {
            return;
        }
        foreach (var id in Enumerable.Range(2, 7).Select(i => $"combat-frame-{i}"))
        {
            var native = NativeEvent(r, id);
            Assert.Equal("skipped", (string)native["status"]!);
            Assert.Null(native["state"]);
            Assert.Equal("ran", (string)ResponseEvent(r, id)["status"]!);       // the C# runs them: a difference, not a pass
        }
        output.WriteLine($"{name} combat-frame-2..8: NOT REPLAYABLE: the original skipped them after its clock wait; the C# runs all seven (no state to compare)");
    }
}
