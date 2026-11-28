using System.Buffers.Binary;
using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Objects;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the original's captured object-system calls (oracle/contracts/objects, schema
/// dsun.object-world-fixtures.v1) against <see cref="ObjectStore"/>: each complete case builds a store holding the
/// captured catalog entries, record cells and side-effect cells, runs the same function, and compares the result,
/// the error, the type latch, the last field address, the reference scratch entry and every captured record cell.
/// </summary>
public sealed class ObjectReplayTests(ITestOutputHelper output)
{
    private const int CatalogSize = 524;

    [Fact]
    public void EveryCompleteObjectCaseReplaysToTheOriginalsResult()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var root = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "objects");
        var archive = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF")));
        var library = new ScriptLibrary(archive);
        var layout = library.ReadObjectLayout();
        var values = new FixtureValues(FixtureValues.Pool(Path.Combine(root, "values.json")), library);
        var failures = new List<string>();
        var passed = 0;
        foreach (var function in new[] { "0d78a", "0d8f8", "0d94a", "1fac3", "1fb37" })
        {
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "cases", function + ".json")));
            var (ok, bad) = (0, 0);
            foreach (var c in fixture.RootElement.GetProperty("cases").EnumerateArray().Where(c => c.GetProperty("complete").GetBoolean()))
            {
                var outcome = new Case(c, values, layout).Run(function);
                if (outcome is null)
                {
                    ok++;
                }
                else
                {
                    bad++;
                    failures.Add($"{function} case {c.GetProperty("id").GetString()}: {outcome}");
                }
            }
            output.WriteLine($"{function}: {ok} pass, {bad} fail");
            passed += ok;
        }
        output.WriteLine($"{passed} object cases replay exactly, {failures.Count} differ");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(30)));
        Assert.True(passed >= 60, $"only {passed} object cases replayed");
    }

    private sealed class Case(JsonElement c, FixtureValues values, ObjectLayout layout)
    {
        private readonly JsonElement _input = c.GetProperty("input");
        private readonly JsonElement _expected = c.GetProperty("expected").GetProperty("state");
        private readonly List<(string Name, int Kind, int Index, int Field)> _cells = c.TryGetProperty("object_cells", out var cells)
            ? [.. cells.EnumerateArray().Select(x => (x.GetProperty("name").GetString()!, x.GetProperty("kind").GetInt32(),
                x.GetProperty("index").GetInt32(), x.GetProperty("field").GetInt32()))]
            : [];

        public string? Run(string function)
        {
            if (values.Int(_input, "reference_slot") != ObjectStore.ReferenceHandle)
            {
                return $"the reference slot is {values.Int(_input, "reference_slot")}, not {ObjectStore.ReferenceHandle}";
            }
            var store = Hydrate();
            long? returned = null;
            var path = Enumerable.Range(0, 8).TakeWhile(i => _input.TryGetProperty($"path_{i}", out _))
                .Select(i => (byte)values.Int(_input, $"path_{i}")).ToArray();
            switch (function)
            {
                case "0d78a":
                    store.WriteField((short)values.Int(_input, "object"), values.Int(_input, "field"), values.Int(_input, "value"));
                    break;
                case "0d8f8":
                    returned = store.ReadPath((short)values.Int(_input, "object"), path, (ushort)values.Int(_input, "count"));
                    break;
                case "0d94a":
                    store.WritePath((short)values.Int(_input, "object"), path[..values.Int(_input, "count")], values.Int(_input, "value"));
                    break;
                case "1fac3":
                    returned = store.Find(values.Int(_input, "id"));
                    break;
                default:
                    var obj = values.Int(_input, "object");
                    var named = obj < CatalogSize && store.Entry(obj).Kind == ObjectKind.Combatant;
                    var expectedPointer = c.GetProperty("expected").GetProperty("return_value").GetInt64();
                    var expectedIndex = expectedPointer == 0 ? -1
                        : (FixtureValues.Linear(expectedPointer) - FixtureValues.Linear(values.Ints(_input, "pool_2_pointer")[0]) - 40)
                            / layout.Stride(ObjectKind.Combatant);
                    if ((named ? store.Entry(obj).Index : -1) != expectedIndex)
                    {
                        return $"the name of object {obj} is record {(named ? store.Entry(obj).Index : -1)} (original {expectedIndex})";
                    }
                    break;
            }
            return Compare(store, returned, c.GetProperty("expected").GetProperty("return_value"));
        }

        private ObjectStore Hydrate()
        {
            var catalog = new byte[CatalogSize * 3];
            void Entry(int handle, int kind, int index)
            {
                catalog[handle * 3] = (byte)kind;
                BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(handle * 3 + 1), (short)index);
            }
            foreach (var p in _input.EnumerateObject().Where(p => p.Name.StartsWith("object_", StringComparison.Ordinal) && p.Name.EndsWith("_kind", StringComparison.Ordinal)))
            {
                var handle = int.Parse(p.Name[7..^5], System.Globalization.CultureInfo.InvariantCulture);
                var index = _input.TryGetProperty($"object_{handle}_index", out _) ? values.Int(_input, $"object_{handle}_index") : 0;
                Entry(handle, values.Int(_input, p.Name), index);
            }
            Entry(ObjectStore.ReferenceHandle, values.Int(_input, "scratch_kind"), values.Int(_input, "scratch_index"));
            var pools = new byte[]?[ObjectLayout.Kinds];
            for (var kind = 1; kind <= ObjectLayout.Kinds; kind++)
            {
                var highest = _cells.Where(x => x.Kind == kind).Select(x => x.Index)
                    .Concat(Enumerable.Range(0, CatalogSize).Where(h => catalog[h * 3] == kind).Select(h => (int)BinaryPrimitives.ReadInt16LittleEndian(catalog.AsSpan(h * 3 + 1))))
                    .DefaultIfEmpty(0).Max();
                pools[kind - 1] = new byte[(highest + 1) * layout.Stride((ObjectKind)kind)];
            }
            var store = new ObjectStore(layout, catalog, pools);
            foreach (var (name, kind, index, field) in _cells)
            {
                Raw(store, kind, index, field, values.Int(_input, name));
            }
            store.LastError = values.Int(_input, "field_error");
            store.LastType = (byte)values.Int(_input, "field_format");
            store.LastField = FieldAt(values.Ints(_input, "field_pointer")[0]);
            return store;
        }

        private string? Compare(ObjectStore store, long? returned, JsonElement expectedReturn)
        {
            var differences = new List<string>();
            if (returned is { } r && expectedReturn.ValueKind == JsonValueKind.Number && expectedReturn.GetInt64() != r)
            {
                differences.Add($"return {r} (original {expectedReturn.GetInt64()})");
            }
            void Check(string what, long ours, long theirs)
            {
                if (ours != theirs)
                {
                    differences.Add($"{what} = {ours} (original {theirs})");
                }
            }
            Check("field_error", store.LastError, values.Int(_expected, "field_error"));
            Check("field_format", store.LastType, values.Int(_expected, "field_format"));
            Check("scratch_kind", (int)store.Entry(ObjectStore.ReferenceHandle).Kind, values.Int(_expected, "scratch_kind"));
            Check("scratch_index", store.Entry(ObjectStore.ReferenceHandle).Index, values.Int(_expected, "scratch_index"));
            var field = FieldAt(values.Ints(_expected, "field_pointer")[0]);
            if (field != store.LastField)
            {
                differences.Add($"last field {store.LastField} (original {field})");
            }
            foreach (var (name, kind, index, f) in _cells)
            {
                Check(name, Raw(store, kind, index, f), values.Int(_expected, name));
            }
            return differences.Count == 0 ? null : string.Join("; ", differences.Take(6));
        }

        /// <summary>A far pointer into a pool as (kind, record, offset), or null when it points elsewhere.</summary>
        private (ObjectKind, int, int)? FieldAt(long far)
        {
            if (far == 0)
            {
                return null;
            }
            var at = FixtureValues.Linear(far);
            // the pool starting nearest below the address holds it
            var (kind, start) = Enumerable.Range(1, ObjectLayout.Kinds)
                .Select(k => (Kind: k, Start: FixtureValues.Linear(values.Ints(_input, $"pool_{k}_pointer")[0])))
                .Where(p => p.Start <= at).OrderByDescending(p => p.Start).FirstOrDefault();
            if (kind == 0 || at - start >= 0x10000)
            {
                return null;
            }
            var stride = layout.Stride((ObjectKind)kind);
            return ((ObjectKind)kind, (at - start) / stride, (at - start) % stride);
        }

        /// <summary>A record cell read or written by the layout, without the store's side effects.</summary>
        private int Raw(ObjectStore store, int kind, int index, int field, int? value = null)
        {
            var type = layout.Type(field);
            var at = store.Pool((ObjectKind)kind)!.AsSpan(index * layout.Stride((ObjectKind)kind) + layout.Offset((ObjectKind)kind, field));
            var width = ObjectLayout.Width(type);
            if (value is { } v)
            {
                switch (width)
                {
                    case 2: BinaryPrimitives.WriteInt16LittleEndian(at, (short)v); break;
                    case 4: BinaryPrimitives.WriteInt32LittleEndian(at, v); break;
                    default: at[0] = (byte)v; break;
                }
            }
            return width switch
            {
                2 => BinaryPrimitives.ReadInt16LittleEndian(at),
                4 => BinaryPrimitives.ReadInt32LittleEndian(at),
                _ => (sbyte)at[0],
            };
        }
    }
}
