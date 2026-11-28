using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the original's captured effect-list calls (oracle/contracts/requests; schema dsun.object-world-fixtures.v1,
/// the maintainers' notes (not published)): effect_insert (exe 0x76442), effect_remove_serial (0x765E2), effect_remove_kind (0x766AB),
/// effect_find_serial (0x769B3), effect_find_kind (0x769FB), effect_lower_bound (0x76A99), effect_apply_checked (0x763E1) and
/// actor_conditions (0x76944), and the Request 18 cases of the dispatcher (0x7FF30). A case's effect list is rebuilt from the
/// byte windows it projects (effect_XXXX is the list's byte XXXX); the C# repeats the call and every projected cell is compared.
/// A cell the C# does not model must be unchanged by the original too. The services the effect lists call (the event queue, the
/// effect rules, the removal hook, the attribute recalculation) are not ported: the case is replayed with a recorder, the calls
/// it makes are compared with the original's, and the cells those services write are left out of the comparison. Such a case is
/// reported as partial, never as a pass; a case that needs more than that is reported as not replayable.
/// </summary>
public sealed partial class EffectReplayTests(ITestOutputHelper output)
{
    private const int Storage = EffectTable.BlockSize + EffectTable.RecordSize;

    [GeneratedRegex("^effect_([0-9a-f]{4})$")]
    private static partial Regex EffectWindow();

    /// <summary>The original's call frame and scratch (DS:F000 and up): not state.</summary>
    [GeneratedRegex("^ds_f[0-9a-f]{3}$")]
    private static partial Regex Frame();

    [GeneratedRegex(@"^record_(\d+)_(\d+)_field_(\d+)$")]
    private static partial Regex RecordCell();

