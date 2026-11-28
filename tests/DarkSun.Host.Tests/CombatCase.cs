using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DarkSun.Content;

namespace DarkSun.Host.Tests;

/// <summary>
/// One combat observation of oracle/contracts/combat (the maintainers' notes (not published), schema dsun.combat-observation.v1), bound by hash
/// to the scene index, the types file, the player's executable and archives before anything is replayed. The checkpoints are expanded
/// the way the file says (first one full; later indexed rows merge by index, the visible list and every other field replace), and each
/// expanded state is checked against the state hash the file records, so a wrong expansion cannot go unnoticed.
/// </summary>
internal sealed class CombatCase
{
    /// <summary>The row lists whose rows merge by index when a state is expanded.</summary>
    private static readonly string[] MergedLists = ["catalog", "actors", "orders", "paths", "combat", "turns", "effects", "queued_effects"];

    private readonly JsonObject _root;

    private CombatCase(string name, JsonObject root, List<JsonObject> states)
    {
        (Name, _root, States) = (name, root, states);
    }

    public string Name { get; }

    /// <summary>The checkpoint states, each fully expanded.</summary>
    public List<JsonObject> States { get; }

    public JsonArray Calls => _root["calls"]!.AsArray();

    public JsonArray Checkpoints => _root["checkpoints"]!.AsArray();

    public JsonArray Preparations => _root["controlled_preparations"]!.AsArray();

    public string Status => (string)_root["status"]!;

