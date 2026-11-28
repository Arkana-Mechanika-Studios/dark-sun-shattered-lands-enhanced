using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DarkSun.Replay.Tests;

/// <summary>
/// One power observation (<c>oracle/contracts/combat/*.json</c>, schema dsun.power-observation.v1, the maintainers' notes (not published)): its calls and checkpoints, with every checkpoint's state expanded as the contract says (the first checkpoint is complete; a later one
/// replaces the fields it names and merges its indexed rows by index; the visible list is replaced whole). The expansion is verified against each
/// checkpoint's own <c>state_sha256</c>, so a decoding error cannot pass unnoticed.
/// </summary>
internal sealed class PowerCase
{
    private PowerCase(string name, JsonObject root, JsonObject types, List<JsonObject> states)
    {
        (Name, Root, Types, States) = (name, root, types, states);
    }

    public string Name { get; }

    public JsonObject Root { get; }

    /// <summary>The power types file: the field offsets of the projected character rows, descriptors and queue.</summary>
    public JsonObject Types { get; }

    /// <summary>The complete state of every checkpoint, in checkpoint order.</summary>
    public List<JsonObject> States { get; }

    public JsonArray Checkpoints => Root["checkpoints"]!.AsArray();

    public JsonArray Calls => Root["calls"]!.AsArray();

    /// <summary>The index of the first checkpoint with a boundary name.</summary>
    public int Checkpoint(string boundary) =>
        Checkpoints.Select((c, i) => (c, i)).First(x => x.c!["boundary"]!.GetValue<string>() == boundary).i;

    /// <summary>The directory of the power cases.</summary>
    public static string Directory() => Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "powers");

    /// <summary>
    /// Loads and verifies a case: its hash and the types file's against the scene index, the player's executable and the saved game against the
    /// hashes it was captured from, and every expanded state against its checkpoint hash.
    /// </summary>
    /// <returns>the case, or why it cannot be replayed on this machine</returns>
    public static (PowerCase? Case, string? Reason) Load(string file, string gameFolder, string? savePath)
    {
        var directory = Directory();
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
        if (root["schema"]!.GetValue<string>() != "dsun.power-observation.v1")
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
        return (new PowerCase(file, root, types, states), null);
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

    // the first checkpoint is complete, a later one replaces the fields it names; arrays of objects carrying "index" merge row by row (the visible list excepted)
    private static JsonObject Merge(JsonObject previous, JsonObject delta)
    {
        var next = JsonNode.Parse(previous.ToJsonString())!.AsObject();
        foreach (var (name, value) in delta)
        {
            if (value is JsonArray rows && name != "visible" && rows.Count > 0 && rows[0] is JsonObject first && first.ContainsKey("index")
                && next[name] is JsonArray existing)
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