    [Fact]
    public void EffectServicesReplayToTheOriginalsState()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        var contracts = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "requests");
        var pool = FixtureValues.Pool(Path.Combine(contracts, "values.json"));
        var values = new FixtureValues(pool, library);
        var failures = new List<string>();
        var passed = new Dictionary<string, int>();
        foreach (var (function, run) in new (string, Func<ServiceCase, string?>)[]
        {
            ("76442", c => c.Insert()),
            ("763e1", c => c.ApplyChecked()),
            ("765e2", c => c.RemoveSerial()),
            ("766ab", c => c.RemoveKind()),
            ("769b3", c => c.FindSerial()),
            ("769fb", c => c.FindKind()),
            ("76a99", c => c.LowerBound()),
            ("76944", c => c.Conditions()),
        })
        {
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(contracts, "cases", function + ".json")));
            var (ok, bad, partial, unsupported) = (0, 0, 0, 0);
            foreach (var c in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                var id = $"{function} case {c.GetProperty("id").GetString()}";
                if (!c.GetProperty("complete").GetBoolean())
                {
                    unsupported++;
                    output.WriteLine($"{id}: not replayable, the capture is incomplete (status {c.GetProperty("status").GetString()})");
                    continue;
                }
                var outcome = run(new ServiceCase(c, values, pool));
                if (outcome is null)
                {
                    ok++;
                }
                else if (outcome.StartsWith("partial", StringComparison.Ordinal))
                {
                    partial++;
                    output.WriteLine($"{id}: {outcome}");
                }
                else if (outcome.StartsWith("not replayable", StringComparison.Ordinal))
                {
                    unsupported++;
                    output.WriteLine($"{id}: {outcome}");
                }
                else
                {
                    bad++;
                    failures.Add($"{id}: {outcome}");
                }
            }
            output.WriteLine($"{function}: {ok} pass, {partial} partial, {bad} fail, {unsupported} not replayable");
            passed[function] = ok + partial;
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(30)));
        Assert.True(passed["76442"] >= 2, $"only {passed["76442"]} insert cases replayed");
        Assert.True(passed["763e1"] >= 1, "the checked insert did not replay");
        Assert.True(passed["765e2"] >= 1 && passed["766ab"] >= 2, "too few removal cases replayed");
        Assert.True(passed["769fb"] >= 2, "too few find-kind cases replayed");
        Assert.True(passed["76a99"] >= 20, $"only {passed["76a99"]} lower-bound cases replayed");
        Assert.True(passed["76944"] >= 21, $"only {passed["76944"]} condition cases replayed");
    }

    [Fact]
    public void RequestSetAllegianceReplaysToTheOriginalsState()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        var layout = library.ReadObjectLayout();
        var contracts = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "requests");
        var values = new FixtureValues(FixtureValues.Pool(Path.Combine(contracts, "values.json")), library);
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(contracts, "cases", "7ff30.json")));
        var (ok, failures) = (0, new List<string>());
        foreach (var c in fixture.RootElement.GetProperty("cases").EnumerateArray()
            .Where(c => values.Int(c.GetProperty("input"), "kind") == 18))
        {
            var id = $"7ff30 case {c.GetProperty("id").GetString()}";
            var outcome = new RequestCase(c, values, layout).Run();
            if (outcome is null)
            {
                ok++;
            }
            else
            {
                failures.Add($"{id}: {outcome}");
            }
        }
        output.WriteLine($"Request 18: {ok} pass, {failures.Count} fail");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Assert.True(ok >= 2, $"only {ok} Request 18 cases replayed");
    }

    /// <summary>The effect list a case recorded: its count and the byte windows it projects.</summary>
    private static EffectTable BuildTable(JsonElement c, JsonElement input, FixtureValues values)
    {
        var bytes = new byte[Storage];
        foreach (var (name, offset, type, count) in Windows(c))
        {
            if (input.TryGetProperty(name, out _))
            {
                Write(bytes, offset, type, values.Ints(input, name));
            }
        }
        return new EffectTable(bytes, input.TryGetProperty("ds_1e24", out _) ? values.Int(input, "ds_1e24") : 0);
    }

    /// <summary>The effect byte windows of a case: field name, byte position in the list, type and element count.</summary>
    private static IEnumerable<(string Name, int Offset, string Type, int Count)> Windows(JsonElement c) =>
        c.GetProperty("dynamic_fields").EnumerateArray()
            .Where(f => EffectWindow().IsMatch(f.GetProperty("name").GetString()!))
            .Select(f => (Name: f.GetProperty("name").GetString()!, Offset: Convert.ToInt32(f.GetProperty("name").GetString()![7..], 16),
                Type: f.GetProperty("type").GetString()!, Count: f.TryGetProperty("count", out var n) ? n.GetInt32() : 1));

    private static int Width(string type) => type switch
    {
        "u8" or "i8" => 1,
        "u16" or "i16" => 2,
        "u32" or "i32" => 4,
        _ => throw new InvalidDataException($"unknown cell type {type}"),
    };

    private static void Write(byte[] bytes, int offset, string type, long[] elements)
    {
        var width = Width(type);
        for (var i = 0; i < elements.Length; i++)
        {
            var at = offset + i * width;
            if (at + width > bytes.Length)
            {
                throw new InvalidDataException("an effect window lies outside the list");
            }
            for (var b = 0; b < width; b++)
            {
                bytes[at + b] = (byte)(elements[i] >> (8 * b));
            }
        }
    }

    /// <summary>What the effect services record: the calls, in the original's form, with the answers the case fixes.</summary>
    private sealed class Recorder(int clock, int divisor, bool accepts) : IEffectServices
    {
        public List<string> Calls { get; } = [];

        public int Clock => clock;

        public sbyte ClockDivisor => divisor is >= sbyte.MinValue and <= sbyte.MaxValue ? (sbyte)divisor
            : throw new ScriptUnsupportedException("the case does not hold the clock divisor");

        public void ScheduleExpiry(int due, short owner, byte serial) => Calls.Add($"schedule 0 {(uint)due} 7");

        public void CancelExpiry(short owner, byte serial) => Calls.Add($"cancel {(ushort)owner} 7");

        public bool Accepts(short actor, short source, sbyte kind)
        {
            Calls.Add($"accepts {(ushort)actor} {(ushort)source} {(ushort)kind}");
            return accepts;
        }

        public void BeforeRemove(short actor, short kind) => Calls.Add($"before_remove {(ushort)actor} {(ushort)kind}");

        public void Recalculate(short actor) => Calls.Add($"recalculate {(ushort)actor}");

        public void RewriteTimedOwners(short oldHandle, short newHandle) => Calls.Add("rewrite_timed_owners");
    }

    private sealed class ServiceCase
    {
        private readonly JsonElement _case;
        private readonly JsonElement _input;
        private readonly JsonElement _expected;
        private readonly FixtureValues _values;
        private readonly EffectTable _table;
        private readonly Recorder _services;
        private readonly ActorEffects _effects;
        private readonly byte[] _original;
        private readonly Dictionary<string, JsonElement> _pool;
        private readonly HashSet<string> _compared = [];

        public ServiceCase(JsonElement c, FixtureValues values, Dictionary<string, JsonElement> pool)
        {
            (_case, _values, _pool) = (c, values, pool);
            _input = c.GetProperty("input");
            _expected = c.GetProperty("expected").GetProperty("state");
            _table = BuildTable(c, _input, values);
            _original = _table.Bytes.ToArray();
            var grew = HasInput("ds_1e24") && _values.Int(_expected, "ds_1e24") > _values.Int(_input, "ds_1e24");
            _services = new Recorder(HasInput("name_29") ? Int("name_29") : 0, HasInput("ds_9b70") ? (sbyte)Int("ds_9b70") : 0, grew);
            _effects = new ActorEffects(_table, _services);
        }

        public string? Insert() => Run(() =>
        {
            _effects.Insert(Short("actor"), Short("source"), Short("parameter"), (sbyte)Int("effect"), Int("duration"), (byte)Int("flags"));
            return null;
        });

        public string? ApplyChecked() => Run(() =>
        {
            _effects.ApplyChecked(Short("actor"), Short("source"), Short("parameter"), (sbyte)Int("effect"), Int("duration"), (byte)Int("flags"));
            return null;
        });

        public string? RemoveSerial() => Run(() => _effects.RemoveSerial(Short("actor"), (byte)Int("serial")) ? 1 : 0);

        public string? RemoveKind() => Run(() =>
        {
            _effects.RemoveKind(Short("actor"), (byte)Int("effect"));
            return null;
        });

        public string? FindSerial() => Run(() => _table.FindSerial(Short("actor"), (byte)Int("serial")));

        public string? FindKind() => Run(() => _table.FindKind(Short("actor"), (byte)Int("effect")));

        public string? LowerBound() => Run(() => _table.LowerBound(Short("actor")));

        public string? Conditions() => Run(() =>
        {
            var theirs = _values.Bytes(_expected, "condition_bytes");
            var ours = _effects.Conditions(Short("actor")).Bytes;
            // the buffer is also projected as a player_bytes window (DS:4300) whose value is told by its hash
            if (HasExpected("ds_4300"))
            {
                var hash = _pool[_expected.GetProperty("ds_4300").GetProperty("value").GetString()!].GetProperty("sha256").GetString();
                if (Convert.ToHexStringLower(SHA256.HashData(ours)) != hash)
                {
                    return $"conditions {Convert.ToHexString(ours)} differ from the window DS:4300 of the original";
                }
                _compared.Add("ds_4300");
            }
            return ours.SequenceEqual(theirs) ? null : $"conditions {Convert.ToHexString(ours)} (original {Convert.ToHexString(theirs)})";
        });

        /// <param name="call">the C# call: its result (a number to compare with the original's return, null for none, or a string
        /// that is a difference already found)</param>
        private string? Run(Func<object?> call)
        {
            object? result;
            try
            {
                result = call();
            }
            catch (ScriptUnsupportedException e)
            {
                return "not replayable: " + e.Message;
            }
            catch (ScriptFatalException e)
            {
                return "the C# world stopped fatally: " + e.Message;
            }
            var differences = new List<string>();
            switch (result)
            {
                case string difference:
                    differences.Add(difference);
                    break;
                case int returned when _case.GetProperty("expected").GetProperty("return_value") is { ValueKind: JsonValueKind.Number } ret
                    && ret.GetInt64() != returned:
                    differences.Add($"return {returned} (original {ret.GetInt64()})");
                    break;
            }
            Compare(differences, out var servicesWrote);
            if (differences.Count > 0)
            {
                return string.Join("; ", differences.Take(6));
            }
            return servicesWrote.Count == 0 ? null
                : $"partial: the list, the count and the {_services.Calls.Count} service calls match; not compared, written by the services: {string.Join(", ", servicesWrote)}";
        }

        private void Compare(List<string> differences, out List<string> servicesWrote)
        {
            servicesWrote = [];
            if (HasInput("ds_1e24") && _table.Count != _values.Int(_expected, "ds_1e24"))
            {
                differences.Add($"count {_table.Count} (original {_values.Int(_expected, "ds_1e24")})");
            }
            // the list: the input's bytes with the original's windows laid over them
            var theirs = (byte[])_original.Clone();
            foreach (var (name, offset, type, _) in Windows(_case).Where(w => _expected.TryGetProperty(w.Name, out _)))
            {
                Write(theirs, offset, type, _values.Ints(_expected, name));
            }
            var at = _table.Bytes.ToArray().Zip(theirs).Select((p, i) => (p, i)).FirstOrDefault(x => x.p.First != x.p.Second);
            if (at.p != default)
            {
                differences.Add($"effect byte {at.i} (record {at.i / EffectTable.RecordSize} +{at.i % EffectTable.RecordSize}) = {at.p.First} (original {at.p.Second})");
            }
            var calls = OriginalCalls();
            if (!calls.SequenceEqual(_services.Calls))
            {
                differences.Add($"service calls [{string.Join("; ", _services.Calls)}] (original [{string.Join("; ", calls)}])");
            }
            foreach (var cell in _expected.EnumerateObject().Select(p => p.Name))
            {
                if (cell is "ds_1e24" or "condition_bytes" || _compared.Contains(cell) || EffectWindow().IsMatch(cell) || Frame().IsMatch(cell) || !HasInput(cell)
                    || _input.GetProperty(cell).GetRawText() == _expected.GetProperty(cell).GetRawText())
                {
                    continue;
                }
                // a cell the C# does not model changed: only the services the C# called out to could have written it
                if (_services.Calls.Count > 0)
                {
                    servicesWrote.Add(cell);
                }
                else
                {
                    differences.Add($"{cell} changed in the original and is not modelled");
                }
            }
        }

        /// <summary>The calls of the original that cross into the services (its other calls are the list's own helpers).</summary>
        private List<string> OriginalCalls()
        {
            var calls = new List<string>();
            foreach (var call in _case.GetProperty("expected").GetProperty("calls").EnumerateArray())
            {
                var args = call[1].EnumerateArray().Select(a => a.GetInt64()).ToArray();
                var text = call[0].GetString() switch
                {
                    "o181:66f" => $"before_remove {args[0]} {args[1]}",
                    "o183:2bb8" => $"recalculate {args[0]}",
                    "res:2267c" => $"cancel {args[0]} {args[1]}",
                    "o181:3c0" => $"accepts {args[0]} {args[1]} {args[2]}",
                    "res:2287d" => $"schedule {args[0]} {(uint)(args[1] | args[2] << 16)} {args[3]}",
                    _ => null,
                };
                if (text is not null)
                {
                    calls.Add(text);
                }
            }
            return calls;
        }

        private bool HasInput(string name) => _input.TryGetProperty(name, out _);

        private bool HasExpected(string name) => _expected.TryGetProperty(name, out _);

        private int Int(string name) => _values.Int(_input, name);

        private short Short(string name) => (short)Int(name);
    }

    /// <summary>A Request dispatcher case (exe 0x7FF30): the catalog, the object cells and the effect list it recorded.</summary>
    private sealed class RequestCase
    {
        private readonly JsonElement _case;
        private readonly JsonElement _input;
        private readonly JsonElement _expected;
        private readonly FixtureValues _values;
        private readonly ObjectLayout _layout;
        private readonly (string Name, int Kind, int Index, int Field)[] _cells;
        private readonly ObjectStore _store;
        private readonly GameWorld _world;

        public RequestCase(JsonElement c, FixtureValues values, ObjectLayout layout)
        {
            (_case, _values, _layout) = (c, values, layout);
            _input = c.GetProperty("input");
            _expected = c.GetProperty("expected").GetProperty("state");
            var catalog = _values.Bytes(_input, "object_catalog");
            _cells = [.. c.GetProperty("object_cells").EnumerateArray().Select(x => (Name: x.GetProperty("name").GetString()!,
                Kind: x.GetProperty("kind").GetInt32(), Index: x.GetProperty("index").GetInt32(), Field: x.GetProperty("field").GetInt32()))];
            var pools = new byte[]?[ObjectLayout.Kinds];
            for (var kind = 1; kind <= ObjectLayout.Kinds; kind++)
            {
                var highest = _cells.Where(x => x.Kind == kind).Select(x => x.Index)
                    .Concat(Enumerable.Range(0, catalog.Length / 3).Where(h => catalog[h * 3] == kind)
                        .Select(h => (int)BinaryPrimitives.ReadInt16LittleEndian(catalog.AsSpan(h * 3 + 1))))
                    .Where(i => i is >= 0 and < 4096).DefaultIfEmpty(0).Max();
                pools[kind - 1] = new byte[(highest + 1) * _layout.Stride((ObjectKind)kind)];
            }
            _store = new ObjectStore(_layout, catalog, pools);
            foreach (var (name, kind, index, field) in _cells.Where(x => _input.TryGetProperty(x.Name, out _)))
            {
                var offset = _layout.Offset((ObjectKind)kind, field);
                if (offset >= 0)
                {
                    var at = pools[kind - 1].AsSpan(index * _layout.Stride((ObjectKind)kind) + offset);
                    var width = ObjectLayout.Width(_layout.Type(field));
                    var value = _values.Ints(_input, name)[0];
                    for (var b = 0; b < width; b++)
                    {
                        at[b] = (byte)(value >> (8 * b));
                    }
                }
            }
            if (_input.TryGetProperty("field_format", out _))
            {
                _store.LastType = (byte)_values.Int(_input, "field_format");
            }
            if (_input.TryGetProperty("field_state", out _))
            {
                var state = _values.Bytes(_input, "field_state");
                _store.LastError = BinaryPrimitives.ReadInt16LittleEndian(state.AsSpan(8));
                _store.LastField = FieldAt(BinaryPrimitives.ReadUInt32LittleEndian(state));
            }
            var effects = new ActorEffects(BuildTable(c, _input, values), UnportedEffectServices.Instance);
            _world = new GameWorld(_store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(),
                new TriggerTable(0), new NoWorld()) { Effects = effects };
        }

        public string? Run()
        {
            int returned;
            try
            {
                returned = _world.Request(_values.Int(_input, "kind"), _values.Int(_input, "selector"), _values.Int(_input, "a"),
                    _values.Int(_input, "b"));
            }
            catch (Exception e) when (e is ScriptUnsupportedException or NotSupportedException)
            {
                return "not replayable: " + e.Message;
            }
            catch (ScriptFatalException e)
            {
                return "the C# world stopped fatally: " + e.Message;
            }
            var differences = new List<string>();
            if (_case.GetProperty("expected").GetProperty("return_value") is { ValueKind: JsonValueKind.Number } ret && ret.GetInt64() != returned)
            {
                differences.Add($"return {returned} (original {ret.GetInt64()})");
            }
            foreach (var (name, kind, index, field) in _cells.Where(x => _expected.TryGetProperty(x.Name, out _)))
            {
                var offset = _layout.Offset((ObjectKind)kind, field);
                var theirs = _values.Ints(_expected, name)[0];
                // a field the kind lacks cannot be modelled: it must not have changed
                var ours = offset < 0 ? _values.Ints(_input, name)[0]
                    : Read(_store.Pool((ObjectKind)kind)!.AsSpan(index * _layout.Stride((ObjectKind)kind) + offset),
                        ObjectLayout.Width(_layout.Type(field)));
                if (ours != theirs)
                {
                    differences.Add($"{name} = {ours} (original {theirs})");
                }
            }
            if (_expected.TryGetProperty("field_format", out _) && _store.LastType != _values.Int(_expected, "field_format"))
            {
                differences.Add($"field_format {_store.LastType} (original {_values.Int(_expected, "field_format")})");
            }
            if (_expected.TryGetProperty("field_state", out _))
            {
                var state = _values.Bytes(_expected, "field_state");
                var input = _values.Bytes(_input, "field_state");
                if (_store.LastError != BinaryPrimitives.ReadInt16LittleEndian(state.AsSpan(8)))
                {
                    differences.Add($"field error {_store.LastError} (original {BinaryPrimitives.ReadInt16LittleEndian(state.AsSpan(8))})");
                }
                if (FieldAt(BinaryPrimitives.ReadUInt32LittleEndian(state)) != _store.LastField)
                {
                    differences.Add("the last field accessed differs");
                }
                if (!state.AsSpan(4, 4).SequenceEqual(input.AsSpan(4, 4)))
                {
                    differences.Add("DS:42CC changed in the original");
                }
            }
            foreach (var cell in _expected.EnumerateObject().Select(p => p.Name))
            {
                if (_cells.Any(x => x.Name == cell) || RecordCell().IsMatch(cell) || cell is "field_format" or "field_state" || Frame().IsMatch(cell)
                    || !_input.TryGetProperty(cell, out var before) || before.GetRawText() == _expected.GetProperty(cell).GetRawText())
                {
                    continue;
                }
                differences.Add($"{cell} changed in the original and is not modelled");
            }
            return differences.Count == 0 ? null : string.Join("; ", differences.Take(6));
        }

        private static long Read(ReadOnlySpan<byte> at, int width) => width switch
        {
            1 => (sbyte)at[0],
            2 => BinaryPrimitives.ReadInt16LittleEndian(at),
            _ => BinaryPrimitives.ReadInt32LittleEndian(at),
        };

        /// <summary>A far pointer into a pool as (kind, record, offset), or null when it points elsewhere.</summary>
        private (ObjectKind, int, int)? FieldAt(long far)
        {
            if (far == 0 || !Enumerable.Range(1, ObjectLayout.Kinds).All(k => _input.TryGetProperty($"pool_{k}_pointer", out _)))
            {
                return null;
            }
            var at = FixtureValues.Linear(far);
            var (kind, start) = Enumerable.Range(1, ObjectLayout.Kinds)
                .Select(k => (Kind: k, Start: FixtureValues.Linear(_values.Ints(_input, $"pool_{k}_pointer")[0])))
                .Where(p => p.Start <= at).OrderByDescending(p => p.Start).FirstOrDefault();
            if (kind == 0 || at - start >= 0x10000)
            {
                return null;
            }
            var stride = _layout.Stride((ObjectKind)kind);
            return ((ObjectKind)kind, (at - start) / stride, (at - start) % stride);
        }
    }
}
