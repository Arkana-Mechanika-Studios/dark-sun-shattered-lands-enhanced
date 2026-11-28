using System.Text.Json;
using System.Text.Json.Nodes;
using DarkSun.Content;

namespace DarkSun.Replay.Tests;

/// <summary>
/// One case of a world function file (schema dsun.world-function-cases.v1, the maintainers' notes (not published)): the whole world's projected state before the call (<c>input</c>) and the engine cells around it (<c>auxiliary</c>),
/// and the state after, stored as a delta from the before-state (<c>same_as</c> and <c>set</c>): a field the delta does not name
/// is unchanged. The file is bound by hash to its contract, its value pool and the index before anything is replayed.
/// </summary>
internal sealed class WorldFunctionCase
{
    private readonly JsonElement _case;
    private readonly FixtureValues _values;
    private readonly Dictionary<string, long[]> _before = [];
    private readonly Dictionary<string, long[]> _after = [];

    public WorldFunctionCase(JsonElement c, FixtureValues values)
    {
        (_case, _values) = (c, values);
        Input = c.GetProperty("input");
        Auxiliary = c.GetProperty("auxiliary");
        var expected = c.GetProperty("expected");
        StateDelta = expected.GetProperty("state");
        AuxiliaryDelta = expected.GetProperty("auxiliary");
        if (StateDelta.GetProperty("same_as").GetString() != "input" || AuxiliaryDelta.GetProperty("same_as").GetString() != "auxiliary")
        {
            throw new InvalidDataException("a world case delta names a baseline other than its own category");
        }
    }

    public string Id => _case.GetProperty("id").GetString()!;

    public bool Complete => _case.GetProperty("complete").GetBoolean();

    public JsonElement Case => _case;

    public JsonElement Input { get; }

    public JsonElement Auxiliary { get; }

    public JsonElement StateDelta { get; }

    public JsonElement AuxiliaryDelta { get; }

    public FixtureValues Values => _values;

    /// <summary>The world field before the call.</summary>
    public long[] Before(string name) =>
        _before.TryGetValue(name, out var v) ? v : _before[name] = _values.Ints(Input, name);

    public int Int(string name) => (int)Before(name)[0];

    public bool Has(string name) => Input.TryGetProperty(name, out _);

    /// <summary>The world field after the call: the delta's value, else the one before.</summary>
    public long[] After(string name)
    {
        if (_after.TryGetValue(name, out var v))
        {
            return v;
        }
        return _after[name] = StateDelta.GetProperty("set").TryGetProperty(name, out _) ? _values.Ints(StateDelta.GetProperty("set"), name) : Before(name);
    }

    /// <summary>The world fields the original changed.</summary>
    public IEnumerable<string> ChangedState => StateDelta.GetProperty("set").EnumerateObject().Select(p => p.Name);

    /// <summary>The engine cells the original changed.</summary>
    public IEnumerable<string> ChangedAuxiliary => AuxiliaryDelta.GetProperty("set").EnumerateObject().Select(p => p.Name);

    /// <summary>The original's return value, when the contract declares one.</summary>
    public long? Returned => _case.GetProperty("expected").TryGetProperty("return_value", out var r) && r.ValueKind == JsonValueKind.Number
        ? r.GetInt64() : null;

    /// <summary>Before-state and engine cells as one object (a field named in both is the world's).</summary>
    public JsonElement MergedBefore() => Merge(withDeltas: false);

    /// <summary>After-state and engine cells as one object: the before-state with the deltas applied.</summary>
    public JsonElement MergedAfter() => Merge(withDeltas: true);

    private JsonElement Merge(bool withDeltas)
    {
        var merged = new JsonObject();
        foreach (var source in new[] { Auxiliary, Input })
        {
            foreach (var p in source.EnumerateObject())
            {
                merged[p.Name] = JsonNode.Parse(p.Value.GetRawText());
            }
        }
        if (withDeltas)
        {
            foreach (var delta in new[] { AuxiliaryDelta, StateDelta })
            {
                foreach (var p in delta.GetProperty("set").EnumerateObject())
                {
                    merged[p.Name] = JsonNode.Parse(p.Value.GetRawText());
                }
            }
        }
        using var document = JsonDocument.Parse(merged.ToJsonString());
        return document.RootElement.Clone();
    }

    /// <summary>
    /// Checks the bindings of a world function file: contract, value pool and case file hashes against the index and each other,
    /// the player's executable against the captured one.
    /// </summary>
    /// <returns>why the file cannot be replayed on this machine, or null when every binding holds</returns>
    public static string? Verify(string directory, string function, JsonElement report, string gameFolder, out JsonElement entry)
    {
        using var index = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "index.json")));
        entry = index.RootElement.GetProperty("functions").EnumerateArray()
            .FirstOrDefault(f => f.GetProperty("cases").GetString() == "cases/" + function + ".json").Clone();
        if (entry.ValueKind != JsonValueKind.Object)
        {
            return $"{function}: the index does not list the case file";
        }
        var contract = Path.Combine(directory, entry.GetProperty("contract").GetString()!);
        var casesPath = Path.Combine(directory, "cases", function + ".json");
        var values = Path.Combine(directory, "values.json");
        if (CaseFiles.Hash(contract) != entry.GetProperty("contract_sha256").GetString() || CaseFiles.Hash(contract) != report.GetProperty("contract_sha256").GetString())
        {
            return $"{function}: the contract differs from the one the cases were captured with";
        }
        if (CaseFiles.Hash(casesPath) != entry.GetProperty("cases_sha256").GetString())
        {
            return $"{function}: the case file differs from the index's hash";
        }
        if (CaseFiles.Hash(values) != index.RootElement.GetProperty("values_sha256").GetString() || CaseFiles.Hash(values) != report.GetProperty("values_sha256").GetString())
        {
            return $"{function}: the value pool differs from the one the cases were stored with";
        }
        if (report.GetProperty("schema").GetString() != "dsun.world-function-cases.v1")
        {
            return $"{function}: unknown schema {report.GetProperty("schema").GetString()}";
        }
        var exe = Path.Combine(gameFolder, "DSUN.EXE");
        return File.Exists(exe) && CaseFiles.Hash(exe) != report.GetProperty("original_exe_sha256").GetString()
            ? "the player's DSUN.EXE is not the captured executable" : null;
    }

    /// <summary>The type a world function contract declares for its return value (null when it returns nothing).</summary>
    public static string? ReturnType(string directory, string contractFile)
    {
        using var contract = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, contractFile)));
        return contract.RootElement.TryGetProperty("return", out var r) && r.ValueKind == JsonValueKind.Object ? r.GetProperty("type").GetString() : null;
    }
}
