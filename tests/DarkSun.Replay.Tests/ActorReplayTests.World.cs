using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using static DarkSun.Replay.Tests.CaseStore;

namespace DarkSun.Replay.Tests;

// The world-function scope of the actor contract (oracle/contracts/actors/world, schema dsun.world-function-cases.v1,
// the maintainers' notes (not published)): the individual teleport (exe 0x6AA8F), the party teleport (0x6AC07)
// and the Teleport handler (0xB67E), each on the original's whole projected world.
public sealed partial class ActorReplayTests
{
    [Fact]
    public void WorldFunctionCasesReplayToTheOriginalsState()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var archive = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF")));
        var library = new ScriptLibrary(archive);
        var layout = library.ReadObjectLayout();
        var root = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "actors", "world");
        var pool = FixtureValues.Pool(Path.Combine(root, "values.json"));
        var values = new FixtureValues(pool, library);
        var failures = new List<string>();
        var passed = new Dictionary<string, int>();
        foreach (var (function, run) in new (string, Func<WorldFunctionCase, string?>)[]
        {
            ("6aa8f", c => c.Teleport()),
            ("6ac07", c => c.TeleportParty()),
            ("0b67e", c => c.TportDespawn()),
        })
        {
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "cases", function + ".json")));
            var (ok, bad, unsupported) = (0, 0, 0);
            foreach (var c in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                var id = $"{function} case {c.GetProperty("id").GetString()}";
                if (!c.GetProperty("complete").GetBoolean())
                {
                    unsupported++;
                    output.WriteLine($"{id}: not replayable, the capture is incomplete");
                    continue;
                }
                string? outcome;
                try
                {
                    outcome = run(new WorldFunctionCase(c, pool, values, library, layout, output.WriteLine));
                }
                catch (Exception e) when (e is ScriptFatalException or ScriptUnsupportedException or InvalidDataException)
                {
                    outcome = "the C# stopped: " + e.Message;
                }
                if (outcome is null)
                {
                    ok++;
                    output.WriteLine($"{id}: replays exactly");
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
        Assert.True(passed["6aa8f"] >= 3, $"only {passed["6aa8f"]} teleport cases replayed");
        Assert.True(passed["6ac07"] >= 1, "the party teleport case did not replay");
    }

    /// <summary>
    /// One case of the world-function scope rebuilt as a C# world: the projected state is the input; the expected state is the
    /// input with the case's <c>set</c> cells replaced. The auxiliary cells the C# models (map bytes, visible records, the view and
    /// the party tiles) are read and compared too; the others must be unchanged or are reported as presentation or UI cells.
    /// </summary>
    private sealed class WorldFunctionCase
    {
        private readonly JsonElement _case;
        private readonly JsonElement _input;
        private readonly JsonElement _auxiliary;
        private readonly JsonElement _expectedSet;
        private readonly JsonElement _expectedAuxiliarySet;
        private readonly FixtureValues _values;
        private readonly Action<string> _log;
        private readonly GameWorld _world;
        private readonly ObjectStore _store;
        private readonly byte[] _actorRecords = new byte[ActorTable.Capacity * ActorTable.RecordSize];
        private readonly VisibleObjects _visible = new();
        private readonly WorldRegisters _registers = new();
        private readonly CatalogFreeLists _freeLists;
        private readonly RecordingMovement _movement;
        private readonly ScriptLibrary _library;
        private readonly Dictionary<string, JsonElement> _pool;

        /// <summary>The movement services of the replayed world: the move event reaches the (empty) trigger table; every call is recorded.</summary>
        private sealed class RecordingMovement(Func<ScriptEvents> events) : ScriptMovementHost(events)
        {
            public List<string> Calls { get; } = [];

            public override void Moved(int actor, int x, int y, int mode)
            {
                Calls.Add($"moved {actor} {x} {y} {mode}");
                base.Moved(actor, x, y, mode);
            }

            public override void PrepareTeleport() => Calls.Add("prepare");

            public override void Refresh() => Calls.Add("refresh");

            public override void PostPlacement(byte service) => Calls.Add($"post {service}");

            public override bool TransferToRegion(int actor, int region, int pixelX, int pixelY)
            {
                Calls.Add($"transfer {actor} {region} {pixelX} {pixelY}");
                return false;
            }

            public override void ChangeRegion(int region, int tileX, int tileY) => Calls.Add($"change region {region} {tileX} {tileY}");
        }

        public WorldFunctionCase(JsonElement c, Dictionary<string, JsonElement> pool, FixtureValues values, ScriptLibrary library, ObjectLayout layout,
            Action<string> log)
        {
            (_case, _pool, _values, _library, _log) = (c, pool, values, library, log);
            _input = c.GetProperty("input");
            _auxiliary = c.GetProperty("auxiliary");
            var expected = c.GetProperty("expected");
            _expectedSet = expected.GetProperty("state").GetProperty("set");
            _expectedAuxiliarySet = expected.GetProperty("auxiliary").GetProperty("set");

            foreach (var slot in Enumerable.Range(0x20, 13))
            {
                _registers.Write(slot, (int)Long(_input, $"name_{slot:x2}"));
            }
            var pools = new byte[]?[ObjectLayout.Kinds];
            for (var kind = 1; kind <= ObjectLayout.Kinds; kind++)
            {
                pools[kind - 1] = _values.Bytes(_input, $"pool_{kind}");
            }
            _store = new ObjectStore(layout, _values.Bytes(_input, "object_catalog"), pools);
            _store.Party.GuestJoined = Long(_input, "party_guest_joined") != 0;
            _store.Party.GuestHandle = (int)Long(_input, "party_guest_handle");

            foreach (var p in _input.EnumerateObject())
            {
                if (ActorKey().Match(p.Name) is { Success: true } a && ActorFields.TryGetValue(a.Groups[2].Value, out var f))
                {
                    Write(_actorRecords.AsSpan(int.Parse(a.Groups[1].Value, CultureInfo.InvariantCulture) * ActorTable.RecordSize + f.Offset), f.Width,
                        Long(_input, p.Name));
                }
                else if (VisibleKey().Match(p.Name) is { Success: true } v && v.Groups[2].Value == "actor")
                {
                    _visible.SetOwner(int.Parse(v.Groups[1].Value, CultureInfo.InvariantCulture), (short)Long(_input, p.Name));
                }
            }
            LoadVisiblePositions();
            _visible.Count = Words("ds_1f72") is { } count ? (int)count[0] : 0;
            _visible.ScanCursor = Words("ds_57c8") is { } cursor ? (short)(cursor[0] | cursor[1] << 8) : (short)0;

            var orderRecords = new byte[OrderTable.Slots * OrderTable.RecordSize];
            foreach (var p in _input.EnumerateObject())
            {
                if (OrderKey().Match(p.Name) is { Success: true } o && Array.Find(OrderFields, f => f.Name == o.Groups[2].Value) is { Name: not null } of)
                {
                    Write(orderRecords.AsSpan(int.Parse(o.Groups[1].Value, CultureInfo.InvariantCulture) * OrderTable.RecordSize + of.Offset), of.Width,
                        Long(_input, p.Name));
                }
            }
            var orders = new OrderTable(orderRecords, (int)Long(_input, "active_order_head"), new byte[OrderTable.Slots * OrderTable.HeaderSize]);
            _freeLists = new CatalogFreeLists(_store);
            var heads = _values.Ints(_input, "free_lists");
            _freeLists.SetHead(CatalogList.OrderSlots, (int)heads[0]);
            _freeLists.SetHead(CatalogList.Reserved, (int)heads[1]);
            _freeLists.SetHead(CatalogList.Actors, (int)heads[2]);
            _store.FreeItemRecord = (int)heads[3];
            var counts = _values.Ints(_input, "catalog_counts");
            _freeLists.SetCount(CatalogList.Reserved, (int)counts[0]);
            _freeLists.SetCount(CatalogList.Actors, (int)counts[1]);

            var actors = new ActorTable(_actorRecords);
            var resolver = new OrderSlotResolver(_store, actors, orders, _freeLists, _visible, _registers, NoEffectReferences.Instance);
            ScriptEvents? events = null;
            _movement = new RecordingMovement(() => events!);
            _world = new GameWorld(_store, actors, _registers, new TriggerTable(0), new LoggedScriptWorld(_ => { }), resolver)
            {
                Map = LoadMap(),
                MovementHost = _movement,
            };
            events = new ScriptEvents(new ScriptMachine(library, new ScriptHost(_registers, _store, new NoText(), _world, () => 0)), _world);
            LoadEngineWords();
        }

        private sealed class NoText : IScriptText
        {
            public void Print(ReadOnlySpan<byte> text, int mode) { }
            public void PrintValue(int value, int mode) { }
            public void NewLine() { }
            public void Continue() { }
            public int YesNo() => 0;
            public void ShowPicture(int picture) { }
            public void ClearPicture() { }
            public void MenuLine(int line, ReadOnlySpan<byte> text) { }
            public int MenuChoice() => 1;
        }

        /// <summary>The visible records' fields the original read (auxiliary visible_N_x, y, z, flags).</summary>
        private void LoadVisiblePositions()
        {
            var records = new Dictionary<int, VisibleRecord>();
            foreach (var p in _auxiliary.EnumerateObject())
            {
                if (VisibleKey().Match(p.Name) is not { Success: true } v || v.Groups[2].Value == "actor")
                {
                    continue;
                }
                var index = int.Parse(v.Groups[1].Value, CultureInfo.InvariantCulture);
                var record = _visible.Get(index);
                var value = Long(_auxiliary, p.Name);
                _visible.Set(index, v.Groups[2].Value switch
                {
                    "x" => record with { X = (ushort)value },
                    "y" => record with { Y = (ushort)value },
                    "z" => record with { Z = (sbyte)value },
                    _ => record with { Flags = (byte)value },
                });
            }
        }

        private const int PlaneSize = 1568;

        /// <summary>The map: the two flag planes of the projection (bit x * 98 + y, flags 40 and 80), then the bytes the original read.</summary>
        private RegionGrid LoadMap()
        {
            var planes = _values.Bytes(_input, "map_flags");
            var cells = new byte[RegionGrid.Cells];
            for (var x = 0; x < RegionGrid.Width; x++)
            {
                for (var y = 0; y < RegionGrid.Height; y++)
                {
                    var bit = x * RegionGrid.Height + y;
                    cells[y * RegionGrid.Width + x] = (byte)(((planes[bit / 8] >> (bit % 8)) & 1) * RegionGrid.Flag40
                        | ((planes[PlaneSize + bit / 8] >> (bit % 8)) & 1) * RegionGrid.Flag80);
                }
            }
            foreach (var p in _auxiliary.EnumerateObject())
            {
                if (MapKey().Match(p.Name) is { Success: true } m)
                {
                    cells[Map(m)] = (byte)Long(_auxiliary, p.Name);
                }
            }
            return new RegionGrid(cells);
        }

        private byte[] MapPlanes()
        {
            var map = _world.Map!;
            var planes = new byte[2 * PlaneSize];
            for (var x = 0; x < RegionGrid.Width; x++)
            {
                for (var y = 0; y < RegionGrid.Height; y++)
                {
                    var bit = x * RegionGrid.Height + y;
                    if ((map[x, y] & RegionGrid.Flag40) != 0)
                    {
                        planes[bit / 8] |= (byte)(1 << (bit % 8));
                    }
                    if ((map[x, y] & RegionGrid.Flag80) != 0)
                    {
                        planes[PlaneSize + bit / 8] |= (byte)(1 << (bit % 8));
                    }
                }
            }
            return planes;
        }

        /// <summary>The engine words the teleports read: the view origin and the region (DS:1178, 117A, 117C), the party tiles (DS:0546).</summary>
        private void LoadEngineWords()
        {
            if (Words("ds_1178") is { } view)
            {
                _world.Engine.View.X = (short)(view[0] | view[1] << 8);
                _world.Engine.View.Y = (short)(view[2] | view[3] << 8);
                _world.Region = (short)(view[4] | view[5] << 8);
            }
            var tiles = Words("ds_0546") ?? [];
            for (var member = 0; member < tiles.Length / 4; member++)
            {
                _world.Placer.PartyTiles[member] = ((short)(tiles[4 * member] | tiles[4 * member + 1] << 8), (short)(tiles[4 * member + 2] | tiles[4 * member + 3] << 8));
            }
            // DS:1168 is read only for a party member that is not the selected one
            if (Words("ds_1168") is { } followers)
            {
                _world.PlaceFollowers = followers[0] != 0;
            }
        }

        private long[]? Words(string name) => _auxiliary.TryGetProperty(name, out _) ? _values.Ints(_auxiliary, name) : null;

        private long Long(JsonElement state, string name) => _values.Ints(state, name)[0];

        private static int Map(System.Text.RegularExpressions.Match m) => int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) * RegionGrid.Width
            + int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);

        private JsonElement Controlled => _case.GetProperty("provenance").GetProperty("controlled_arguments");

        private int Argument(string name) => Controlled.GetProperty(name).GetInt32();

        /// <summary>actor_teleport (exe 0x6AA8F) with the arguments the case was controlled with.</summary>
        public string? Teleport()
        {
            var result = _world.Teleports.Actor(Argument("actor"), Argument("region"), Argument("tile_x"), Argument("tile_y"), (byte)Argument("post_service"),
                Argument("search"));
            return Finish(result);
        }

        /// <summary>actor_teleport_party (exe 0x6AC07).</summary>
        public string? TeleportParty()
        {
            var result = _world.Teleports.Party(Argument("region"), Argument("tile_x"), Argument("tile_y"));
            return Finish(result);
        }

        /// <summary>
        /// Teleport (exe 0xB67E) to region 255: the handler's call (the operands and their order, the maintainers' notes (not published)) is checked, then
        /// the removal it makes of the actor (sub_2E839, exe 0x23C39: the visible list, the map, the catalog and free lists, the
        /// order list, the actor record and pool) is compared with every projected cell of the original.
        /// </summary>
        public string? TportDespawn()
        {
            var script = _case.GetProperty("provenance");
            var spy = new Recorder { Inner = _world };
            var machine = new ScriptMachine(_library, new ScriptHost(_registers, _store, new NoText(), spy, () => 0));
            using var vmCase = VmCase();
            var vm = new VmReplayState(vmCase.RootElement, _pool, _library);
            var state = Merge();
            if (vm.Hydrate(machine, state.RootElement) is { } why)
            {
                return "not replayable: " + why;
            }
            machine.Invoke(0x5E);
            if (!spy.Teleports.SequenceEqual([(47, 255, 20, 20, 1)]))
            {
                return $"the handler asked for [{string.Join("; ", spy.Teleports)}], not (47, 255, 20, 20, search 1)";
            }
            // the removal is the world's own (ActorRemoval): the host sees only the teleport's preparation and refresh
            if (!_movement.Calls.SequenceEqual(["prepare", "refresh"]))
            {
                return $"the handler made the host calls [{string.Join("; ", _movement.Calls)}], not [prepare; refresh]";
            }
            var differences = new List<string>();
            CompareState(differences);
            CompareAuxiliary(differences);
            return differences.Count == 0 ? null : string.Join("; ", differences.Take(12));
        }

        /// <summary>The input and auxiliary cells in one object (the script machine's cells are auxiliary in this scope).</summary>
        private JsonDocument Merge()
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                foreach (var p in _input.EnumerateObject().Concat(_auxiliary.EnumerateObject()))
                {
                    writer.WritePropertyName(p.Name);
                    p.Value.WriteTo(writer);
                }
                writer.WriteEndObject();
            }
            return JsonDocument.Parse(stream.ToArray());
        }

        /// <summary>
        /// The memory map the script machine's replay state resolves cell pointers with, made from the world case's field list: a field
        /// in the image is at its segment * 16 + offset above the load segment (0x810); the far-pointer fields are not cells a handler
        /// is given.
        /// </summary>
        private JsonDocument VmCase()
        {
            const int LoadBase = 0x8100;
            var cells = new List<object>();
            foreach (var field in _case.GetProperty("auxiliary_fields").EnumerateArray())
            {
                var location = field.GetProperty("location");
                if (location.GetProperty("base").GetString() != "image" || !location.TryGetProperty("segment", out _))
                {
                    continue;
                }
                var width = field.GetProperty("type").GetString()![^2..] switch { "32" => 4, "16" => 2, _ => 1 };
                cells.Add(new
                {
                    name = field.GetProperty("name").GetString(),
                    linear = location.GetProperty("segment").GetInt32() * 16 + location.GetProperty("offset").GetInt32() + LoadBase,
                    size = (field.TryGetProperty("count", out var count) ? count.GetInt32() : 1) * width,
                });
            }
            return JsonDocument.Parse(JsonSerializer.Serialize(new { memory_map = cells, script_chunks = Array.Empty<object>() }));
        }

        private string? Finish(int returned)
        {
            var differences = new List<string>();
            if (_case.GetProperty("expected").GetProperty("return_value") is { ValueKind: JsonValueKind.Number } ret && ret.GetInt64() != returned)
            {
                differences.Add($"return {returned} (original {ret.GetInt64()})");
            }
            CompareState(differences);
            CompareAuxiliary(differences);
            return differences.Count == 0 ? null : string.Join("; ", differences.Take(12));
        }

        /// <summary>The cell's value after the call: the case's changed value, else the one it started with.</summary>
        private long[] After(string name) => _expectedSet.TryGetProperty(name, out _) ? _values.Ints(_expectedSet, name) : _values.Ints(_input, name);

        private static void Check(List<string> differences, string what, long ours, long theirs)
        {
            if (ours != theirs)
            {
                differences.Add($"{what} = {ours} (original {theirs})");
            }
        }

        private void CompareState(List<string> differences)
        {
            var orders = _world.Orders;
            foreach (var p in _input.EnumerateObject())
            {
                var name = p.Name;
                if (NameKey().IsMatch(name))
                {
                    Check(differences, name, _registers.Read(Convert.ToInt32(name[5..], 16)), After(name)[0]);
                }
                else if (ActorKey().Match(name) is { Success: true } a && ActorFields.TryGetValue(a.Groups[2].Value, out var f))
                {
                    var at = int.Parse(a.Groups[1].Value, CultureInfo.InvariantCulture) * ActorTable.RecordSize + f.Offset;
                    Check(differences, name, Read(_actorRecords.AsSpan(at), f.Width, f.Signed), After(name)[0]);
                }
                else if (OrderKey().Match(name) is { Success: true } o && Array.Find(OrderFields, f => f.Name == o.Groups[2].Value) is { Name: not null } of)
                {
                    var slot = int.Parse(o.Groups[1].Value, CultureInfo.InvariantCulture);
                    Check(differences, name, Read(orders.Record(slot)[of.Offset..], of.Width, of.Signed), After(name)[0]);
                }
                else if (VisibleKey().Match(name) is { Success: true } v)
                {
                    Check(differences, name, _visible.Owner(int.Parse(v.Groups[1].Value, CultureInfo.InvariantCulture)), After(name)[0]);
                }
                else
                {
                    switch (name)
                    {
                        case "active_order_head":
                            Check(differences, name, orders.Head, After(name)[0]);
                            break;
                        case "free_lists":
                            Compare(differences, name, [_freeLists.Head(CatalogList.OrderSlots), _freeLists.Head(CatalogList.Reserved),
                                _freeLists.Head(CatalogList.Actors), _store.FreeItemRecord], After(name));
                            break;
                        case "catalog_counts":
                            Compare(differences, name, [_freeLists.Count(CatalogList.Reserved), _freeLists.Count(CatalogList.Actors)], After(name));
                            break;
                        case "object_catalog":
                            Compare(differences, name, _store.Catalog.ToArray().Select(b => (long)b).ToArray(), After(name));
                            break;
                        case "map_flags":
                            Compare(differences, name, MapPlanes().Select(b => (long)b).ToArray(), After(name));
                            break;
                        case "party_guest_joined":
                            Check(differences, name, _store.Party.GuestJoined ? 1 : 0, After(name)[0] != 0 ? 1 : 0);
                            break;
                        case "party_guest_handle":
                            Check(differences, name, _store.Party.GuestHandle, After(name)[0]);
                            break;
                        default:
                            if (name.StartsWith("pool_", StringComparison.Ordinal))
                            {
                                var kind = int.Parse(name[5..], CultureInfo.InvariantCulture);
                                Compare(differences, name, _store.Pool((ObjectKind)kind)!.Select(b => (long)b).ToArray(), After(name));
                            }
                            else if (_expectedSet.TryGetProperty(name, out _))
                            {
                                differences.Add($"{name} changed in the original and is not modelled");
                            }
                            break;
                    }
                }
            }
        }

        private static void Compare(List<string> differences, string name, long[] ours, long[] theirs)
        {
            if (ours.Length != theirs.Length)
            {
                differences.Add($"{name} has {ours.Length} cells (original {theirs.Length})");
                return;
            }
            for (var i = 0; i < ours.Length; i++)
            {
                if (ours[i] != theirs[i])
                {
                    differences.Add($"{name}[{i}] = {ours[i]} (original {theirs[i]})");
                    return;
                }
            }
        }

        /// <summary>The auxiliary cells: the map bytes, the visible records, the view and the party tiles are modelled; any other changed cell is listed.</summary>
        private void CompareAuxiliary(List<string> differences)
        {
            var unmodelled = new List<string>();
            foreach (var p in _auxiliary.EnumerateObject())
            {
                var name = p.Name;
                var after = _expectedAuxiliarySet.TryGetProperty(name, out _) ? _values.Ints(_expectedAuxiliarySet, name) : _values.Ints(_auxiliary, name);
                if (MapKey().Match(name) is { Success: true } m)
                {
                    Check(differences, name, _world.Map![int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                        int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)], after[0]);
                }
                else if (VisibleKey().Match(name) is { Success: true } v && v.Groups[2].Value != "actor")
                {
                    var record = _visible.Get(int.Parse(v.Groups[1].Value, CultureInfo.InvariantCulture));
                    Check(differences, name, v.Groups[2].Value switch { "x" => record.X, "y" => record.Y, "z" => record.Z, _ => record.Flags }, after[0]);
                }
                else if (name == "ds_1f72")
                {
                    Check(differences, name, _visible.Count, after[0] | (after.Length > 1 ? after[1] << 8 : 0));
                }
                else if (name == "ds_0546")
                {
                    var members = after.Length / 4;
                    for (var member = 0; member < members; member++)
                    {
                        var theirs = ((short)(after[4 * member] | after[4 * member + 1] << 8), (short)(after[4 * member + 2] | after[4 * member + 3] << 8));
                        if (_world.Placer.PartyTiles[member] != theirs)
                        {
                            differences.Add($"party tile {member} = {_world.Placer.PartyTiles[member]} (original {theirs})");
                        }
                    }
                }
                else if (name == "ds_1178")
                {
                    var theirs = ((short)(after[0] | after[1] << 8), (short)(after[2] | after[3] << 8), (short)(after[4] | after[5] << 8));
                    var ours = (_world.Engine.View.X, _world.Engine.View.Y, _world.Region);
                    if (ours != theirs)
                    {
                        differences.Add($"the view and region {ours} (original {theirs})");
                    }
                }
                else if (!_values.Ints(_auxiliary, name).SequenceEqual(after))
                {
                    unmodelled.Add(name);
                }
            }
            if (unmodelled.Count > 0)
            {
                _log($"  {unmodelled.Count} auxiliary cells changed in the original and are not modelled (UI and video state): {string.Join(" ", unmodelled.Take(40))}");
            }
        }
    }
}