    public static string ContractFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "oracle", "contracts", "combat");
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(dir.FullName, "DarkSun.slnx")))
            {
                return candidate;
            }
        }
        throw new DirectoryNotFoundException("The rewrite folder (DarkSun.slnx) was not found above the test binaries.");
    }

    /// <summary>Loads a case and verifies its bindings; throws <see cref="CaseBindingException"/> with the reason when one fails.</summary>
    public static CombatCase Load(string name, string gameFolder)
    {
        var folder = ContractFolder();
        var bytes = File.ReadAllBytes(Path.Combine(folder, name + ".json"));
        var scenes = JsonNode.Parse(File.ReadAllBytes(Path.Combine(folder, "scenes.json")))!.AsObject();
        var typesBytes = File.ReadAllBytes(Path.Combine(folder, "types.json"));
        if (Sha(typesBytes) != (string)scenes["types"]!["sha256"]!)
        {
            throw new CaseBindingException("types.json differs from the scene index's hash");
        }
        var entry = scenes["cases"]!.AsArray().FirstOrDefault(c => (string)c!["file"]! == name + ".json")
            ?? throw new CaseBindingException($"{name}.json is not in the scene index");
        if (Sha(bytes) != (string)entry["sha256"]!)
        {
            throw new CaseBindingException($"{name}.json differs from the scene index's hash");
        }
        var root = JsonNode.Parse(bytes)!.AsObject();
        var types = JsonNode.Parse(typesBytes)!.AsObject();
        var exe = Path.Combine(gameFolder, "DSUN.EXE");
        if ((string)root["exe_sha256"]! != (string)types["exe_sha256"]! || (File.Exists(exe) && Sha(File.ReadAllBytes(exe)) != (string)root["exe_sha256"]!))
        {
            throw new CaseBindingException("the player's DSUN.EXE is not the executable the case was captured from");
        }
        foreach (var (archive, hash) in root["archives"]!.AsObject())
        {
            var path = Path.Combine(gameFolder, archive);
            if (File.Exists(path) && Sha(File.ReadAllBytes(path)) != (string)hash!)
            {
                throw new CaseBindingException($"the player's {archive} is not the captured archive");
            }
        }
        var states = new List<JsonObject>();
        foreach (var checkpoint in root["checkpoints"]!.AsArray())
        {
            var delta = checkpoint!["state"]!.AsObject();
            var state = states.Count == 0 ? (JsonObject)delta.DeepClone() : Merge(states[^1], delta);
            if (CanonicalHash(state) != (string)checkpoint["state_sha256"]!)
            {
                throw new CaseBindingException($"checkpoint {checkpoint["index"]} does not expand to its recorded state hash");
            }
            states.Add(state);
        }
        var result = new CombatCase(name, root, states);
        foreach (var prep in result.Preparations)
        {
            foreach (var side in new[] { "before", "after" })
            {
                if (prep![side + "_state_sha256"] is { } hash && result.ControlState(prep.AsObject(), side, null) is { } state
                    && CanonicalHash(state) != (string)hash!)
                {
                    throw new CaseBindingException($"a controlled preparation's {side} state does not expand to its recorded hash");
                }
            }
        }
        return result;
    }

    /// <summary>
    /// The state of a controlled preparation before or after its call: inline, or a delta against its base checkpoint. A preparation
    /// that records no before-state is entered from <paramref name="entry"/>, the checkpoint taken at its call.
    /// </summary>
    public JsonObject? ControlState(JsonObject prep, string side, int? entry)
    {
        if (prep[side + "_state"] is JsonObject inline)
        {
            return inline;
        }
        if (prep[side + "_state_delta"] is JsonObject delta)
        {
            return Merge(States[(int)prep[side + "_state_base_checkpoint"]!], delta);
        }
        return side == "before" && entry is { } index ? States[index] : null;
    }

    public static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>The hash the case files record: SHA-256 of the UTF-8 JSON with sorted keys, no whitespace.</summary>
    public static string CanonicalHash(JsonNode state)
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
                foreach (var (key, value) in o.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    text.Append(first ? "" : ",").Append(JsonSerializer.Serialize(key)).Append(':');
                    Canonical(value, text);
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

    /// <summary>A state with a delta applied: row lists merge their rows by index, every other field (and the visible list) is replaced.</summary>
    public static JsonObject Merge(JsonObject baseState, JsonObject delta)
    {
        var state = (JsonObject)baseState.DeepClone();
        foreach (var (key, value) in delta)
        {
            if (MergedLists.Contains(key) && value is JsonArray rows && state[key] is JsonArray existing)
            {
                var byIndex = existing.ToDictionary(r => (int)r!["index"]!, r => r!.AsObject());
                foreach (var row in rows)
                {
                    var index = (int)row!["index"]!;
                    if (!byIndex.TryGetValue(index, out var target))
                    {
                        byIndex[index] = (JsonObject)row.DeepClone();
                        continue;
                    }
                    foreach (var (field, cell) in row.AsObject())
                    {
                        target[field] = cell?.DeepClone();
                    }
                }
                state[key] = new JsonArray([.. byIndex.OrderBy(p => p.Key).Select(p => (JsonNode?)p.Value.DeepClone())]);
            }
            else
            {
                state[key] = value?.DeepClone();
            }
        }
        return state;
    }

    /// <summary>The state as cells: a row list becomes <c>list[index].field</c>, a scalar or a vector is one cell, each as compact JSON text.</summary>
    public static SortedDictionary<string, string> Cells(JsonObject state)
    {
        var cells = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in state)
        {
            if (value is JsonArray rows && rows.Count > 0 && rows[0] is JsonObject first && first.ContainsKey("index"))
            {
                foreach (var row in rows)
                {
                    var index = (int)row!["index"]!;
                    foreach (var (field, cell) in row.AsObject().Where(p => p.Key != "index"))
                    {
                        cells[$"{key}[{index}].{field}"] = cell?.ToJsonString() ?? "null";
                    }
                }
            }
            else
            {
                cells[key] = value?.ToJsonString() ?? "null";
            }
        }
        return cells;
    }
}

/// <summary>A case file that cannot be replayed on this machine, with the reason (a binding hash differs).</summary>
internal sealed class CaseBindingException(string reason) : Exception(reason);
