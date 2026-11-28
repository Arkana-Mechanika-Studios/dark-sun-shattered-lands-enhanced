using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DarkSun.Host.Headless.Playthrough;
using Xunit;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>A declared cause: the cells it covers (a path pattern and an optional test of the two values and the event) and why.</summary>
internal sealed record Cause(string Name, Regex Cell, Func<ReplayCell, bool>? Holds, string Why);

/// <summary>One differing cell: the event, the cell's path, the two values as JSON text (null: absent) and the original's whole state of the event.</summary>
internal sealed record ReplayCell(string Event, string Path, string? Original, string? Actual, JsonObject OriginalState);

/// <summary>What a replay did: the events run of the total, the cells compared (one count per cell and per state compared) and the differing
/// cells by declared cause (not passes: differences with a reason).</summary>
internal sealed record ReplayCounts(int EventsRun, int Events, long CellsCompared, SortedDictionary<string, int> Declared, List<string> Undeclared);

/// <summary>
/// The shared lockstep replay of the recording track's playthrough recordings: the C# playthrough host runs a replay request on one
/// loaded world, and the state after the load and after every event is compared with the original's expanded typed state (each expansion
/// checked against its state_sha256). Every event must run; the random state, the combat mode, the wait sites and the unused inputs must
/// equal the original's at every event; every other differing cell must fall in a declared <see cref="Cause"/>. Owned by the replay part.
/// </summary>
internal static class PlaythroughReplayHarness
{
    private static long Number(string? value) => long.TryParse(value, out var n) ? n : long.MinValue;

    /// <summary>Causes that hold for every recording: the C# has no DOS memory, no script arena and no allocator residue.</summary>
    public static readonly Cause[] Common =
    [
        new("far pointers", new(@"(^|\.)pointer\.(linear|segment|offset)$|^inventory\.(pointers\.[a-z_]+|cell_map_pointer)\.(linear|segment|offset)$"), null,
            "DOS far pointers (heap and data addresses): the C# has no DOS memory; presence is compared, the addresses are not reproducible"),
        new("heap residue", new(@"^inventory\.cell_map\[([0-3]|3[0-5])\]$"), null,
            "cells 0..3 and 30..35 of the 96-byte cell map are never written: the original shows its allocator's residue, the C# zeros"),
        new("arena: chunk offset", new(@"^vm\.chunk_offset$"), null,
            "VM:0193 is the active chunk's offset in the original's 16-chunk script arena; the C# reads chunks from the library and has no arena (ScriptMachine DIVERGENCE)"),
        new("stack residue", new(@"^paths\[\d+\]\.steps\[(\d+)\]$"), AfterRouteEnd,
            "bytes after a route's end marker: the original copies its whole 16-byte stack work buffer, residue included; the C# writes zeros"),
        new("stack residue (dropped route tail)", new(@"^paths\[\d+\]\.tail\[[23]\]$"), DroppedRouteResidue,
            "the start word a dropped route leaves in its record's tail (the route was cancelled by a region exit, direction -1): the original copies its whole 28-byte stack "
            + "work buffer, so the word beyond the data holds stack residue (step 7: 0xDB6F; arena exit: 0x0134, with the same residue in the steps after the end marker); "
            + "the C# writes zeros"),
        new("timed event payload residue", new(@"^timed_queues\[\d+\]\.records\[\d+\]\.payload_words\[[1-5]\]$"), ExpiryPayloadResidue,
            "DIVERGENCE (original undefined behaviour): an expiry event (kind 7) carries three meaningful payload bytes (owner word, serial byte); the other nine of its twelve are the "
            + "caller's uninitialised stack (regional case: 19200, 2, 69, 65535, 162 beside owner 2 and kind 69) where the C# holds zeros"),
        new("visible list: residue past the end", new(@"^visible\[\d+\]\.(x|y|z|actor)$"), BeyondVisibleEnd,
            "CAPTURE LIMITATION (asked the recording track): the record that ends the visible list (no in-use flag) is stale memory the game never reads; the original shows a copy of the "
            + "list's last record (x 212, y 800, z 64) where the C# shows zeros after the list grew over it again (arena event 123). The projection stops at that record, so the "
            + "original's earlier history of the slot is not in the evidence"),
    ];

