using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DarkSun.Replay.Tests;

/// <summary>The flat cells of a projected state: "name", "name/i", "list/index/field", "list/index/field/j" to the cell's value.</summary>
internal sealed class Cells : Dictionary<string, long>
{
    public Cells()
    {
    }

    public Cells(Cells other) : base(other)
    {
    }
}

/// <summary>
/// One combat observation (oracle/contracts/combat, schema dsun.combat-observation.v1, the maintainers' notes (not published)), bound by hash to
/// the scene index and the type file before anything is replayed: the first checkpoint is the complete typed state; every later one
/// is a delta (scalars replace, the indexed record rows named in <see cref="RecordLists"/> merge by index), expanded here and checked
/// against the canonical state digest each checkpoint carries, so an expansion that differs from the original's is never replayed.
/// </summary>
internal sealed class CombatCase
{
    /// <summary>The record lists whose rows merge by index (oracle/combat.py RECORD_LISTS); every other field is replaced.</summary>
    public static readonly string[] RecordLists = ["actors", "orders", "paths", "catalog", "combat", "turns", "effects", "queued_effects"];

    private readonly JsonDocument _document;

    private CombatCase(string name, JsonDocument document, List<Cells> states, List<string> problems)
    {
        (Name, _document, States, Problems) = (name, document, states, problems);
    }

    public string Name { get; }

    /// <summary>The expanded state at each checkpoint, flattened.</summary>
    public List<Cells> States { get; }

    /// <summary>Why the case file cannot be replayed on this machine (empty when every binding holds).</summary>
    public List<string> Problems { get; }

    public JsonElement Root => _document.RootElement;

    public JsonElement Checkpoint(int index) => Root.GetProperty("checkpoints")[index];

    public string Boundary(int index) => Checkpoint(index).GetProperty("boundary").GetString()!;

    public int CallSequence(int index) => Checkpoint(index).GetProperty("call_sequence").GetInt32();

    /// <summary>The recorded calls (name, file offset, argument words, clock, current actor, caller).</summary>
    public JsonElement Calls => Root.GetProperty("calls");

    public static string Directory() => Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "combat");

    /// <summary>Loads <c>name.json</c>, checks its hash and the type file's against scenes.json, the save and the executable.</summary>
    public static CombatCase Load(string name, string? gameFolder, string? savePath)
    {
        var directory = Directory();
        var problems = new List<string>();
        var path = Path.Combine(directory, name + ".json");
        using (var scenes = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "scenes.json"))))
        {
            var entry = scenes.RootElement.GetProperty("cases").EnumerateArray().FirstOrDefault(c => c.GetProperty("file").GetString() == name + ".json");
            if (entry.ValueKind != JsonValueKind.Object)
            {
                problems.Add($"{name}: scenes.json does not list the case");
            }
            else if (CaseFiles.Hash(path) != entry.GetProperty("sha256").GetString())
            {
                problems.Add($"{name}: the case file differs from scenes.json's hash");
            }
            else if (savePath is { } save && CaseFiles.Hash(save) != entry.GetProperty("save_sha256").GetString())
            {
                problems.Add($"{name}: the maintainers' saved game SAVE01.SAV (not published) is not the captured party save");
            }
            if (CaseFiles.Hash(Path.Combine(directory, "types.json")) != scenes.RootElement.GetProperty("types").GetProperty("sha256").GetString())
            {
                problems.Add("types.json differs from scenes.json's hash");
            }
        }
        if (savePath is null)
        {
            problems.Add("the maintainers' saved game SAVE01.SAV (not published) is not at hand");
        }
        var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        if (gameFolder is null)
        {
            problems.Add("the player's game folder is not at hand");
        }
        else if (CaseFiles.GameBinding(root, gameFolder) is { } mismatch)
        {
            problems.Add(mismatch);
        }
        if (gameFolder is not null)
        {
            foreach (var archive in new[] { "GPLDATA.GFF", "RESOURCE.GFF", "RGN02.GFF" })
            {
                if (CaseFiles.Hash(Path.Combine(gameFolder, archive)) != root.GetProperty("archives").GetProperty(archive).GetString())
                {
                    problems.Add($"the player's {archive} is not the captured archive");
                }
            }
        }
        if (gameFolder is not null && root.GetProperty("exe_sha256").GetString() != CaseFiles.Hash(Path.Combine(gameFolder, "DSUN.EXE")))
        {
            problems.Add("the player's DSUN.EXE is not the captured executable");
        }
        var states = new List<Cells>();
        var current = new JsonObject();
        var index = 0;
        foreach (var checkpoint in root.GetProperty("checkpoints").EnumerateArray())
        {
            var state = JsonNode.Parse(checkpoint.GetProperty("state").GetRawText())!.AsObject();
            if (index == 0)
            {
                current = state;
            }
            else
            {
                Merge(current, state);
            }
            var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical(current))));
            if (digest != checkpoint.GetProperty("state_sha256").GetString())
            {
                problems.Add($"{name}: the expansion of checkpoint {index} does not reproduce its state digest");
            }
            var cells = new Cells();
            Flatten(string.Empty, current, cells);
            states.Add(cells);
            index++;
        }
        return new CombatCase(name, document, states, problems);
    }

    private static void Merge(JsonObject current, JsonObject change)
    {
        foreach (var (key, value) in change.ToArray())
        {
            if (RecordLists.Contains(key))
            {
                var rows = current[key]!.AsArray();
                foreach (var row in value!.AsArray())
                {
                    var target = rows[row!["index"]!.GetValue<int>()]!.AsObject();
                    foreach (var (field, cell) in row.AsObject())
                    {
                        target[field] = cell?.DeepClone();
                    }
                }
            }
            else
            {
                current[key] = value?.DeepClone();
            }
        }
    }

    /// <summary>The oracle's state digest encoding: sorted keys, "," and ":" separators, no whitespace (oracle/combat.py state_digest).</summary>
    private static string Canonical(JsonNode? node)
    {
        var text = new StringBuilder();
        Write(text, node);
        return text.ToString();
    }

    private static void Write(StringBuilder text, JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                text.Append('{');
                var first = true;
                foreach (var (key, value) in o.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    text.Append(first ? "" : ",").Append('"').Append(key).Append("\":");
                    Write(text, value);
                    first = false;
                }
                text.Append('}');
                break;
            case JsonArray a:
                text.Append('[');
                for (var i = 0; i < a.Count; i++)
                {
                    text.Append(i == 0 ? "" : ",");
                    Write(text, a[i]);
                }
                text.Append(']');
                break;
            case JsonValue v when v.TryGetValue<long>(out var number):
                text.Append(number);
                break;
            default:
                throw new InvalidDataException("a combat state holds only integers, arrays and objects");
        }
    }

    private static void Flatten(string path, JsonNode? node, Cells cells)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (key, value) in o)
                {
                    Flatten(path.Length == 0 ? key : path + "/" + key, value, cells);
                }
                break;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++)
                {
                    // a row of a record list is named by its index field; every other element by its position
                    var row = a[i] as JsonObject;
                    Flatten(path + "/" + (row?["index"]?.GetValue<int>() ?? i), row is null ? a[i] : StripIndex(row), cells);
                }
                if (path is "visible")
                {
                    cells["visible#listed"] = a.Count;
                }
                break;
            case JsonValue v:
                cells[path] = v.GetValue<long>();
                break;
        }
    }

    private static JsonObject StripIndex(JsonObject row)
    {
        var copy = new JsonObject();
        foreach (var (key, value) in row.Where(p => p.Key != "index"))
        {
            copy[key] = value?.DeepClone();
        }
        return copy;
    }
}
