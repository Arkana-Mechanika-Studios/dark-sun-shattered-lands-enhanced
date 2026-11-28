using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DarkSun.Replay.Tests;

/// <summary>
/// One step-6 observation (<c>oracle/contracts/step6/*.json</c>, schema dsun.step6-observation.v1, the maintainers' notes (not published)): the rest, trap,
/// inventory, character-sheet and item-use cases; also the travel and front-end observations, which share
/// the format (<see cref="Travel"/>, <see cref="Frontend"/>). Its calls and checkpoints, with every checkpoint's state expanded as the contract says (the first checkpoint
/// is complete; a later one replaces the fields it names and merges its indexed rows by index; the visible list is replaced whole). The expansion is verified
/// against each checkpoint's own <c>state_sha256</c>, so a decoding error cannot pass unnoticed. The one reader of the step-6 parts (owned by "srest").
/// </summary>
internal sealed class Step6Case
{
    private Step6Case(string name, JsonObject root, JsonObject types, List<JsonObject> states)
    {
        (Name, Root, Types, States) = (name, root, types, states);
    }

    public string Name { get; }

    public JsonObject Root { get; }

    /// <summary>The step-6 types file: the field offsets of the projected items, characters, templates, graphs, globals and timed queues.</summary>
    public JsonObject Types { get; }

    /// <summary>The complete state of every checkpoint, in checkpoint order.</summary>
    public List<JsonObject> States { get; }

    public JsonArray Checkpoints => Root["checkpoints"]!.AsArray();

    public JsonArray Calls => Root["calls"]!.AsArray();

    /// <summary>The index of the first checkpoint with a boundary name.</summary>
    public int Checkpoint(string boundary) =>
        Checkpoints.Select((c, i) => (c, i)).First(x => x.c!["boundary"]!.GetValue<string>() == boundary).i;

    /// <summary>The directory of a set of cases (step6, travel, frontend).</summary>
    public static string Directory(string contracts = "step6") => Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", contracts);

    /// <summary>Loads a travel case (oracle/contracts/travel, schema dsun.travel-observation.v1).</summary>
    public static (Step6Case? Case, string? Reason) Travel(string file, string gameFolder, string? savePath) =>
        Load(file, gameFolder, savePath, "travel", "dsun.travel-observation.v1");

    /// <summary>Loads a front-end case (oracle/contracts/frontend, schema dsun.frontend-observation.v1).</summary>
    public static (Step6Case? Case, string? Reason) Frontend(string file, string gameFolder, string? savePath) =>
        Load(file, gameFolder, savePath, "frontend", "dsun.frontend-observation.v1");

    /// <summary>
    /// Loads and verifies a case: its hash and the types file's against the scene index, the player's executable and the saved game against the
    /// hashes it was captured from, and every expanded state against its checkpoint hash.
    /// </summary>
    /// <returns>the case, or why it cannot be replayed on this machine</returns>
    public static (Step6Case? Case, string? Reason) Load(string file, string gameFolder, string? savePath, string contracts = "step6",
        string schema = "dsun.step6-observation.v1")
    {
        var directory = Directory(contracts);
        var path = Path.Combine(directory, file);
        if (!File.Exists(path))
        {
            return (null, $"{file} is not in the repository");
        }
        var scenes = JsonNode.Parse(File.ReadAllText(Path.Combine(directory, "scenes.json")))!;
        var entry = scenes["cases"]!.AsArray().FirstOrDefault(c => c!["file"]!.GetValue<string>() == file);
        if (entry is null || CaseFiles.Hash(path) != entry["sha256"]!.GetValue<string>())
        {
            return (null, $"{file} differs from the scene index's hash");
        }
        if (CaseFiles.Hash(Path.Combine(directory, "types.json")) != scenes["types"]!["sha256"]!.GetValue<string>())
        {
            return (null, "types.json differs from the scene index's hash");
        }
        var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        if (root["schema"]!.GetValue<string>() != schema)
        {
            return (null, $"unknown schema {root["schema"]}");
        }
        var exe = Path.Combine(gameFolder, "DSUN.EXE");
        if (!File.Exists(exe) || CaseFiles.Hash(exe) != root["exe_sha256"]!.GetValue<string>())
        {
            return (null, "the player's DSUN.EXE is not the captured executable");
        }
        foreach (var archive in new[] { "GPLDATA.GFF", "RESOURCE.GFF", "RGN02.GFF", "SEGOBJEX.GFF" })
        {
            var expected = root["archives"]!.AsObject().TryGetPropertyValue(archive, out var hash) ? hash!.GetValue<string>() : null;
            var local = Path.Combine(gameFolder, archive);
            if (expected is not null && (!File.Exists(local) || CaseFiles.Hash(local) != expected))
            {
                return (null, $"the player's {archive} is not the captured archive");
            }
        }
        if (savePath is null || CaseFiles.Hash(savePath) != root["save_sha256"]!.GetValue<string>())
        {
            return (null, "the maintainers' saved game SAVE01.SAV (not published) is not the captured saved game");
        }
        var states = Expand(root["checkpoints"]!.AsArray());
        var types = JsonNode.Parse(File.ReadAllText(Path.Combine(directory, "types.json")))!.AsObject();
        return (new Step6Case(file, root, types, states), null);
    }

    private static List<JsonObject> Expand(JsonArray checkpoints)
    {
        var states = new List<JsonObject>();
        JsonObject current = [];
        foreach (var checkpoint in checkpoints)
        {
            var delta = checkpoint!["state"]!.AsObject();
            current = Merge(current, delta);
            var expected = checkpoint["state_sha256"]!.GetValue<string>();
            if (Hash(current) != expected)
            {
                throw new InvalidDataException($"checkpoint {checkpoint["index"]}: the expanded state does not hash to the checkpoint's state_sha256");
            }
            states.Add(current);
        }
        return states;
    }

    // orig: the recorder (not published) RECORD_LISTS, the lists whose rows a later checkpoint merges by index (combat.expand)
    private static readonly HashSet<string> RecordLists = ["actors", "orders", "paths", "catalog", "combat", "turns", "effects", "queued_effects"];

    // the first checkpoint is complete, a later one replaces the fields it names; the record lists merge row by row (combat.expand)
    private static JsonObject Merge(JsonObject previous, JsonObject delta)
    {
        var next = JsonNode.Parse(previous.ToJsonString())!.AsObject();
        foreach (var (name, value) in delta)
        {
            if (value is JsonArray rows && RecordLists.Contains(name) && next[name] is JsonArray existing)
            {
                var byIndex = existing.ToDictionary(r => r!["index"]!.GetValue<int>(), r => JsonNode.Parse(r!.ToJsonString())!.AsObject());
                foreach (var row in rows)
                {
                    var index = row!["index"]!.GetValue<int>();
                    if (!byIndex.TryGetValue(index, out var merged))
                    {
                        byIndex[index] = merged = [];
                    }
                    foreach (var (field, cell) in row.AsObject())
                    {
                        merged[field] = JsonNode.Parse(cell?.ToJsonString() ?? "null");
                    }
                }
                next[name] = new JsonArray([.. byIndex.OrderBy(p => p.Key).Select(p => (JsonNode)p.Value)]);
            }
            else
            {
                next[name] = JsonNode.Parse(value?.ToJsonString() ?? "null");
            }
        }
        return next;
    }

    /// <summary>The SHA-256 of the state's canonical JSON (sorted keys, no whitespace), as the contract defines it.</summary>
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
            case null:
                text.Append("null");
                break;
            default:
                text.Append(node.ToJsonString());
                break;
        }
    }
}
