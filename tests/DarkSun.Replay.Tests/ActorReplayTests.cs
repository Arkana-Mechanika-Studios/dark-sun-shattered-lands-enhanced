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
/// Replays the original's captured actor-order calls (oracle/contracts/actors, runtime_triggers; schema
/// dsun.object-world-fixtures.v1, the maintainers' notes (not published)): the order script writer (exe 0x1F9F4), the order-slot
/// resolver (exe 0x21BDE), the ClearVisibility and NoOrdersList handlers (exe 0xACE5, 0xBA26), and the idle and visibility
/// callbacks (exe 0x20D37, 0x20DB4). Each complete case builds the world the case records (orders, catalog, actors, visible
/// owners, free lists, names, object ids), repeats the call, and compares every cell the case projects. A cell the C# does not
/// model must be unchanged by the original too; one that changed without being modelled is a failure. A case that needs
/// what the C# does not have (the effect lists, the line-of-sight walk, an incomplete capture) is reported as not replayable.
/// </summary>
public sealed partial class ActorReplayTests(ITestOutputHelper output)
{
    /// <summary>The order record's fields (shared with the lockstep host: <see cref="WorldFieldTables"/>).</summary>
    private static readonly (string Name, int Offset, int Width, bool Signed)[] OrderFields = WorldFieldTables.OrderFields;

    [GeneratedRegex(@"^actor_(\d+)_(.+)$")]
    private static partial Regex ActorKey();

    [GeneratedRegex("^name_[0-9a-f]{2}$")]
    private static partial Regex NameKey();

    [GeneratedRegex(@"^map_(\d+)_(\d+)$")]
    private static partial Regex MapKey();

    [GeneratedRegex(@"^path_(\d+)_(steps|cursor|direction|tail)$")]
    private static partial Regex PathKey();

    [GeneratedRegex("^ds_fb([0-9a-f]{2})$")]
    private static partial Regex StackKey();

    [GeneratedRegex("^engine_slice_([0-9a-f]+)$")]
    private static partial Regex SliceKey();

    [GeneratedRegex(@"^order_(\d+)_(.+)$")]
    private static partial Regex OrderKey();

    [GeneratedRegex(@"^visible_(\d+)_(x|y|z|flags|actor)$")]
    private static partial Regex VisibleKey();

