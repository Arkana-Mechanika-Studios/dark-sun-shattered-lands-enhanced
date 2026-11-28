using System.Buffers.Binary;
using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the original's captured Search handler calls (oracle/contracts/world_stops, handler exe 0xABBD).
/// Two checks per complete case. The operand reader: the machine, in the captured VM state, reads the operands and
/// takes the original's captured accumulator as the object system's answer; every VM cell must match, so this proves
/// the reader's consumption of the script, its expression evaluation and the accumulator assignment. The search itself:
/// run over the captured object catalog and compared with the captured accumulator, field format, error and catalog.
/// The captures hold no record pools (combat records, items), which the search reads, so the second check is reported as
/// not replayable rather than run on invented records.
/// </summary>
public sealed class WorldSearchReplayTests(ITestOutputHelper output)
{
    private const byte SearchOpcode = 0x33;

    /// <summary>Captured cells that belong to the world, not the script machine; they are checked by the search replay.</summary>
    private static bool IsWorldCell(string name) =>
        name.StartsWith("order_", StringComparison.Ordinal) || name.StartsWith("combat_", StringComparison.Ordinal)
        || name.StartsWith("trigger_", StringComparison.Ordinal)
        || name is "object_catalog" or "field_state" or "field_format" or "reference_slot" or "world_clock_words"
            or "animation_enabled" or "active_los_head";

    /// <summary>Answers the field types from the layout and returns a fixed answer to a search, keeping the query.</summary>
    private sealed class AnsweringObjects(ObjectLayout layout, int answer) : IScriptObjects
    {
        public List<ObjectSearchQuery> Queries { get; } = [];
        public int Find(int id) => throw new NotSupportedException("only Search is replayed");
        public int Read(int obj, ReadOnlySpan<byte> fields) => throw new NotSupportedException("only Search is replayed");
        public void Write(int obj, ReadOnlySpan<byte> fields, int value) => throw new NotSupportedException("only Search is replayed");
        public byte[] NameString(int obj) => throw new NotSupportedException("only Search is replayed");
        public byte FieldType(int field) => layout.Type(field);
        public int NextWithExternalId(int start, int id) => throw new NotSupportedException("only Search is replayed");
        public byte[] InlineText(int address) => throw new NotSupportedException("only Search is replayed");

        public int Search(ObjectSearchQuery query)
        {
            Queries.Add(query);
            return answer;
        }
    }

