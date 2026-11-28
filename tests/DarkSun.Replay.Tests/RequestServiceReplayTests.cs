using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using Xunit.Abstractions;
using static DarkSun.Replay.Tests.CaseStore;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the original's captured Request services (oracle/contracts/requests, the maintainers' notes (not published)): the music
/// track select (exe 0x3B5A0), the input control mode (0x1F089), the animation command select (0x25690), the view centering
/// (0x1E7EF), the view create-animate-remove (0x82ABE), the portal state (0x62D43), and the Request handler (0x7FF30) for
/// the kinds these services answer (2, 5, 15, 16, 17). Each complete case rebuilds the world the case recorded, repeats the call
/// and compares every projected cell. A cell the C# does not model must be unchanged by the original too; a cell the C# changed
/// must be one the case projects. A case whose original also changed state the C# does not model (the animation resource cache,
/// the engine slices of the update pass), or whose C# run needed the host's answer, is reported as not replayable, never as passing.
/// </summary>
public sealed partial class RequestServiceReplayTests(ITestOutputHelper output)
{
    private static readonly int[] RequestKinds = [2, 5, 15, 16, 17];

    [GeneratedRegex(@"^actor_(\d+)_(.+)$")]
    private static partial Regex ActorKey();

    [GeneratedRegex("^name_[0-9a-f]{2}$")]
    private static partial Regex NameKey();

    [GeneratedRegex(@"^record_(\d+)_(\d+)_field_(\d+)$")]
    private static partial Regex RecordKey();

    [GeneratedRegex("^engine_slice_([0-9a-f]+)$")]
    private static partial Regex SliceKey();