    // a kind 7 timed event whose C# payload word is zero (the three meaningful bytes live in word 0 and the low byte of word 1)
    private static bool ExpiryPayloadResidue(ReplayCell c)
    {
        var match = Regex.Match(c.Path, @"^timed_queues\[(\d+)\]\.records\[(\d+)\]\.payload_words\[(\d)\]$");
        // the original may hold fewer records than the C# (a cell of a record the original lacks is no residue)
        var records = c.OriginalState["timed_queues"]![int.Parse(match.Groups[1].Value)]!["records"]!.AsArray();
        var at = int.Parse(match.Groups[2].Value);
        return at < records.Count && (int)records[at]!["kind"]! == 7 && c.Actual == "0";
    }

    // the original's route record is a dropped one (direction -1) and the C# word is zero
    private static bool DroppedRouteResidue(ReplayCell c)
    {
        var match = Regex.Match(c.Path, @"^paths\[(\d+)\]");
        var path = c.OriginalState["paths"]![int.Parse(match.Groups[1].Value)]!;
        return (int)path["direction"]! == -1 && c.Actual == "0";
    }

    // the terminating record of the original's projected visible list holds a nonzero residue where the C# holds zeros
    private static bool BeyondVisibleEnd(ReplayCell c)
    {
        var match = Regex.Match(c.Path, @"^visible\[(\d+)\]");
        var list = c.OriginalState["visible"]!.AsArray();
        var index = int.Parse(match.Groups[1].Value);
        return index == list.Count - 1 && ((int)list[index]!["flags"]! & 8) == 0 && c.Actual == "0";
    }

    /// <summary>The load path's causes (owned by the load part, work/rewrite-load): the headless load is not the original's scene entry.</summary>
    public static readonly Cause[] LoadPath =
    [
        new("original process history: boot script", new(@"^vm\.(active_chunk|active_type|chunk_id|chunk_type|context_depth|in_script|ip_slot|ip_ring\[1\]|last_opcode|storage_dirty)$"),
            c => c.Event is "<load>",
            "CAPTURE LIMITATION: the interpreter registers of the original's process still hold the last script it ran before the numbered save was loaded (the boot-time MAS 99: "
            + "chunk, depth, last opcode, instruction ring); they belong to the process's history, not to the saved game, and the C# machine starts cold"),
    ];

    // the step index lies after the original's first end marker (8 or -1)
    private static bool AfterRouteEnd(ReplayCell c)
    {
        var match = Regex.Match(c.Path, @"^paths\[(\d+)\]\.steps\[(\d+)\]$");
        var steps = c.OriginalState["paths"]![int.Parse(match.Groups[1].Value)]!["steps"]!.AsArray().Select(s => (int)s!).ToList();
        var end = steps.FindIndex(s => s is 8 or -1);
        return end >= 0 && int.Parse(match.Groups[2].Value) > end;
    }

    /// <summary>The 23 game-time units the original's scene ran before the (unfrozen) capture boundary (122 against the save's 99).</summary>
    public const int GameTimeOffset = 122 - 99;

    public static bool IsGameTimeAhead(ReplayCell c) => Number(c.Original) - Number(c.Actual) == GameTimeOffset;

