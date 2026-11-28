using System.Text.Json;

namespace DarkSun.Replay.Tests;

/// <summary>
/// The declared types of a world observation (<c>types.json</c>, schema dsun.world-observation-types.v1): the width and sign of
/// every scalar and vector the frames carry, and the typed fields of the actor, order, visible, scmd and catalog records.
/// </summary>
internal sealed class WorldFrameTypes
{
    private readonly Dictionary<string, string> _scalars;
    private readonly Dictionary<string, (string Type, int Count)> _vectors;
    private readonly Dictionary<string, Dictionary<string, string>> _records;

    private WorldFrameTypes(JsonElement types)
    {
        _scalars = types.GetProperty("scalar_types").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
        _vectors = types.GetProperty("vector_types").EnumerateObject()
            .ToDictionary(p => p.Name, p => (p.Value.GetProperty("type").GetString()!, p.Value.GetProperty("count").GetInt32()));
        _records = types.GetProperty("records").EnumerateObject().ToDictionary(p => p.Name,
            p => p.Value.EnumerateArray().ToDictionary(f => f.GetProperty("name").GetString()!, f => f.GetProperty("type").GetString()!));
    }

    public static WorldFrameTypes Load(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return new WorldFrameTypes(document.RootElement);
    }

    /// <summary>The declared type of a scalar field (i16, u32, ...), or null for one the file does not type.</summary>
    public string? Scalar(string field) => _scalars.GetValueOrDefault(field);

    /// <summary>The declared element type and length of a vector field.</summary>
    public (string Type, int Count)? Vector(string field) => _vectors.TryGetValue(field, out var v) ? v : null;

    /// <summary>The declared type of a record field (record: actor, order, visible, scmd, catalog).</summary>
    public string? Field(string record, string field) => _records.TryGetValue(record, out var r) ? r.GetValueOrDefault(field) : null;

    /// <summary>A value as its declared type holds it: cut to the width, signed or unsigned as declared.</summary>
    public static long Normalize(string type, long value) => type switch
    {
        "i8" => (sbyte)value,
        "u8" => (byte)value,
        "i16" => (short)value,
        "u16" => (ushort)value,
        "i32" => (int)value,
        "u32" => (uint)value,
        _ => throw new InvalidDataException($"unknown scalar type {type}"),
    };
}

/// <summary>
/// The world as a sequence of frames describes it: frame zero is the
/// complete typed projection; a later frame replaces the scalar and vector fields it names and the visible list, and merges its
/// actor, order, path and catalog rows into the earlier ones by index (a row names only the fields that changed). A field a frame
/// does not name keeps its value; that meaning of "missing" holds only in this encoding. Every value is held at its declared type.
/// </summary>
internal sealed class WorldFrameState
{
    private static readonly string[] RowLists = ["actors", "orders", "paths", "catalog"];

    private readonly WorldFrameTypes _types;

    public WorldFrameState(WorldFrameTypes types) => _types = types;

    /// <summary>Scalar fields by name.</summary>
    public Dictionary<string, long> Scalars { get; } = [];

    /// <summary>Vector fields by name.</summary>
    public Dictionary<string, long[]> Vectors { get; } = [];

    /// <summary>The visible list's rows as the last frame that named it gave them.</summary>
    public List<Dictionary<string, long>> Visible { get; private set; } = [];

    /// <summary>Row lists (actors, orders, paths, catalog): rows by index, each a map of field to value (arrays for path steps).</summary>
    public Dictionary<string, SortedDictionary<int, Dictionary<string, long[]>>> Rows { get; } = RowLists.ToDictionary(
        name => name, _ => new SortedDictionary<int, Dictionary<string, long[]>>());

    /// <summary>Applies the next frame's <c>state</c> object.</summary>
    public void Apply(JsonElement state)
    {
        foreach (var field in state.EnumerateObject())
        {
            if (RowLists.Contains(field.Name))
            {
                MergeRows(field.Name, field.Value);
            }
            else if (field.Name == "visible")
            {
                Visible = [.. field.Value.EnumerateArray().Select(row => row.EnumerateObject()
                    .ToDictionary(p => p.Name, p => Typed("visible", p.Name, p.Value.GetInt64())))];
            }
            else if (_types.Vector(field.Name) is { } vector)
            {
                Vectors[field.Name] = [.. field.Value.EnumerateArray().Select(x => WorldFrameTypes.Normalize(vector.Type, x.GetInt64()))];
            }
            else if (field.Value.ValueKind == JsonValueKind.Number)
            {
                Scalars[field.Name] = _types.Scalar(field.Name) is { } type ? WorldFrameTypes.Normalize(type, field.Value.GetInt64()) : field.Value.GetInt64();
            }
        }
    }

    private void MergeRows(string list, JsonElement rows)
    {
        var record = list switch { "actors" => "actor", "orders" => "order", "catalog" => "catalog", _ => "path" };
        foreach (var row in rows.EnumerateArray())
        {
            var index = row.GetProperty("index").GetInt32();
            if (!Rows[list].TryGetValue(index, out var merged))
            {
                Rows[list][index] = merged = [];
            }
            foreach (var p in row.EnumerateObject().Where(p => p.Name != "index"))
            {
                merged[p.Name] = p.Value.ValueKind == JsonValueKind.Array
                    ? [.. p.Value.EnumerateArray().Select(x => x.GetInt64())]
                    : [Typed(record, p.Name, p.Value.GetInt64())];
            }
        }
    }

    private long Typed(string record, string field, long value) =>
        _types.Field(record, field) is { } type ? WorldFrameTypes.Normalize(type, value) : value;
}