    [Fact]
    public void RequestServicesReplayToTheOriginalsState()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var archive = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF")));
        var library = new ScriptLibrary(archive);
        var layout = library.ReadObjectLayout();
        var root = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "requests");
        var pool = FixtureValues.Pool(Path.Combine(root, "values.json"));
        var values = new FixtureValues(pool, library);
        var failures = new List<string>();
        var passed = new Dictionary<string, int>();
        foreach (var (function, run) in new (string, Func<Case, string?>)[]
        {
            ("3b5a0", c => c.Call(w => w.Engine.Music.Driver.SelectTrack(c.Arg("track")))),
            ("1fb12", c => c.Call(w => w.Engine.Music.Play(c.Arg("sound")))),
            ("1f089", c => c.Call(w => w.Engine.Input.Apply((short)c.Arg("mode")))),
            ("25690", c => c.Call(w => w.Engine.Animations.SetCommand(c.Arg("actor"), (byte)c.Arg("command")))),
            ("1e7ef", c => c.Call(w => w.Engine.View.CenterOn(c.Arg("actor"), c.Arg("redraw")))),
            ("82abe", c => c.Call(w => w.Engine.View.CreateAnimateRemove(c.Arg("template"), c.Arg("pixel_x"), c.Arg("pixel_y"), c.Arg("force")))),
            ("62d43", c => c.Call(w => w.Engine.Portals.SetState(w.Map, c.Arg("actor"), (byte)c.Arg("state"), (short)c.Arg("force")))),
            ("7ff30", c => c.Request()),
        })
        {
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "cases", function + ".json")));
            var counts = new SortedDictionary<string, (int Ok, int Bad, int Unsupported)>();
            foreach (var c in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                var group = function;
                if (function == "7ff30")
                {
                    var kind = values.Int(c.GetProperty("input"), "kind");
                    if (!RequestKinds.Contains(kind))
                    {
                        continue;
                    }
                    group = $"7ff30 kind {kind:00}";
                }
                var id = $"{group} case {c.GetProperty("id").GetString()}";
                counts.TryGetValue(group, out var tally);
                if (!c.GetProperty("complete").GetBoolean())
                {
                    counts[group] = (tally.Ok, tally.Bad, tally.Unsupported + 1);
                    output.WriteLine($"{id}: not replayable, the capture is incomplete (status {c.GetProperty("status").GetString()})");
                    continue;
                }
                string? outcome;
                try
                {
                    outcome = run(new Case(c, pool, values, layout));
                }
                catch (NotSupportedException e)
                {
                    outcome = "not replayable: " + e.Message;
                }
                if (outcome is null)
                {
                    counts[group] = (tally.Ok + 1, tally.Bad, tally.Unsupported);
                }
                else if (outcome.StartsWith("not replayable", StringComparison.Ordinal))
                {
                    counts[group] = (tally.Ok, tally.Bad, tally.Unsupported + 1);
                    output.WriteLine($"{id}: {outcome}");
                }
                else
                {
                    counts[group] = (tally.Ok, tally.Bad + 1, tally.Unsupported);
                    failures.Add($"{id}: {outcome}");
                }
            }
            foreach (var (group, tally) in counts)
            {
                output.WriteLine($"{group}: {tally.Ok} pass, {tally.Bad} fail, {tally.Unsupported} not replayable");
                passed[group] = tally.Ok;
            }
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(30)));
        Assert.True(passed["3b5a0"] >= 5, $"only {passed["3b5a0"]} music select cases replayed");
        Assert.True(passed["1f089"] >= 20, $"only {passed["1f089"]} control mode cases replayed");
        Assert.True(passed["25690"] >= 20, $"only {passed["25690"]} animation command cases replayed");
        Assert.True(passed["1e7ef"] >= 1 && passed["82abe"] >= 1, "the view cases did not replay");
        Assert.True(passed["7ff30 kind 15"] >= 1 && passed["7ff30 kind 16"] >= 2 && passed["7ff30 kind 17"] >= 1, "too few Request 15, 16 and 17 cases replayed");
    }

    /// <summary>One piece of engine state the services keep, under the name the cases project it by.</summary>
    /// <param name="ScalarBytes">how many low bytes a scalar projection of the cell covers (0: all of them)</param>
    private sealed record Cell(string Name, int Bytes, Func<long> Get, Action<long> Set, int ScalarBytes = 0)
    {
        public static long Mask(int bytes) => bytes >= 8 ? -1 : (1L << (8 * bytes)) - 1;
    }

    /// <summary>The host's answers, taken from the case where the C# has no model of them, and a record of when they were needed.</summary>
    private sealed class PinnedHost(Case owner) : IRequestHost
    {
        public bool CursorOverrideActive() => false;

        public int CursorOverrideResource() => 0;

        public void ReleaseOverlayBuffer() => owner.Boundary("the overlay buffer free");

        public void SetCursor(int resource, bool service) => owner.Boundary("the cursor selection");

        public short LoadAnimation(int resource)
        {
            owner.Boundary("the animation resource cache (sub_2F930)");
            return owner.LoadedAnimation(resource);
        }

        public ushort AnimationSelector(int slot, int entry)
        {
            owner.Boundary("the animation selector table (DS:57CC)");
            return owner.SelectedCommand(slot);
        }

        public int ResolveItemTemplate(int actor)
        {
            owner.Boundary("the item template loader (sub_7CA20)");
            return 0;
        }

        public int CreateView(int template, int x, int y)
        {
            owner.Boundary("creating a visible object (sub_2E48A)");
            return -1;
        }

        public void RedrawView() => owner.Boundary("the view redraw");

        public void AnimateView(int actor) => owner.Boundary("the animation update pass");

        public void ReleaseView() => owner.Boundary("the display unlock");

        public int CreateReplacement(int template, int x, int y, int z, int visibleClass, int flags)
        {
            owner.Boundary("replacing a visible object");
            return -1;
        }
    }

    /// <summary>The world as the case recorded it.</summary>
    private sealed class Case
    {
        private readonly JsonElement _case;
        private readonly JsonElement _input;
        private readonly JsonElement _expected;
        private readonly Dictionary<string, JsonElement> _pool;
        private readonly FixtureValues _values;
        private readonly ObjectLayout _layout;
        private readonly (string Name, int Kind, int Index, int Field)[] _objectCells;
        private readonly byte[] _actorRecords = new byte[ActorTable.Capacity * ActorTable.RecordSize];
        private readonly WorldRegisters _registers = new();
        private readonly ObjectStore _store;
        private readonly GameWorld _world;
        private readonly Dictionary<string, Cell> _cells = [];
        private readonly HashSet<string> _boundaries = [];
        private readonly int _mapBase = -1;

        public Case(JsonElement c, Dictionary<string, JsonElement> pool, FixtureValues values, ObjectLayout layout)
        {
            (_case, _pool, _values, _layout) = (c, pool, values, layout);
            _input = c.GetProperty("input");
            _expected = c.GetProperty("expected").GetProperty("state");
            var listed = ObjectCells(c);
            // the dynamic record cells (external ids and the like) are inputs too, though not all are in object_cells
            _objectCells = [.. listed.Concat(_input.EnumerateObject().Select(p => RecordKey().Match(p.Name))
                .Where(m => m.Success && !listed.Any(l => l.Name == m.Value))
                .Select(m => (m.Value, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                    int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture))))];
            _store = CaseStore.Build(_input, values, layout, _objectCells);
            foreach (var p in _input.EnumerateObject())
            {
                if (NameKey().IsMatch(p.Name))
                {
                    _registers.Write(Convert.ToInt32(p.Name[5..], 16), Int(p.Name));
                }
                else if (ActorKey().Match(p.Name) is { Success: true } a && ActorFields.TryGetValue(a.Groups[2].Value, out var f))
                {
                    Write(_actorRecords.AsSpan(int.Parse(a.Groups[1].Value, CultureInfo.InvariantCulture) * ActorTable.RecordSize + f.Offset), f.Width, Long(p.Name));
                }
            }
            if (HasInput("field_format"))
            {
                _store.LastType = (byte)Int("field_format");
            }
            if (HasInput("field_state"))
            {
                var state = Bytes(_input, "field_state");
                _store.LastError = BinaryPrimitives.ReadInt16LittleEndian(state.AsSpan(8));
                _store.LastField = CaseStore.FieldAt(BinaryPrimitives.ReadUInt32LittleEndian(state), _input, _values, _layout);
            }
            var actors = new ActorTable(_actorRecords);
            _world = new GameWorld(_store, actors, _registers, new TriggerTable(0), new LoggedScriptWorld(_ => { }))
            {
                Engine = new EngineServices(_store, actors, new PinnedHost(this)),
            };
            if (HasInput("ds_0556"))
            {
                _mapBase = FixtureValues.Linear(Pack(Ints(_input, "ds_0556")));
                _world.Map = new RegionGrid(new byte[RegionGrid.Cells]);
            }
            DefineCells();
            foreach (var cell in _cells.Values.Where(x => HasInput(x.Name)))
            {
                var values2 = Ints(_input, cell.Name);
                cell.Set(_input.GetProperty(cell.Name).ValueKind == JsonValueKind.Number ? values2[0] : Pack(values2));
            }
            foreach (var p in _input.EnumerateObject().Where(p => SliceKey().IsMatch(p.Name)))
            {
                SetMap(p.Name);
            }
        }

        public int Arg(string name) => Int(name);

        /// <summary>Records that the C# needed the host for something it has no model of.</summary>
        public void Boundary(string what) => _boundaries.Add(what);

        /// <summary>The animation cache slot the original left in the actor whose deferred animation named this resource.</summary>
        public short LoadedAnimation(int resource)
        {
            foreach (var p in _expected.EnumerateObject())
            {
                if (ActorKey().Match(p.Name) is { Success: true } a && a.Groups[2].Value == "animation" && HasInput(p.Name) && Long(p.Name) == -resource)
                {
                    return (short)Long(_expected, p.Name);
                }
            }
            return (short)-resource;
        }

        /// <summary>The command the original selected for the actor whose animation is this cache slot.</summary>
        public ushort SelectedCommand(int slot)
        {
            foreach (var p in _expected.EnumerateObject())
            {
                if (ActorKey().Match(p.Name) is { Success: true } a && a.Groups[2].Value == "animation" && Long(_expected, p.Name) == slot
                    && _expected.TryGetProperty($"actor_{a.Groups[1].Value}_animation_frame", out _))
                {
                    return (ushort)Long(_expected, $"actor_{a.Groups[1].Value}_animation_frame");
                }
            }
            return 0;
        }

        /// <summary>A service called with the case's arguments.</summary>
        public string? Call(Action<GameWorld> action) => Run(() => action(_world), returned: null);

        /// <summary>The Request handler (exe 0x7FF30) with the case's four arguments.</summary>
        public string? Request()
        {
            var returned = 0;
            return Run(() => returned = _world.Request(Int("kind"), Int("selector"), Int("a"), Int("b")), () => returned);
        }

        private string? Run(Action call, Func<int>? returned)
        {
            var before = Snapshot();
            try
            {
                call();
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
            if (returned is not null && _case.GetProperty("expected").GetProperty("return_value") is { ValueKind: JsonValueKind.Number } ret
                && (ushort)ret.GetInt64() != (ushort)returned())
            {
                differences.Add($"return {(ushort)returned()} (original {ret.GetInt64()})");
            }
            var unmodelled = Compare(differences);
            CheckWrites(differences, before);
            if (differences.Count > 0)
            {
                return string.Join("; ", differences.Take(6));
            }
            if (unmodelled.Count > 0)
            {
                return $"not replayable: the original also changed state the C# does not model ({string.Join(", ", unmodelled.Take(8))}{(unmodelled.Count > 8 ? ", ..." : "")}); " +
                    "every modelled cell agrees" + (_boundaries.Count > 0 ? $"; host answers taken from the case: {string.Join(", ", _boundaries)}" : "");
            }
            return _boundaries.Count > 0 ? $"not replayable: the C# needed the host for {string.Join(", ", _boundaries)}" : null;
        }

        /// <summary>Compares the projected cells the C# models; returns the names of the projected cells it does not model that the original changed.</summary>
        private List<string> Compare(List<string> differences)
        {
            var unmodelled = new List<string>();
            foreach (var p in _expected.EnumerateObject())
            {
                var name = p.Name;
                if (_cells.TryGetValue(name, out var cell))
                {
                    var theirs = Ints(_expected, name);
                    var scalar = p.Value.ValueKind == JsonValueKind.Number;
                    var bytes = scalar ? (cell.ScalarBytes == 0 ? cell.Bytes : cell.ScalarBytes) : theirs.Length;
                    Check(differences, name, cell.Get() & Cell.Mask(bytes), (scalar ? theirs[0] : Pack(theirs)) & Cell.Mask(bytes));
                }
                else if (NameKey().IsMatch(name))
                {
                    Check(differences, name, _registers.Read(Convert.ToInt32(name[5..], 16)), Long(_expected, name));
                }
                else if (ActorKey().Match(name) is { Success: true } a && ActorFields.TryGetValue(a.Groups[2].Value, out var af))
                {
                    var at = int.Parse(a.Groups[1].Value, CultureInfo.InvariantCulture) * ActorTable.RecordSize + af.Offset;
                    Check(differences, name, Read(_actorRecords.AsSpan(at), af.Width, af.Signed), Long(_expected, name));
                }
                else if (_objectCells.FirstOrDefault(x => x.Name == name) is { Name: not null } o)
                {
                    var offset = _layout.Offset((ObjectKind)o.Kind, o.Field);
                    if (offset < 0)
                    {
                        NoteIfChanged(unmodelled, name);
                        continue;
                    }
                    var width = ObjectLayout.Width(_layout.Type(o.Field));
                    var at = _store.Pool((ObjectKind)o.Kind)!.AsSpan(o.Index * _layout.Stride((ObjectKind)o.Kind) + offset);
                    Check(differences, name, Read(at, width, signed: false), Long(_expected, name) & Cell.Mask(width));
                }
                else if (SliceKey().IsMatch(name) && MapRange(name, _expected) is { } range)
                {
                    var theirs = Ints(_expected, name);
                    for (var i = 0; i < range.Count; i++)
                    {
                        Check(differences, $"{name}[{i}] (map cell {(range.First + i) % RegionGrid.Width},{(range.First + i) / RegionGrid.Width})",
                            _world.Map!.Bytes[range.First + i], theirs[i] & 0xFF);
                    }
                }
                else if (name == "field_format")
                {
                    Check(differences, name, _store.LastType, Long(_expected, name));
                }
                else if (name == "field_state")
                {
                    var state = Bytes(_expected, name);
                    Check(differences, "field error DS:42D0", _store.LastError, BinaryPrimitives.ReadInt16LittleEndian(state.AsSpan(8)));
                    var theirs = CaseStore.FieldAt(BinaryPrimitives.ReadUInt32LittleEndian(state), _input, _values, _layout);
                    if (theirs != _store.LastField)
                    {
                        differences.Add($"last field {_store.LastField} (original {theirs})");
                    }
                    if (!state.AsSpan(4, 4).SequenceEqual(Bytes(_input, name).AsSpan(4, 4)))
                    {
                        unmodelled.Add("DS:42CC");
                    }
                }
                else
                {
                    NoteIfChanged(unmodelled, name);
                }
            }
            return unmodelled;
        }

        private void NoteIfChanged(List<string> unmodelled, string name)
        {
            if (HasInput(name) && !Unchanged(name))
            {
                unmodelled.Add(name);
            }
        }

        /// <summary>The C# may change only what the case projects: every changed modelled cell, actor field, map cell and object byte must be one it names.</summary>
        private void CheckWrites(List<string> differences, (Dictionary<string, long> Cells, byte[] Actors, byte[] Map, byte[][] Pools) before)
        {
            foreach (var (name, cell) in _cells.Where(x => before.Cells[x.Key] != x.Value.Get() && !_expected.TryGetProperty(x.Key, out _)))
            {
                differences.Add($"the C# changed {name} to {cell.Get()}, which the case does not project");
            }
            for (var actor = 0; actor < ActorTable.Capacity; actor++)
            {
                var at = actor * ActorTable.RecordSize;
                if (_actorRecords.AsSpan(at, ActorTable.RecordSize).SequenceEqual(before.Actors.AsSpan(at, ActorTable.RecordSize)))
                {
                    continue;
                }
                foreach (var (field, f) in ActorFields.Where(x => !_actorRecords.AsSpan(at + x.Value.Offset, x.Value.Width)
                    .SequenceEqual(before.Actors.AsSpan(at + x.Value.Offset, x.Value.Width))))
                {
                    if (!_expected.TryGetProperty($"actor_{actor}_{field}", out _))
                    {
                        differences.Add($"the C# changed actor_{actor}_{field}, which the case does not project");
                    }
                }
            }
            if (_world.Map is { } map)
            {
                for (var i = 0; i < RegionGrid.Cells; i++)
                {
                    if (map.Bytes[i] != before.Map[i] && !MapProjected(i))
                    {
                        differences.Add($"the C# changed map cell {i % RegionGrid.Width},{i / RegionGrid.Width}, which the case does not project");
                    }
                }
            }
            for (var kind = 1; kind <= ObjectLayout.Kinds; kind++)
            {
                var pool = _store.Pool((ObjectKind)kind)!;
                for (var i = 0; i < pool.Length; i++)
                {
                    if (pool[i] != before.Pools[kind - 1][i] && !ObjectByteProjected(kind, i))
                    {
                        differences.Add($"the C# changed byte {i} of a kind {kind} record, which the case does not project");
                        break;
                    }
                }
            }
        }

        private bool ObjectByteProjected(int kind, int at)
        {
            var stride = _layout.Stride((ObjectKind)kind);
            return _objectCells.Any(x => x.Kind == kind && x.Index == at / stride && _expected.TryGetProperty(x.Name, out _)
                && _layout.Offset((ObjectKind)kind, x.Field) is var offset and >= 0
                && at % stride >= offset && at % stride < offset + ObjectLayout.Width(_layout.Type(x.Field)));
        }

        private bool MapProjected(int cell) => _expected.EnumerateObject().Any(p => SliceKey().IsMatch(p.Name) && MapRange(p.Name, _expected) is { } r
            && cell >= r.First && cell < r.First + r.Count);

        private (Dictionary<string, long> Cells, byte[] Actors, byte[] Map, byte[][] Pools) Snapshot() =>
            (_cells.ToDictionary(x => x.Key, x => x.Value.Get()), (byte[])_actorRecords.Clone(), _world.Map is { } map ? map.Bytes.ToArray() : [],
                [.. Enumerable.Range(1, ObjectLayout.Kinds).Select(k => (byte[])_store.Pool((ObjectKind)k)!.Clone())]);

        /// <summary>The live map cells an engine slice covers, when it lies in the map the case recorded.</summary>
        private (int First, int Count)? MapRange(string name, JsonElement state)
        {
            var linear = Convert.ToInt32(name["engine_slice_".Length..], 16);
            var count = state.GetProperty(name) is { ValueKind: JsonValueKind.Object } v ? _pool[v.GetProperty("value").GetString()!].GetProperty("length").GetInt32() : 1;
            return _mapBase >= 0 && linear >= _mapBase && linear + count <= _mapBase + RegionGrid.Cells ? (linear - _mapBase, count) : null;
        }

        private void SetMap(string name)
        {
            if (MapRange(name, _input) is { } range)
            {
                var bytes = Ints(_input, name);
                var all = _world.Map!.Bytes.ToArray();
                for (var i = 0; i < range.Count; i++)
                {
                    all[range.First + i] = (byte)bytes[i];
                }
                _world.Map = new RegionGrid(all);
            }
        }

        private static long Pack(long[] bytes) => bytes.Select((b, i) => (b & 0xFF) << (8 * i)).Sum();

        /// <summary>The cells the services keep, by the names the cases project them as.</summary>
        private void DefineCells()
        {
            var engine = _world.Engine;
            Add(new("ds_0d9a", 1, () => engine.Music.RequestedTrack, v => engine.Music.RequestedTrack = (byte)v));
            Add(new("ds_1162", 2, () => engine.Music.Enabled ? 1 : 0, v => engine.Music.Enabled = (ushort)v != 0));
            Add(new("ds_1671", 2, () => (ushort)engine.Music.OpcodeSound, v => engine.Music.OpcodeSound = (short)v));
            Add(new("audio_02b4", 2, () => (ushort)engine.Music.Driver.DeviceState, v => engine.Music.Driver.DeviceState = (short)v));
            Add(new("ds_3d75", 1, () => engine.Music.Driver.Transition, v => engine.Music.Driver.Transition = (byte)v));
            Add(new("ds_a37e", 1, () => engine.Music.Driver.QueuedTrack, v => engine.Music.Driver.QueuedTrack = (byte)v));
            Add(new("audio_02c8", 1, () => engine.Music.Driver.QueuedTrack, _ => { }));
            Add(new("ds_a3fd", 1, () => engine.Music.Driver.QueuePending, v => engine.Music.Driver.QueuePending = (byte)v));
            Add(new("audio_02c7", 1, () => engine.Music.Driver.QueueStarted, v => engine.Music.Driver.QueueStarted = (byte)v));
            Add(new("ds_11b8", 2, () => (ushort)engine.Input.UpdateMode, v => engine.Input.UpdateMode = (short)v));
            Add(new("ds_4c25", 2, () => (ushort)engine.Input.ControlMode, v => engine.Input.ControlMode = (short)v));
            Add(new("ds_497e", 2, () => (ushort)engine.Input.CursorResource, v => engine.Input.CursorResource = (short)v));
            Add(new("ds_4979", 2, () => (ushort)engine.Input.CursorSource, v => engine.Input.CursorSource = (short)v));
            Add(new("ds_942d", 2, () => engine.Input.OverlayReleased ? 1 : 0, v => engine.Input.OverlayReleased = (ushort)v != 0));
            Add(new("ds_1178", 4, () => (ushort)engine.View.X | ((long)(ushort)engine.View.Y << 16),
                v => (engine.View.X, engine.View.Y) = ((short)v, (short)(v >> 16)), ScalarBytes: 2));
            Add(new("ds_11b6", 2, () => (ushort)engine.View.Pending, v => engine.View.Pending = (short)v));
            Add(new("ds_2f46", 2, () => (ushort)engine.View.ScrollStep, v => engine.View.ScrollStep = (short)v));
            Add(new("ds_1f80", 4, () => (engine.Animations.CommandsEnabled ? 1L : 0) | (engine.Animations.ResourcesEnabled ? 1L << 16 : 0),
                v => (engine.Animations.CommandsEnabled, engine.Animations.ResourcesEnabled) = ((ushort)v != 0, (ushort)(v >> 16) != 0), ScalarBytes: 2));
            Add(new("ds_1f82", 2, () => engine.Animations.ResourcesEnabled ? 1 : 0, v => engine.Animations.ResourcesEnabled = (ushort)v != 0));
            Add(new("ds_11d6", 4, () => engine.Animations.Clock, v => engine.Animations.Clock = (uint)v));
            Add(new("ds_0bc9", 2, () => engine.Portals.SceneActive ? 1 : 0, v => engine.Portals.SceneActive = (ushort)v == 1));
        }

        private void Add(Cell cell) => _cells[cell.Name] = cell;

        private static void Check(List<string> differences, string what, long ours, long theirs)
        {
            if (ours != theirs)
            {
                differences.Add($"{what} = {ours} (original {theirs})");
            }
        }

        /// <summary>A projected value; bytes copied from the player's files cannot be rebuilt here.</summary>
        private long[] Ints(JsonElement state, string name)
        {
            if (state.GetProperty(name) is { ValueKind: JsonValueKind.Object } v && _pool[v.GetProperty("value").GetString()!] is var entry
                && entry.GetProperty("kind").GetString() == "player_bytes")
            {
                if (entry.GetProperty("slices").GetArrayLength() > 0)
                {
                    throw new NotSupportedException($"{name} holds bytes of the player's files");
                }
                var array = new long[entry.GetProperty("length").GetInt32()];
                foreach (var pair in entry.GetProperty("set").EnumerateArray())
                {
                    array[pair[0].GetInt32()] = pair[1].GetInt64();
                }
                return array;
            }
            return _values.Ints(state, name);
        }

        private byte[] Bytes(JsonElement state, string name) => [.. Ints(state, name).Select(x => (byte)x)];

        /// <summary>Whether a projected cell has the same value in the input and in the original's result (files' bytes compare by their result hash).</summary>
        private bool Unchanged(string name)
        {
            if (_input.GetProperty(name) is { ValueKind: JsonValueKind.Object } a && _expected.GetProperty(name) is { ValueKind: JsonValueKind.Object } b
                && _pool[a.GetProperty("value").GetString()!] is var before && _pool[b.GetProperty("value").GetString()!] is var after
                && before.GetProperty("kind").GetString() == "player_bytes" && after.GetProperty("kind").GetString() == "player_bytes")
            {
                return before.GetProperty("sha256").GetString() == after.GetProperty("sha256").GetString();
            }
            try
            {
                return Ints(_input, name).SequenceEqual(Ints(_expected, name));
            }
            catch (NotSupportedException)
            {
                // one side holds bytes of the player's files and the other does not: the cell is treated as changed
                return false;
            }
        }

        private bool HasInput(string name) => _input.TryGetProperty(name, out _);

        private int Int(string name) => _values.Int(_input, name);

        private long Long(string name) => Ints(_input, name)[0];

        private long Long(JsonElement state, string name) => Ints(state, name)[0];
    }
}