    /// <summary>Replays a request on the case's session; asserts everything the contract requires; returns the counts for the test to report.</summary>
    /// <param name="response">the host's response, for tests that check more of it</param>
    public static ReplayCounts Replay(PlaythroughCase c, PlaythroughRequest request, PlaythroughSession session, IEnumerable<Cause> causes, ITestOutputHelper output,
        out JsonObject response, Action<string, JsonObject, JsonObject>? check = null)
    {
        var cause = causes.ToArray();
        var failFast = Environment.GetEnvironmentVariable("DSUN_REPLAY_FAILFAST") == "1";
        response = PlaythroughLockstep.Execute(request, "", session);
        // DSUN_REPLAY_DUMP=<path under build/tmp>: keeps the host's response for a side-by-side reading with the original (a diagnostic, not a test input)
        if (Environment.GetEnvironmentVariable("DSUN_REPLAY_DUMP") is { Length: > 0 } dump)
        {
            File.WriteAllText(dump, response.ToJsonString());
        }
        var originalEvents = c.Root["events"]!.AsArray();
        var actualEvents = response["events"]!.AsArray();
        Assert.Equal(originalEvents.Count, actualEvents.Count);
        Assert.Empty(response["unmodelled"]!.AsArray());
        if (c.Root["bootstrap_clock_extension"] is { } bootstrap)
        {
            Assert.Equal((string?)bootstrap, (string?)response["bootstrap_clock_extension"]);
        }
        if (c.Root["projection_extensions"] is { } extensions)
        {
            Assert.True(JsonNode.DeepEquals(extensions, response["projection_extensions"]), "the projection extensions are not acknowledged");
        }

        var original = c.Initial.DeepClone().AsObject();
        var actual = response["initial"]!.DeepClone().AsObject();
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var undeclared = new List<string>();
        long compared = 0;
        compared += Compare("<load>", original, actual, cause, counts, undeclared);
        var ran = 0;
        for (var i = 0; i < originalEvents.Count; i++)
        {
            var o = originalEvents[i]!.AsObject();
            var a = actualEvents[i]!.AsObject();
            var id = (string)o["event"]!["id"]!;
            Assert.Equal(id, (string?)a["id"]);
            Assert.True((string?)a["status"] == "ran", $"{id} (event {i}): {a["status"]} {a["reason"]}");
            ran++;
            original = Expand(original, o["state"]!.AsObject());
            Assert.Equal((string)o["state_sha256"]!, Hash(original));
            actual = Expand(actual, a["state"]!.AsObject());
            var before = undeclared.Count;
            var cells = Compare(id, original, actual, cause, counts, undeclared);
            var here = undeclared.Skip(before).Take(40).ToList();
            var detail = here.Count == 0 ? "" : " undeclared at this event: " + string.Join(" | ", here);
            // DSUN_REPLAY_FAILFAST=1: stop at the first event with an undeclared difference (a diagnostic run; the default reports every one at the end)
            Assert.True(!failFast || here.Count == 0, $"{id} (event {i}): undeclared:{detail}");
            Assert.True(JsonNode.DeepEquals(original["random_state"], actual["random_state"]),
                $"{id} (event {i}): random state differs: original {original["random_state"]}, C# {actual["random_state"]}{detail}");
            Assert.True(JsonNode.DeepEquals(original["mode"], actual["mode"]), $"{id} (event {i}): combat mode differs: original {original["mode"]}, C# {actual["mode"]}{detail}");
            Assert.True(JsonNode.DeepEquals(o["unused_inputs"], a["unused_inputs"]), $"{id}: unused inputs differ: original {o["unused_inputs"]}, C# {a["unused_inputs"]}{detail}");
            Assert.True(Sites(o["waits"]!) == Sites(a["waits"]!), $"{id} (event {i}): the wait sites differ: original {Sites(o["waits"]!)}, C# {Sites(a["waits"]!)}{detail}");
            check?.Invoke(id, o, a);
            compared += cells;
        }
        output.WriteLine($"events run {ran} of {originalEvents.Count}; cells compared {compared}; differing cells {counts.Values.Sum() + undeclared.Count} "
            + $"({counts.Values.Sum()} declared, {undeclared.Count} undeclared)");
        foreach (var (name, count) in counts)
        {
            output.WriteLine($"declared, {count} cells: {name}");
        }
        return new ReplayCounts(ran, originalEvents.Count, compared, counts, undeclared);
    }

    public static string Sites(JsonNode waits) => string.Join(",", waits.AsArray().Select(w => (string)w!["site"]!));