    [Fact]
    public void SearchCasesReplayTheOperandReaderAndReportTheMissingRecords()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var root = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "world_stops");
        var pool = FixtureValues.Pool(Path.Combine(root, "values.json"));
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        var layout = library.ReadObjectLayout();
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "cases", "0abbd.json")));
        var failures = new List<string>();
        var (readerPassed, searchPassed, notReplayable) = (0, 0, 0);
        var complete = 0;
        foreach (var c in fixture.RootElement.GetProperty("cases").EnumerateArray().Where(c => c.GetProperty("complete").GetBoolean()))
        {
            complete++;
            var id = c.GetProperty("id").GetString();
            var state = new VmReplayState(c, pool, library);
            var input = c.GetProperty("input");
            var expected = c.GetProperty("expected").GetProperty("state");
            if (state.ChunkMismatch() is { } mismatch)
            {
                failures.Add($"case {id}: {mismatch}");
                continue;
            }
            var answer = state.Int(expected, "accumulator");

            // the operand reader, with the original's answer
            var names = new CapturedNames(state, input);
            var objects = new AnsweringObjects(layout, answer);
            var machine = new ScriptMachine(library, new ScriptHost(names, objects, new NoText(), new NoWorld(), () => 0));
            if (state.Hydrate(machine, input) is { } why)
            {
                failures.Add($"case {id}: not hydrated: {why}");
                continue;
            }
            machine.Invoke(SearchOpcode);
            var world = c.GetProperty("expected").GetProperty("state").EnumerateObject().Where(p => IsWorldCell(p.Name)).Select(p => p.Name).ToHashSet();
            var differences = state.Compare(machine, names, expected, world.Contains);
            if (objects.Queries.Count != 1)
            {
                differences.Add($"{objects.Queries.Count} searches asked");
            }
            if (differences.Count == 0)
            {
                readerPassed++;
            }
            else
            {
                failures.Add($"case {id}: reader: {string.Join("; ", differences.Take(6))}");
            }

            // the search itself, over the captured catalog
            var store = new ObjectStore(layout, state.Bytes(input, "object_catalog"), [null, null, null, null, null])
            {
                LastType = (byte)state.Int(input, "field_format"),
            };
            var searchNames = new CapturedNames(state, input);
            var searchMachine = new ScriptMachine(library, new ScriptHost(searchNames, store, new NoText(), new NoWorld(), () => 0));
            state.Hydrate(searchMachine, input);
            try
            {
                searchMachine.Invoke(SearchOpcode);
            }
            catch (ScriptUnsupportedException e)
            {
                notReplayable++;
                output.WriteLine($"case {id}: search not replayable: {e.Message}");
                continue;
            }
            var result = new List<string>();
            if (searchMachine.Accumulator != answer)
            {
                result.Add($"accumulator {searchMachine.Accumulator} (original {answer})");
            }
            if (store.LastType != state.Int(expected, "field_format"))
            {
                result.Add($"field format {store.LastType} (original {state.Int(expected, "field_format")})");
            }
            if (!store.Catalog.SequenceEqual(state.Bytes(expected, "object_catalog")))
            {
                result.Add("the catalog differs");
            }
            if (result.Count == 0)
            {
                searchPassed++;
            }
            else
            {
                failures.Add($"case {id}: search: {string.Join("; ", result)}");
            }
        }
        output.WriteLine($"vm_op_search: {complete} complete cases; operand reader {readerPassed} pass; search {searchPassed} pass, " +
            $"{notReplayable} not replayable (no combat or item record pools in the captures)");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Assert.Equal(complete, readerPassed);
        Assert.Equal(complete, searchPassed + notReplayable);
    }

    /// <summary>
    /// The actor campaign's Search cases (oracle/contracts/actors) carry the records the search reads
    /// (object_cells: kind, record, field, typed values), the pool pointers and the catalog. The records are put in pools
    /// through the layout, the search runs on the real object store, and the whole projected state is compared: the
    /// accumulator, the VM cells, the field error, format and address, the catalog and every record cell.
    /// The 4-byte far pointer at 42CC inside field_state is not part of the object system and is not compared; the party
    /// guest (words 3972:000A and 4356:179E) is restored from the captured roster. A store observer refuses any access
    /// to a record cell the capture does not hold, so a case is either replayed on captured data only or reported as not
    /// replayable with the first missing cell.
    /// </summary>
    [Fact]
    public void ActorSearchCasesReplayTheSearchOverTheirRecords()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var root = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "actors");
        var pool = FixtureValues.Pool(Path.Combine(root, "values.json"));
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        var layout = library.ReadObjectLayout();
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "cases", "0abbd.json")));
        var (passed, failed, notReplayable) = (0, 0, 0);
        var failures = new List<string>();
        foreach (var c in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            var id = c.GetProperty("id").GetString();
            if (!c.GetProperty("complete").GetBoolean())
            {
                notReplayable++;
                output.WriteLine($"case {id}: not replayable: the capture is incomplete");
                continue;
            }
            var outcome = new SearchCase(c, pool, library, layout).Run();
            if (outcome is null)
            {
                passed++;
            }
            else if (outcome.StartsWith("unsupported", StringComparison.Ordinal))
            {
                notReplayable++;
                output.WriteLine($"case {id}: not replayable: {outcome}");
            }
            else
            {
                failed++;
                failures.Add($"case {id}: {outcome}");
            }
        }
        output.WriteLine($"vm_op_search with records: {passed} pass, {failed} fail, {notReplayable} not replayable");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        // A case is replayable only if the search reads nothing but the captured cells. Currently the C# search follows
        // item 4's next link (index 3) into item record 3, which the captures do not hold (items 3, 8, 13 and 18 are
        // absent); the reason is printed above. When the captures gain those records this expects them to pass.
        Assert.Equal(0, failed);
        Assert.Equal(fixture.RootElement.GetProperty("cases").GetArrayLength(), passed + notReplayable);
    }

    private sealed class SearchCase(JsonElement c, Dictionary<string, JsonElement> pool, ScriptLibrary library, ObjectLayout layout)
    {
        private const int CatalogSize = 524;
        private readonly VmReplayState _state = new(c, pool, library);
        private readonly JsonElement _input = c.GetProperty("input");
        private readonly JsonElement _expected = c.GetProperty("expected").GetProperty("state");
        private readonly List<(string Name, int Kind, int Index, int Field)> _cells = [.. c.GetProperty("object_cells").EnumerateArray()
            .Select(x => (x.GetProperty("name").GetString()!, x.GetProperty("kind").GetInt32(), x.GetProperty("index").GetInt32(),
                x.GetProperty("field").GetInt32()))];

        public string? Run()
        {
            if (_state.ChunkMismatch() is { } mismatch)
            {
                return mismatch;
            }
            if (_state.Int(_input, "reference_slot") != ObjectStore.ReferenceHandle)
            {
                return $"unsupported: the reference slot is {_state.Int(_input, "reference_slot")}";
            }
            var catalog = _state.Bytes(_input, "object_catalog");
            var pools = new byte[]?[ObjectLayout.Kinds];
            for (var kind = 1; kind <= ObjectLayout.Kinds; kind++)
            {
                var highest = _cells.Where(x => x.Kind == kind).Select(x => x.Index)
                    .Concat(Enumerable.Range(0, CatalogSize).Where(h => catalog[h * 3] == kind)
                        .Select(h => (int)BinaryPrimitives.ReadInt16LittleEndian(catalog.AsSpan(h * 3 + 1))))
                    .DefaultIfEmpty(0).Max();
                pools[kind - 1] = new byte[(highest + 1) * layout.Stride((ObjectKind)kind)];
            }
            var store = new ObjectStore(layout, catalog, pools);
            store.Party.GuestJoined = _state.Int(_input, "party_guest_joined") != 0;
            store.Party.GuestHandle = _state.Int(_input, "party_guest_handle");
            foreach (var (name, kind, index, field) in _cells)
            {
                Raw(store, kind, index, field, _state.Int(_input, name));
            }
            // the search may only touch the cells the capture holds: any other record is not replayable
            var held = _cells.Select(x => (x.Kind, x.Index, Offset: layout.Offset((ObjectKind)x.Kind, x.Field))).ToHashSet();
            store.AccessObserver = (kind, index, offset) =>
            {
                if (!held.Contains(((int)kind, index, offset)))
                {
                    throw new ScriptUnsupportedException($"the search reads {kind} record {index} at offset {offset}, which the capture does not hold");
                }
            };
            var fieldState = _state.Bytes(_input, "field_state");
            store.LastError = BinaryPrimitives.ReadInt16LittleEndian(fieldState.AsSpan(8));
            store.LastType = (byte)_state.Int(_input, "field_format");
            store.LastField = FieldAt(BinaryPrimitives.ReadUInt32LittleEndian(fieldState));

            var names = new CapturedNames(_state, _input);
            var machine = new ScriptMachine(library, new ScriptHost(names, store, new NoText(), new NoWorld(), () => 0));
            if (_state.Hydrate(machine, _input) is { } why)
            {
                return "unsupported: " + why;
            }
            try
            {
                machine.Invoke(SearchOpcode);
            }
            catch (ScriptUnsupportedException e)
            {
                return "unsupported: " + e.Message;
            }
            catch (ScriptFatalException e)
            {
                return "the C# search stopped fatally: " + e.Message;
            }
            var handled = _expected.EnumerateObject().Select(p => p.Name)
                .Where(n => IsWorldCell(n) || n.StartsWith("record_", StringComparison.Ordinal) || n.StartsWith("pool_", StringComparison.Ordinal)
                    || n is "party_guest_joined" or "party_guest_handle")
                .ToHashSet();
            var differences = _state.Compare(machine, names, _expected, handled.Contains);
            if (store.Party.GuestJoined != (_state.Int(_expected, "party_guest_joined") != 0))
            {
                differences.Add("party guest joined flag differs");
            }
            if (store.Party.GuestHandle != _state.Int(_expected, "party_guest_handle"))
            {
                differences.Add($"party guest handle {store.Party.GuestHandle} (original {_state.Int(_expected, "party_guest_handle")})");
            }
            var expectedState = _state.Bytes(_expected, "field_state");
            if (store.LastError != BinaryPrimitives.ReadInt16LittleEndian(expectedState.AsSpan(8)))
            {
                differences.Add($"field error {store.LastError} (original {BinaryPrimitives.ReadInt16LittleEndian(expectedState.AsSpan(8))})");
            }
            var lastField = FieldAt(BinaryPrimitives.ReadUInt32LittleEndian(expectedState));
            if (store.LastField != lastField)
            {
                differences.Add($"last field {store.LastField} (original {lastField})");
            }
            if (store.LastType != _state.Int(_expected, "field_format"))
            {
                differences.Add($"field format {store.LastType} (original {_state.Int(_expected, "field_format")})");
            }
            if (!store.Catalog.SequenceEqual(_state.Bytes(_expected, "object_catalog")))
            {
                differences.Add("the catalog differs");
            }
            foreach (var (name, kind, index, f) in _cells)
            {
                if (Raw(store, kind, index, f) != _state.Int(_expected, name))
                {
                    differences.Add($"{name} = {Raw(store, kind, index, f)} (original {_state.Int(_expected, name)})");
                }
            }
            return differences.Count == 0 ? null : string.Join("; ", differences.Take(6));
        }

        /// <summary>A far pointer into a pool as (kind, record, offset), or null when it points elsewhere.</summary>
        private (ObjectKind, int, int)? FieldAt(long far)
        {
            var at = FixtureValues.Linear(far);
            var (kind, start) = Enumerable.Range(1, ObjectLayout.Kinds)
                .Select(k => (Kind: k, Start: FixtureValues.Linear(_state.Ints(_input, $"pool_{k}_pointer")[0])))
                .Where(p => p.Start <= at).OrderByDescending(p => p.Start).FirstOrDefault();
            if (far == 0 || kind == 0 || at - start >= 0x10000)
            {
                return null;
            }
            var stride = layout.Stride((ObjectKind)kind);
            return ((ObjectKind)kind, (at - start) / stride, (at - start) % stride);
        }

        /// <summary>A record cell read or written by the layout, without the store's side effects.</summary>
        private int Raw(ObjectStore store, int kind, int index, int field, int? value = null)
        {
            var at = store.Pool((ObjectKind)kind)!.AsSpan(index * layout.Stride((ObjectKind)kind) + layout.Offset((ObjectKind)kind, field));
            var width = ObjectLayout.Width(layout.Type(field));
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