    [Fact]
    public void ActorOrderCallsReplayToTheOriginalsState()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var archive = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF")));
        var library = new ScriptLibrary(archive);
        var layout = library.ReadObjectLayout();
        var contracts = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts");
        var failures = new List<string>();
        var passed = new Dictionary<string, int>();
        foreach (var (root, function, run) in new (string, string, Func<Case, string?>)[]
        {
            ("actors", "1f9f4", c => c.WriteOrderScript()),
            ("actors", "21bde", c => c.Resolve()),
            ("actors", "0ace5", c => c.Handler(0x1D)),
            ("actors", "0ba26", c => c.Handler(0x6F)),
            ("actors", "0adb8", c => c.Handler(0x09)),
            ("actors", "0ac38", c => c.Handler(0x34)),
            ("actors", "0b065", c => c.Handler(0x41)),
            ("actors", "7ff30", c => c.Request()),
            ("actors", "1f86a", c => c.IssueOrder()),
            ("actors", "0a3e3", c => c.Handler(0x08)),
            ("actors", "0ae59", c => c.Handler(0x3A)),
            ("actors", "0aec4", c => c.Handler(0x3C)),
            ("actors", "0b67e", c => c.Handler(0x5E)),
            ("actors", "26a43", c => c.PlaceXy()),
            ("actors", "1ffaf", c => c.RunPath()),
            ("runtime_triggers", "20d37", c => c.Callback(idle: true)),
            ("runtime_triggers", "20db4", c => c.Callback(idle: false)),
        })
        {
            var pool = FixtureValues.Pool(Path.Combine(contracts, root, "values.json"));
            var values = new FixtureValues(pool, library);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(contracts, root, "cases", function + ".json")));
            var (ok, bad, unsupported) = (0, 0, 0);
            foreach (var c in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                var id = $"{function} case {c.GetProperty("id").GetString()}";
                if (!c.GetProperty("complete").GetBoolean())
                {
                    unsupported++;
                    output.WriteLine($"{id}: not replayable, the capture is incomplete (status {c.GetProperty("status").GetString()}): " +
                        $"{c.GetProperty("limitations")}");
                    continue;
                }
                var outcome = run(new Case(c, pool, values, library, archive, layout));
                if (outcome is null)
                {
                    ok++;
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
            output.WriteLine($"{function}: {ok} pass, {bad} fail, {unsupported} not replayable");
            passed[function] = ok;
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(30)));
        Assert.True(passed["1f9f4"] >= 4, $"only {passed["1f9f4"]} script writer cases replayed");
        Assert.True(passed["21bde"] >= 4, $"only {passed["21bde"]} resolver cases replayed");
        Assert.True(passed["0ace5"] >= 4, $"only {passed["0ace5"]} ClearVisibility cases replayed");
        Assert.True(passed["0ba26"] >= 4, $"only {passed["0ba26"]} NoOrdersList cases replayed");
        Assert.True(passed["20d37"] + passed["20db4"] >= 15, "too few callback cases replayed");
        Assert.True(passed["0adb8"] + passed["0ac38"] + passed["0b065"] >= 9, "too few BindEventTile, NextPartyMember and SetOtherObject cases replayed");
        Assert.True(passed["7ff30"] >= 4, $"only {passed["7ff30"]} map request cases replayed");
        Assert.True(passed["1f86a"] >= 7, $"only {passed["1f86a"]} order issuer cases replayed");
        Assert.True(passed["0a3e3"] + passed["0ae59"] + passed["0aec4"] >= 8, "too few Hunt, Go and GoToTile cases replayed");
        Assert.True(passed["0b67e"] >= 4, $"only {passed["0b67e"]} Teleport cases replayed");
        Assert.True(passed["26a43"] >= 1, "the placement case did not replay");
        Assert.True(passed["1ffaf"] >= 4, $"only {passed["1ffaf"]} order path cases replayed");
    }

    /// <summary>The effect lists the relocation rewrites: the C# effect list, empty. The 21bde cases project only the two counts,
    /// so a case with effects (counts above zero) cannot be rebuilt and is not replayable.</summary>
    private sealed class EffectLists(string? unreplayable) : IEffectReferences
    {
        private readonly ActorEffects _effects = new(new EffectTable(), UnportedEffectServices.Instance);

        public string? Needed { get; private set; }

        public void Rewrite(short oldHandle, short newHandle)
        {
            Needed ??= unreplayable;
            if (unreplayable is null)
            {
                _effects.Rewrite(oldHandle, newHandle);
            }
        }
    }

    /// <summary>The world as the case recorded it, and the service behind it that records what the machine registers.</summary>
    private sealed class Case
    {
        private static readonly HashSet<string> Handled =
        [
            "object_catalog", "free_lists", "catalog_counts", "active_order_head", "active_los_head", "order_mirror", "field_format",
            "field_state", "trigger_arguments", "trigger_from_master", "party_guest_joined", "party_guest_handle", "ds_0546",
        ];

        private readonly JsonElement _case;
        private readonly Dictionary<string, JsonElement> _pool;
        private (string Name, int Kind, int Index, int Field)[] _cells = [];
        private readonly JsonElement _input;
        private readonly JsonElement _expected;
        private readonly FixtureValues _values;
        private readonly ScriptLibrary _library;
        private readonly GffArchive _archive;
        private readonly ObjectLayout _layout;
        private readonly EffectLists _effects;
        private readonly byte[] _actorRecords = new byte[ActorTable.Capacity * ActorTable.RecordSize];
        private readonly WorldRegisters _registers = new();
        private readonly ObjectStore _store;
        private readonly OrderTable _orders;
        private readonly CatalogFreeLists _freeLists;
        private readonly VisibleObjects _visible = new();
        private readonly GameWorld _world;
        private readonly Recorder _services;

        public Case(JsonElement c, Dictionary<string, JsonElement> pool, FixtureValues values, ScriptLibrary library, GffArchive archive,
            ObjectLayout layout)
        {
            (_case, _pool, _values, _library, _archive, _layout) = (c, pool, values, library, archive, layout);
            _input = c.GetProperty("input");
            _expected = c.GetProperty("expected").GetProperty("state");
            _effects = new EffectLists(EffectListsAreEmpty() ? null : "not replayable: the effect lists the relocation rewrites are not in the case");
            _store = BuildStore();
            foreach (var slot in Enumerable.Range(0x20, 13).Where(s => HasInput($"name_{s:x2}")))
            {
                _registers.Write(slot, Int($"name_{slot:x2}"));
            }
            _orders = BuildOrders();
            _freeLists = BuildFreeLists();
            foreach (var p in _input.EnumerateObject())
            {
                if (VisibleKey().Match(p.Name) is { Success: true } m)
                {
                    SetVisible(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), m.Groups[2].Value, Int(p.Name));
                }
                else if (ActorKey().Match(p.Name) is { Success: true } a && ActorFields.TryGetValue(a.Groups[2].Value, out var f))
                {
                    Write(_actorRecords.AsSpan(int.Parse(a.Groups[1].Value, CultureInfo.InvariantCulture) * ActorTable.RecordSize + f.Offset), f.Width, Long(p.Name));
                }
            }
            if (HasInput("ds_1f72"))
            {
                _visible.Count = Int("ds_1f72");
            }
            _services = new Recorder();
            var actors = new ActorTable(_actorRecords);
            LoadMapSlices();
            _world = new GameWorld(_store, actors, _registers, new TriggerTable(0), _services,
                new OrderSlotResolver(_store, actors, _orders, _freeLists, _visible, _registers, _effects))
            {
                Paths = BuildPaths(),
            };
            _services.Inner = _world;
            // the cells the original read are retained as map_X_Y (and as engine_slice aliases of the same storage); unread cells are open
            _world.Map = NamedMap() ?? _sliceMap ?? (HasInput("ds_0556") ? OpenMap() : null);
            LoadPathState();
            if (HasInput("ds_0546"))
            {
                var words = _values.Bytes(_input, "ds_0546");
                for (var member = 0; member < words.Length / 4; member++)
                {
                    _world.Placer.PartyTiles[member] = (BinaryPrimitives.ReadInt16LittleEndian(words.AsSpan(member * 4)),
                        BinaryPrimitives.ReadInt16LittleEndian(words.AsSpan(member * 4 + 2)));
                }
            }
        }

        /// <summary>
        /// Whether the effect lists hold nothing that a relocation would rewrite: the case projects both counts and they are zero, or
        /// it does not project them but the original wrote no effect byte (the rewrite would have changed a record that names the old
        /// handle).
        /// </summary>
        private bool EffectListsAreEmpty() =>
            HasInput("effect_count") ? Int("effect_count") == 0 && HasInput("effect_owner_count") && Int("effect_owner_count") == 0
                : _case.TryGetProperty("limitations", out var limits) && limits.TryGetProperty("unmapped_effect_bytes", out var unmapped)
                    && unmapped.GetInt32() == 0;

        /// <summary>actor_write_order_script: the packet is the VM's trigger cells (3781:00FD..0103).</summary>
        public string? WriteOrderScript()
        {
            var packet = _values.Ints(_input, "trigger_arguments");
            var mode = Int("mode");
            if (mode is not (0 or 1))
            {
                return $"not replayable: mode {mode} is not an order script mode";
            }
            try
            {
                _world.WriteOrderScript(new OrderScriptPacket((ushort)packet[0], (short)packet[1], (short)packet[2], Int("trigger_from_master") == 1),
                    (OrderScriptMode)mode, Int("extra"), (byte)Int("flags"));
            }
            catch (ScriptFatalException e)
            {
                return "the C# world stopped fatally: " + e.Message;
            }
            return Finish(returned: null);
        }

        /// <summary>actor_resolve_order_slot.</summary>
        public string? Resolve()
        {
            int returned;
            try
            {
                returned = _world.Resolver.Resolve(Int("actor"));
            }
            catch (ScriptFatalException e)
            {
                return "the C# world stopped fatally: " + e.Message;
            }
            return Finish(returned);
        }

        /// <summary>actor_issue_order (exe 0x1F86A) with the case's four words.</summary>
        public string? IssueOrder()
        {
            try
            {
                _world.IssueOrder(Int("selector"), Int("order"), Int("target_or_x"), Int("y"));
            }
            catch (ScriptUnsupportedException e)
            {
                return "not replayable: " + e.Message;
            }
            catch (ScriptFatalException e) when (Int("selector") >= ActorTable.Capacity)
            {
                return $"not replayable: selector {Int("selector")} is no actor handle; the original copies the actor record from past the " +
                    $"actor table into a new order slot ({e.Message})";
            }
            catch (ScriptFatalException e)
            {
                return "the C# world stopped fatally: " + e.Message;
            }
            return Finish(returned: null);
        }

        /// <summary>actor_place_xy (exe 0x26A43): the party tile words DS:0546 and the visible records are compared with the rest.</summary>
        public string? PlaceXy()
        {
            try
            {
                _world.Placer.Place(Int("actor"), (ushort)Int("pixel_x"), (ushort)Int("pixel_y"));
            }
            catch (ScriptFatalException e)
            {
                return "the C# world stopped fatally: " + e.Message;
            }
            return Finish(returned: null);
        }

        private RegionGrid? _sliceMap;
        private int _sliceBase;

        /// <summary>The live map cells a case projects as engine slices (linear addresses inside the map DS:0556 points at).</summary>
        private void LoadMapSlices()
        {
            if (!HasInput("ds_0556") || !_input.EnumerateObject().Any(p => SliceKey().IsMatch(p.Name)))
            {
                return;
            }
            var pointer = _values.Bytes(_input, "ds_0556");
            _sliceBase = FixtureValues.Linear(BinaryPrimitives.ReadUInt32LittleEndian(pointer));
            var cells = new byte[RegionGrid.Cells];
            foreach (var p in _input.EnumerateObject().Where(p => SliceKey().IsMatch(p.Name)))
            {
                if (SliceCell(p.Name) is { } at)
                {
                    cells[at] = (byte)Int(p.Name);
                }
            }
            _sliceMap = new RegionGrid(cells);
        }

        /// <summary>The map of the retained named cells (map_X_Y), laid over the engine-slice map when there is one; null when the case has none.</summary>
        private RegionGrid? NamedMap()
        {
            var named = _input.EnumerateObject().Where(p => MapKey().IsMatch(p.Name)).ToList();
            if (named.Count == 0)
            {
                return null;
            }
            var cells = _sliceMap is null ? new byte[RegionGrid.Cells] : _sliceMap.Bytes.ToArray();
            foreach (var p in named)
            {
                cells[Map(MapKey().Match(p.Name))] = (byte)Int(p.Name);
            }
            return new RegionGrid(cells);
        }

        private int? SliceCell(string name)
        {
            var at = Convert.ToInt32(name["engine_slice_".Length..], 16) - _sliceBase;
            return at is >= 0 and < RegionGrid.Cells ? at : null;
        }

        private void SetVisible(int index, string field, int value)
        {
            var record = _visible.Get(index);
            _visible.Set(index, field switch
            {
                "x" => record with { X = (ushort)value },
                "y" => record with { Y = (ushort)value },
                "z" => record with { Z = (sbyte)value },
                "flags" => record with { Flags = (byte)value },
                _ => record with { Owner = (short)value },
            });
        }

        private long VisibleField(int index, string field) => field switch
        {
            "x" => _visible.Get(index).X,
            "y" => _visible.Get(index).Y,
            "z" => _visible.Get(index).Z,
            "flags" => _visible.Get(index).Flags,
            _ => _visible.Owner(index),
        };

        /// <summary>actor_run_order_path (exe 0x1FFAF): the actor's path record, the stack words the original's route array was left
        /// with, and the engine words the service keeps (DS:01F8, DS:165B) are restored; the map is the retained cells (see <see cref="NamedMap"/>).</summary>
        public string? RunPath()
        {
            int returned;
            try
            {
                returned = _world.PathService.Run(Int("actor"), Int("initialize") != 0);
            }
            catch (ScriptUnsupportedException e)
            {
                return "not replayable: " + e.Message;
            }
            catch (ScriptFatalException e)
            {
                return "the C# world stopped fatally: " + e.Message;
            }
            return Finish(returned);
        }

        /// <summary>
        /// A map with no blocked cell. The cells the original read are not in the fixture (only cells it wrote are projected), so the
        /// captured routes replay on open ground, which their straight steps imply.
        /// </summary>
        private static RegionGrid OpenMap() => new(new byte[RegionGrid.Cells]);

        private PathTable BuildPaths()
        {
            var records = new byte[PathTable.Slots * PathTable.RecordSize];
            foreach (var p in _input.EnumerateObject())
            {
                if (PathKey().Match(p.Name) is not { Success: true } m)
                {
                    continue;
                }
                var at = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * PathTable.RecordSize;
                var values = _values.Ints(_input, p.Name);
                switch (m.Groups[2].Value)
                {
                    case "steps":
                        for (var i = 0; i < values.Length; i++)
                        {
                            records[at + i] = (byte)values[i];
                        }
                        break;
                    case "cursor":
                        records[at + 16] = (byte)values[0];
                        break;
                    case "direction":
                        records[at + 17] = (byte)values[0];
                        break;
                    default:
                        for (var i = 0; i < values.Length; i++)
                        {
                            records[at + 18 + i] = (byte)values[i];
                        }
                        break;
                }
            }
            return new PathTable(records);
        }

        /// <summary>The service's own state: the route words the stack held (DS:FB5A + 6 * node is a node's direction, and node 15's
        /// x is the word at DS:FBB0), D_01F8 and D_01FA, the footprint words and the selected actor's direction.</summary>
        private void LoadPathState()
        {
            var service = _world.PathService;
            foreach (var p in _input.EnumerateObject())
            {
                if (StackKey().Match(p.Name) is not { Success: true } m)
                {
                    continue;
                }
                // the route array of the original's frame starts at DS:FB56: a node is 6 bytes, its x the first word and its direction the third
                var address = Convert.ToInt32(m.Groups[1].Value, 16) + 0xFB00;
                if ((address - 0xFB56) % 6 == 0)
                {
                    service.Frame.Output((address - 0xFB56) / 6, 0) = (short)Int(p.Name);
                }
                else if ((address - 0xFB5A) % 6 == 0)
                {
                    service.Frame.Output((address - 0xFB5A) / 6, 2) = (short)Int(p.Name);
                }
            }
            if (HasInput("ds_01f8"))
            {
                var words = _values.Bytes(_input, "ds_01f8");
                service.Builder.Diagonal = BinaryPrimitives.ReadInt16LittleEndian(words);
                service.Builder.Attempts = BinaryPrimitives.ReadInt16LittleEndian(words.AsSpan(2));
            }
            if (HasInput("ds_1650"))
            {
                var words = _values.Bytes(_input, "ds_1650");
                service.Builder.SetFootprint(BinaryPrimitives.ReadInt16LittleEndian(words), BinaryPrimitives.ReadInt16LittleEndian(words.AsSpan(2)));
            }
            if (HasInput("ds_165b"))
            {
                service.SelectedDirection = (short)Int("ds_165b");
            }
            var work = _world.DistanceCells;
            if (HasInput("engine_slice_3fc7b"))
            {
                var words = WorkWords(_input, "engine_slice_3fc7b");
                (work.AbsDx, work.AbsDy) = ((ushort)words.First, (ushort)words.Second);
            }
            if (HasInput("engine_slice_3fc81"))
            {
                var words = WorkWords(_input, "engine_slice_3fc81");
                (work.SignX, work.SignY) = (words.First, words.Second);
            }
            if (HasInput("engine_slice_3fc87"))
            {
                var words = WorkWords(_input, "engine_slice_3fc87");
                (work.SourceX, work.SourceY) = (words.First, words.Second);
            }
        }

        // the distance routine's work cells (37B7:000B, 0011, 0017: two words each), named by their real address
        private (short First, short Second) WorkWords(JsonElement state, string name)
        {
            var bytes = _values.Bytes(state, name);
            return (BinaryPrimitives.ReadInt16LittleEndian(bytes), BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(2)));
        }

        /// <summary>The Request handler (exe 0x7FF30) on a live map holding only the cells the case recorded (the oracle
        /// projects map cell x, y at the map pointer + y * 128 + x, as RegionGrid lays it out).</summary>
        public string? Request()
        {
            var cells = new byte[RegionGrid.Cells];
            foreach (var p in _input.EnumerateObject())
            {
                if (MapKey().Match(p.Name) is { Success: true } m)
                {
                    cells[Map(m)] = (byte)Int(p.Name);
                }
            }
            _world.Map = new RegionGrid(cells);
            int returned;
            try
            {
                returned = _world.Request(Int("kind"), Int("selector"), Int("a"), Int("b"));
            }
            catch (ScriptUnsupportedException e)
            {
                return "not replayable: " + e.Message;
            }
            return Finish(returned);
        }

        private static int Map(Match m) => int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) * RegionGrid.Width
            + int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);

        /// <summary>The handler of an order opcode, run by the machine in the state the case recorded.</summary>
        public string? Handler(byte opcode)
        {
            var host = new ScriptHost(_registers, _store, new NoText(), _services, () => throw new NotSupportedException("rand"));
            var machine = new ScriptMachine(_library, host);
            var vm = new VmReplayState(_case, _pool, _library);
            if (vm.Hydrate(machine, _input) is { } why)
            {
                return "not replayable: " + why;
            }
            try
            {
                machine.Invoke(opcode);
            }
            catch (Exception e) when (e is ScriptUnsupportedException or NotSupportedException)
            {
                return "not replayable: " + e.Message;
            }
            catch (ScriptFatalException e)
            {
                return "the C# machine stopped fatally: " + e.Message;
            }
            if (_effects.Needed is { } needed)
            {
                return needed;
            }
            var differences = vm.Compare(machine, _registers, _expected, IsWorldCell);
            if (opcode == 0x6F)
            {
                // the packet the handler left in 3781:00FD..0103 (vm_build_trigger exe 0xC94A)
                var packet = _services.Packet ?? throw new InvalidOperationException("NoOrdersList registered nothing");
                long[] cells = [(short)packet.Entry, packet.Chunk, packet.Selector];
                if (!_values.Ints(_expected, "trigger_arguments").SequenceEqual(cells))
                {
                    differences.Add($"trigger_arguments {string.Join(",", cells)} (original {string.Join(",", _values.Ints(_expected, "trigger_arguments"))})");
                }
                if (Int(_expected, "trigger_from_master") != (packet.FromMaster ? 1 : 0))
                {
                    differences.Add($"trigger_from_master {packet.FromMaster} (original {Int(_expected, "trigger_from_master")})");
                }
            }
            else if (_services.Packet is not null)
            {
                differences.Add("ClearVisibility registered an order script");
            }
            if (opcode == 0x1D)
            {
                foreach (var name in new[] { "trigger_arguments", "trigger_from_master" })
                {
                    if (!_values.Ints(_input, name).SequenceEqual(_values.Ints(_expected, name)))
                    {
                        differences.Add($"{name} changed");
                    }
                }
            }
            differences.AddRange(Compare(vmCovers: true));
            return differences.Count == 0 ? null : string.Join("; ", differences.Take(6));
        }

        /// <summary>The idle (exe 0x20D37) or visibility (exe 0x20DB4) callback for the case's actor.</summary>
        public string? Callback(bool idle)
        {
            var host = new ScriptHost(_registers, _store, new NoText(), _world, () => throw new NotSupportedException("rand"));
            var machine = new ScriptMachine(_library, host);
            var events = new ScriptEvents(machine, _world,
                (_, _, _, _) => throw new ScriptUnsupportedException("the line-of-sight walk (exe 0xDE24) is not ported"));
            try
            {
                if (idle)
                {
                    events.Idle(Int("p0"));
                }
                else
                {
                    events.Visibility(Int("p0"));
                }
            }
            catch (ScriptUnsupportedException e)
            {
                return "not replayable: " + e.Message;
            }
            catch (ScriptFatalException e)
            {
                return "the C# world stopped fatally: " + e.Message;
            }
            return Finish(returned: null, scriptsRun: machine.InScript != 0);
        }

        private string? Finish(int? returned, bool scriptsRun = false)
        {
            if (_effects.Needed is { } needed)
            {
                return needed;
            }
            var differences = Compare(vmCovers: false);
            if (scriptsRun)
            {
                differences.Add("a script ran, which this replay cannot compare");
            }
            if (returned is { } r && _case.GetProperty("expected").GetProperty("return_value") is { ValueKind: JsonValueKind.Number } ret && ret.GetInt64() != r)
            {
                differences.Insert(0, $"return {r} (original {ret.GetInt64()})");
            }
            return differences.Count == 0 ? null : string.Join("; ", differences.Take(6));
        }

        private static bool IsWorldCell(string name) =>
            Handled.Contains(name) || name == "reference_slot" || name.StartsWith("order_", StringComparison.Ordinal) || name.StartsWith("actor_", StringComparison.Ordinal)
            || name.StartsWith("visible_", StringComparison.Ordinal) || name.StartsWith("record_", StringComparison.Ordinal)
            || name.StartsWith("pool_", StringComparison.Ordinal) || name.StartsWith("effect_", StringComparison.Ordinal);

        /// <summary>Compares every projected world cell with the original's; cells the C# does not model must be unchanged.</summary>
        private List<string> Compare(bool vmCovers)
        {
            var differences = new List<string>();
            foreach (var p in _expected.EnumerateObject())
            {
                var name = p.Name;
                if (NameKey().IsMatch(name))
                {
                    var slot = Convert.ToInt32(name[5..], 16);
                    Check(differences, name, _registers.Read(slot), Long(_expected, name));
                }
                else if (OrderKey().Match(name) is { Success: true } o)
                {
                    var slot = int.Parse(o.Groups[1].Value, CultureInfo.InvariantCulture);
                    var field = Array.Find(OrderFields, f => f.Name == o.Groups[2].Value);
                    Check(differences, name, field.Name is null ? long.MinValue : Read(_orders.Record(slot)[field.Offset..], field.Width, field.Signed),
                        Long(_expected, name));
                }
                else if (ActorKey().Match(name) is { Success: true } a && ActorFields.TryGetValue(a.Groups[2].Value, out var af))
                {
                    var at = int.Parse(a.Groups[1].Value, CultureInfo.InvariantCulture) * ActorTable.RecordSize + af.Offset;
                    Check(differences, name, Read(_actorRecords.AsSpan(at), af.Width, af.Signed), Long(_expected, name));
                }
                else if (MapKey().Match(name) is { Success: true } mp && _world.Map is { } map)
                {
                    Check(differences, name, map.Bytes[Map(mp)], Long(_expected, name));
                }
                else if (VisibleKey().Match(name) is { Success: true } v)
                {
                    Check(differences, name, VisibleField(int.Parse(v.Groups[1].Value, CultureInfo.InvariantCulture), v.Groups[2].Value),
                        Long(_expected, name));
                }
                else if (SliceKey().IsMatch(name) && _sliceMap is { } sliced && SliceCell(name) is { } cell)
                {
                    Check(differences, name, sliced.Bytes[cell], Long(_expected, name));
                }
                else if (PathKey().Match(name) is { Success: true } pm)
                {
                    ComparePath(differences, name, int.Parse(pm.Groups[1].Value, CultureInfo.InvariantCulture), pm.Groups[2].Value);
                }
                else if (name == "engine_slice_41b86")
                {
                    // the path table's first record, again
                    var theirs = _values.Bytes(_expected, name);
                    if (!_world.Paths.Record(0).SequenceEqual(theirs))
                    {
                        differences.Add("the path record at 3972:0366 differs");
                    }
                }
                else if (name is "engine_slice_3fc7b" or "engine_slice_3fc81" or "engine_slice_3fc87")
                {
                    var work = _world.DistanceCells;
                    var ours = name switch
                    {
                        "engine_slice_3fc7b" => ((short)work.AbsDx, (short)work.AbsDy),
                        "engine_slice_3fc81" => (work.SignX, work.SignY),
                        _ => (work.SourceX, work.SourceY),
                    };
                    var theirs = WorkWords(_expected, name);
                    if (ours != theirs)
                    {
                        differences.Add($"the distance work cell {name} = {ours} (original {theirs})");
                    }
                }
                else if (name == "ds_165b")
                {
                    Check(differences, name, _world.PathService.SelectedDirection, Long(_expected, name));
                }
                else if (name is "ds_01f8" or "ds_1650")
                {
                    ComparePathWords(differences, name);
                }
                else if (!Handled.Contains(name) && !name.StartsWith("record_", StringComparison.Ordinal)
                    && (!vmCovers || name.StartsWith("pool_", StringComparison.Ordinal) || name.StartsWith("effect_", StringComparison.Ordinal)
                        || name == "reference_slot"))
                {
                    // not modelled: the original must not have changed it either (the machine's cells are compared by the machine's check)
                    if (HasInput(name) && !_values.Ints(_input, name).SequenceEqual(_values.Ints(_expected, name)))
                    {
                        differences.Add($"{name} changed in the original and is not modelled");
                    }
                }
            }
            CompareEngineState(differences);
            return differences;
        }

        private void ComparePath(List<string> differences, string name, int slot, string field)
        {
            var record = _world.Paths.Record(slot);
            var theirs = _values.Ints(_expected, name);
            var ours = field switch
            {
                "steps" => record[..16].ToArray().Select(b => (long)(sbyte)b).ToArray(),
                "cursor" => [record[16]],
                "direction" => [(long)(sbyte)record[17]],
                _ => record[18..].ToArray().Select(b => (long)b).ToArray(),
            };
            if (!ours.SequenceEqual(theirs))
            {
                differences.Add($"{name} = [{string.Join(",", ours)}] (original [{string.Join(",", theirs)}])");
            }
        }

        // DS:01F8 holds D_01F8 and D_01FA then constant words; DS:1650 the footprint words
        private void ComparePathWords(List<string> differences, string name)
        {
            var theirs = _values.Bytes(_expected, name);
            var builder = _world.PathService.Builder;
            var ours = name == "ds_01f8" ? (builder.Diagonal, builder.Attempts) : ((short)builder.Footprint.Half, (short)builder.Footprint.Depth);
            var words = (BinaryPrimitives.ReadInt16LittleEndian(theirs), BinaryPrimitives.ReadInt16LittleEndian(theirs.AsSpan(2)));
            if (ours != words)
            {
                differences.Add($"{name} words {ours} (original {words})");
            }
            if (name == "ds_01f8" && !theirs.AsSpan(4).SequenceEqual(_values.Bytes(_input, name).AsSpan(4)))
            {
                differences.Add("the constants after DS:01FA changed in the original");
            }
        }

        private void CompareEngineState(List<string> differences)
        {
            foreach (var (name, kind, index, field) in _cells.Where(x => HasExpected(x.Name)))
            {
                var offset = _layout.Offset((ObjectKind)kind, field);
                var at = _store.Pool((ObjectKind)kind)!.AsSpan(index * _layout.Stride((ObjectKind)kind) + Math.Max(offset, 0));
                Check(differences, name, offset < 0 ? Long(_input, name) : Read(at, ObjectLayout.Width(_layout.Type(field)), signed: true), Long(_expected, name));
            }
            if (HasExpected("object_catalog"))
            {
                var theirs = _values.Bytes(_expected, "object_catalog");
                for (var handle = 0; handle < theirs.Length / 3; handle++)
                {
                    if (!_store.Catalog.Slice(handle * 3, 3).SequenceEqual(theirs.AsSpan(handle * 3, 3)))
                    {
                        differences.Add($"catalog handle {handle} = {Convert.ToHexString(_store.Catalog.Slice(handle * 3, 3))} (original {Convert.ToHexString(theirs.AsSpan(handle * 3, 3))})");
                    }
                }
            }
            if (HasExpected("free_lists"))
            {
                var free = _values.Ints(_expected, "free_lists");
                Check(differences, "free list DS:4D70", _freeLists.Head(CatalogList.OrderSlots), free[0]);
                Check(differences, "free list DS:4D72", _freeLists.Head(CatalogList.Reserved), free[1]);
                Check(differences, "free list DS:4D74", _freeLists.Head(CatalogList.Actors), free[2]);
                Check(differences, "word DS:4D76 (not modelled)", _values.Ints(_input, "free_lists")[3], free[3]);
            }
            if (HasExpected("catalog_counts"))
            {
                var counts = _values.Ints(_expected, "catalog_counts");
                Check(differences, "count DS:4C48", _freeLists.Count(CatalogList.Reserved), counts[0]);
                Check(differences, "count DS:4C4A", _freeLists.Count(CatalogList.Actors), counts[1]);
            }
            foreach (var head in new[] { "active_order_head", "active_los_head" }.Where(HasExpected))
            {
                Check(differences, head, _orders.Head, Long(_expected, head));
            }
            if (HasExpected("order_mirror"))
            {
                var theirs = _values.Ints(_expected, "order_mirror");
                var ours = Enumerable.Range(0, theirs.Length).Select(i => (long)BinaryPrimitives.ReadInt16LittleEndian(_orders.Headers[(2 * i)..])).ToArray();
                if (!ours.SequenceEqual(theirs))
                {
                    differences.Add("the order headers DS:4C4E differ");
                }
            }
            if (HasExpected("ds_0546"))
            {
                var words = _values.Bytes(_expected, "ds_0546");
                for (var member = 0; member < words.Length / 4; member++)
                {
                    var theirs = (X: BinaryPrimitives.ReadInt16LittleEndian(words.AsSpan(member * 4)), Y: BinaryPrimitives.ReadInt16LittleEndian(words.AsSpan(member * 4 + 2)));
                    Check(differences, $"party tile {member} X", _world.Placer.PartyTiles[member].X, theirs.X);
                    Check(differences, $"party tile {member} Y", _world.Placer.PartyTiles[member].Y, theirs.Y);
                }
            }
            if (HasExpected("party_guest_joined"))
            {
                Check(differences, "party_guest_joined", _store.Party.GuestJoined ? 1 : 0, Long(_expected, "party_guest_joined") != 0 ? 1 : 0);
                Check(differences, "party_guest_handle", _store.Party.GuestHandle, Long(_expected, "party_guest_handle"));
            }
            if (HasExpected("field_format"))
            {
                Check(differences, "field_format", _store.LastType, Long(_expected, "field_format"));
            }
            if (HasExpected("field_state"))
            {
                var state = _values.Bytes(_expected, "field_state");
                var input = _values.Bytes(_input, "field_state");
                Check(differences, "field error DS:42D0", _store.LastError, BinaryPrimitives.ReadInt16LittleEndian(state.AsSpan(8)));
                var theirs = FieldAt(BinaryPrimitives.ReadUInt32LittleEndian(state));
                if (theirs != _store.LastField)
                {
                    differences.Add($"last field {_store.LastField} (original {theirs})");
                }
                if (!state.AsSpan(4, 4).SequenceEqual(input.AsSpan(4, 4)))
                {
                    differences.Add("DS:42CC changed in the original");
                }
            }
        }

        private static void Check(List<string> differences, string what, long ours, long theirs)
        {
            if (ours != theirs)
            {
                differences.Add($"{what} = {ours} (original {theirs})");
            }
        }

        private ObjectStore BuildStore()
        {
            var store = CaseStore.Build(_input, _values, _layout, _cells = ObjectCells(_case));
            if (HasInput("field_format"))
            {
                store.LastType = (byte)Int("field_format");
            }
            // the party guest words 3972:000A and DS:179E (PartyRoster); older captures lack them and take the start values
            if (HasInput("party_guest_joined"))
            {
                store.Party.GuestJoined = Int("party_guest_joined") != 0;
                store.Party.GuestHandle = Int("party_guest_handle");
            }
            if (HasInput("field_state"))
            {
                var state = _values.Bytes(_input, "field_state");
                store.LastError = BinaryPrimitives.ReadInt16LittleEndian(state.AsSpan(8));
                store.LastField = FieldAt(BinaryPrimitives.ReadUInt32LittleEndian(state));
            }
            return store;
        }

        /// <summary>A far pointer into a pool as (kind, record, offset), or null when it points elsewhere.</summary>
        private (ObjectKind, int, int)? FieldAt(long far) => CaseStore.FieldAt(far, _input, _values, _layout);

        private OrderTable BuildOrders()
        {
            var records = new byte[OrderTable.Slots * OrderTable.RecordSize];
            foreach (var p in _input.EnumerateObject())
            {
                if (OrderKey().Match(p.Name) is { Success: true } m && Array.Find(OrderFields, f => f.Name == m.Groups[2].Value) is { Name: not null } f)
                {
                    Write(records.AsSpan(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * OrderTable.RecordSize + f.Offset), f.Width, Long(p.Name));
                }
            }
            var headers = new byte[OrderTable.Slots * OrderTable.HeaderSize];
            if (HasInput("order_mirror"))
            {
                var words = _values.Ints(_input, "order_mirror");
                for (var i = 0; i < words.Length; i++)
                {
                    BinaryPrimitives.WriteInt16LittleEndian(headers.AsSpan(2 * i), (short)words[i]);
                }
            }
            var head = HasInput("active_order_head") ? Int("active_order_head") : HasInput("active_los_head") ? Int("active_los_head") : -1;
            return new OrderTable(records, head, headers);
        }

        private CatalogFreeLists BuildFreeLists()
        {
            var lists = new CatalogFreeLists(_store);
            if (HasInput("free_lists"))
            {
                var heads = _values.Ints(_input, "free_lists");
                lists.SetHead(CatalogList.OrderSlots, (int)heads[0]);
                lists.SetHead(CatalogList.Reserved, (int)heads[1]);
                lists.SetHead(CatalogList.Actors, (int)heads[2]);
            }
            if (HasInput("catalog_counts"))
            {
                var counts = _values.Ints(_input, "catalog_counts");
                lists.SetCount(CatalogList.Reserved, (int)counts[0]);
                lists.SetCount(CatalogList.Actors, (int)counts[1]);
            }
            return lists;
        }

        private bool HasInput(string name) => _input.TryGetProperty(name, out _);

        private bool HasExpected(string name) => _expected.TryGetProperty(name, out _);

        private int Int(string name) => _values.Int(_input, name);

        private int Int(JsonElement state, string name) => _values.Int(state, name);

        private long Long(string name) => _values.Ints(_input, name)[0];

        private long Long(JsonElement state, string name) => _values.Ints(state, name)[0];
    }

    /// <summary>The world as the machine's service: everything goes to the case's world, and the order packet is kept.</summary>
    private sealed class Recorder : IScriptWorld
    {
        public IScriptWorld Inner { get; set; } = null!;

        public OrderScriptPacket? Packet { get; private set; }

        public int Request(int kind, int target, int a, int b) => Inner.Request(kind, target, a, b);

        public int GetRange(int source, int selector) => Inner.GetRange(source, selector);

        public void RegisterTrigger(TriggerList list, TriggerRegistration trigger) => Inner.RegisterTrigger(list, trigger);
        public void BindEventTile(int selector) => Inner.BindEventTile(selector);
        public int NextPartyMember(int previous) => Inner.NextPartyMember(previous);

        public void ClearVisibility(int selector) => Inner.ClearVisibility(selector);

        public void WriteOrderScript(OrderScriptPacket packet, OrderScriptMode mode, int extra, byte flags)
        {
            Packet = packet;
            Inner.WriteOrderScript(packet, mode, extra, flags);
        }

        public int Clone(int template, int count, int tileX, int tileY, int placementClass, int search) =>
            Inner.Clone(template, count, tileX, tileY, placementClass, search);

        public void PassTime(int amount) => Inner.PassTime(amount);

        public void IssueOrder(int selector, int kind, int first, int second) => Inner.IssueOrder(selector, kind, first, second);

        public int ReadOrderKind(int slot) => Inner.ReadOrderKind(slot);

        /// <summary>The Teleport calls the handler made: selector, region, tile and search mode.</summary>
        public List<(int Selector, int Region, int TileX, int TileY, int Search)> Teleports { get; } = [];

        public int? Teleport(int selector, int region, int tileX, int tileY, int search)
        {
            Teleports.Add((selector, region, tileX, tileY, search));
            return Inner.Teleport(selector, region, tileX, tileY, search);
        }

        public int TeleportParty(int region, int tileX, int tileY) => Inner.TeleportParty(region, tileX, tileY);

        public void Sound(int sound) => Inner.Sound(sound);

        public void Music(int music) => Inner.Music(music);

        public void Fight() => Inner.Fight();

        public int LineOfSight(int source, int selector, int radius) => Inner.LineOfSight(source, selector, radius);

        public int RecordedStatus(int id) => Inner.RecordedStatus(id);

        public void AwardExperience(int actor, int amount) => Inner.AwardExperience(actor, amount);

        public int Give(int count, int item, int receiver, int giver) => Inner.Give(count, item, receiver, giver);

        public int NextThing(int container, int previous) => Inner.NextThing(container, previous);
    }
}