    internal static long Compare(string id, JsonObject original, JsonObject actual, Cause[] causes, SortedDictionary<string, int> counts, List<string> undeclared)
    {
        var want = new Dictionary<string, string?>(StringComparer.Ordinal);
        var have = new Dictionary<string, string?>(StringComparer.Ordinal);
        Flatten(original, "", want);
        Flatten(actual, "", have);
        foreach (var path in want.Keys.Union(have.Keys))
        {
            want.TryGetValue(path, out var o);
            have.TryGetValue(path, out var a);
            if (o == a && want.ContainsKey(path) == have.ContainsKey(path))
            {
                continue;
            }
            var cell = new ReplayCell(id, path, o, a, original);
            var cause = causes.FirstOrDefault(k => k.Cell.IsMatch(path) && (k.Holds is null || k.Holds(cell)));
            if (cause is null)
            {
                undeclared.Add($"{id} {path}: original {o ?? "absent"}, C# {a ?? "absent"}");
            }
            else
            {
                var key = $"{cause.Name}: {cause.Why}";
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
        }
        return want.Keys.Union(have.Keys).Count();
    }

    // scalar cells by path; the map flag lists as their tiles ("map_flags.64 tile 2989"), so that one tile does not shift the rest
    private static void Flatten(JsonNode? node, string path, Dictionary<string, string?> cells)
    {
        switch (node)
        {
            case JsonObject o when path == "map_flags":
                foreach (var (mask, tiles) in o)
                {
                    foreach (var tile in tiles!.AsArray())
                    {
                        cells[$"map_flags.{mask} tile {tile}"] = "1";
                    }
                }
                break;
            case JsonObject o:
                foreach (var (key, value) in o)
                {
                    Flatten(value, path.Length == 0 ? key : path + "." + key, cells);
                }
                break;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++)
                {
                    Flatten(a[i], $"{path}[{i}]", cells);
                }
                cells[path + ".length"] = a.Count.ToString(CultureInfo.InvariantCulture);
                break;
            default:
                cells[path] = node?.ToJsonString();
                break;
        }
    }

    // orig: the recorder (not published) expand: the record lists merge their rows by index, every other field is replaced
    private static readonly HashSet<string> RecordLists = ["actors", "orders", "paths", "catalog", "combat", "turns", "effects", "queued_effects"];

    public static JsonObject Expand(JsonObject previous, JsonObject delta)
    {
        var next = previous.DeepClone().AsObject();
        foreach (var (name, value) in delta)
        {
            if (RecordLists.Contains(name) && value is JsonArray rows)
            {
                var list = next[name]!.AsArray();
                foreach (var row in rows)
                {
                    var target = list[(int)row!["index"]!]!.AsObject();
                    foreach (var (field, cell) in row.AsObject())
                    {
                        target[field] = cell?.DeepClone();
                    }
                }
            }
            else
            {
                next[name] = value?.DeepClone();
            }
        }
        return next;
    }

    // orig: the recorder (not published) state_digest: json.dumps(sort_keys=True, separators=(',', ':')) hashed
    public static string Hash(JsonNode state)
    {
        var text = new StringBuilder();
        Canonical(state, text);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static void Canonical(JsonNode? node, StringBuilder text)
    {
        switch (node)
        {
            case JsonObject o:
                text.Append('{');
                var first = true;
                foreach (var key in o.Select(p => p.Key).Order(StringComparer.Ordinal))
                {
                    text.Append(first ? "" : ",").Append(JsonSerializer.Serialize(key)).Append(':');
                    Canonical(o[key], text);
                    first = false;
                }
                text.Append('}');
                break;
            case JsonArray a:
                text.Append('[');
                for (var i = 0; i < a.Count; i++)
                {
                    text.Append(i == 0 ? "" : ",");
                    Canonical(a[i], text);
                }
                text.Append(']');
                break;
            default:
                text.Append(node is null ? "null" : node.ToJsonString());
                break;
        }
    }
}
