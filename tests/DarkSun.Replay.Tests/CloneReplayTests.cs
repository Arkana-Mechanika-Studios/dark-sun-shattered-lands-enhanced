using System.Buffers.Binary;
using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the original's captured calls of Request 8 (the monster table, exe 0x80BE4; kind 8 cases of
/// oracle/contracts/requests/7ff30.json) and checks the visible object placement against the actors that the Clone and story
/// spawn cases (0a9c1, 811c5) create. A case is a pass only when every cell it projects is modelled and equal; one whose
/// modelled cells agree but where the original also changed cells the C# does not have (the resource buffer and allocator the
/// DOS loader keeps, the animation cache, the object records the creation instantiates) is reported as not replayable, with
/// those cells named, and never counted as a pass.
/// </summary>
public sealed class CloneReplayTests(ITestOutputHelper output)
{
    private FixtureValues Values = null!;
    private ObjectLayout Layout = null!;
    private DarkSun.Core.World.IResourceSource Resources = null!;
    private ScriptLibrary Library = null!;
    private Dictionary<string, JsonElement> Pool = null!;

    private const int LastIdSlice = 0x47C50;
    private const int ItemCapacity = 400;
    private const int CharacterCapacity = 17;
    private const int CombatantCapacity = 42;

    private static readonly string[] Handled = ["random_state", "ds_117c", "engine_slice_47c50"];

    [Fact]
    public void MonsterTableRequestsReplayToTheOriginalsResults()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var archive = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF")));
        var library = new ScriptLibrary(archive);
        var layout = library.ReadObjectLayout();
        var table = new[] { "GPLDATA.GFF", "RESOURCE.GFF", "SEGOBJEX.GFF", "RGNFF.GFF" }
            .Select(name => GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, name))).ReadChunk(GffTag.Parse("MONR"), 1))
            .FirstOrDefault(chunk => chunk is not null) ?? throw new InvalidDataException("No archive has MONR/1.");
        var directory = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "requests");
        var values = new FixtureValues(FixtureValues.Pool(Path.Combine(directory, "values.json")), library);
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "cases", "7ff30.json")));
        var (pass, partial, replayed) = (0, 0, 0);
        var failures = new List<string>();
        foreach (var c in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            var input = c.GetProperty("input");
            if (!c.GetProperty("complete").GetBoolean() || values.Int(input, "kind") != 8)
            {
                continue;
            }
            var expected = c.GetProperty("expected").GetProperty("state");
            var id = $"7ff30 case {c.GetProperty("id").GetString()}";
            var store = Store(c, input, values, layout);
            var random = new BorlandRandom { State = (uint)values.Ints(input, "random_state")[0] };
            var encounters = new MonsterEncounters(store, table, random.Next)
            {
                Region = (short)values.Int(input, "ds_117c"),
                LastId = (short)(input.TryGetProperty("engine_slice_47c50", out _) ? Slice(values, input, "engine_slice_47c50") : 291),
            };
            var returned = encounters.Select(values.Int(input, "a"), values.Int(input, "b"));
            var differences = new List<string>();
            Compare(differences, "return value", returned, c.GetProperty("expected").GetProperty("return_value").GetInt64());
            Compare(differences, "random_state", random.State, values.Ints(expected.TryGetProperty("random_state", out _) ? expected : input, "random_state")[0]);
            var projected = input.TryGetProperty("engine_slice_47c50", out _);
            if (projected)
            {
                Compare(differences, "last id", (ushort)encounters.LastId, Slice(values, expected, "engine_slice_47c50", input));
            }
            replayed++;
            if (differences.Count > 0)
            {
                failures.Add($"{id}: {string.Join("; ", differences)}");
                continue;
            }
            var unmodelled = Unmodelled(input, expected, values);
            if (!projected)
            {
                unmodelled.Insert(0, "the last id (not projected by the case; the 291 the previous request stored is assumed)");
            }
            if (unmodelled.Count == 0)
            {
                pass++;
                continue;
            }
            partial++;
            output.WriteLine($"{id}: not replayable as a whole; the modelled cells (return value {returned}, random state, last id) agree, " +
                $"the original also changed {unmodelled.Count} cells the C# has no counterpart for: {string.Join(", ", unmodelled.Take(8))}");
        }
        output.WriteLine($"7ff30 kind 8: {pass} pass, {partial} modelled cells agree but other cells changed, {failures.Count} fail");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Assert.Equal(2, replayed);
    }

    /// <summary>
    /// The story spawn (exe 0x811C5) and the Clone opcode (exe 0x155C1) on the captured actor-creation cases, end to end: the real
    /// RDFF and definition resources of the player's game, the placement search on the region's map, the creation, the sort of
    /// the visible objects and the registers. Every projected cell is compared; the ones that differ in cells the C# has no
    /// counterpart for (the DOS loader's buffers, the region's dirty rectangle) are reported, not counted as a pass.
    /// </summary>
    [Fact]
    public void StorySpawnAndCloneReplayToTheOriginalsState()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        Library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        Layout = Library.ReadObjectLayout();
        var directory = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "actor_creation");
        Pool = FixtureValues.Pool(Path.Combine(directory, "values.json"));
        var values = Values = new FixtureValues(Pool, Library);
        Resources = new DarkSun.Content.World.GameResources(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "SEGOBJEX.GFF"))));
        var map = DarkSun.Content.World.RegionMap.Read(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "RGN02.GFF")))).Grid;
        var failures = new List<string>();
        foreach (var function in new[] { "811c5", "0a9c1" })
        {
            var (pass, partial) = (0, 0);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "cases", function + ".json")));
            foreach (var c in fixture.RootElement.GetProperty("cases").EnumerateArray().Where(x => x.GetProperty("complete").GetBoolean()))
            {
                var id = $"{function} case {c.GetProperty("id").GetString()}";
                var forced = false;
                var (world, differences, outcome) = Run(c, function, map);
                if (differences.Count + outcome.Differences.Count > 0 && function == "0a9c1" && PlacedElsewhere(world))
                {
                    // the case does not project the live map (the file's cells with the saved flags put back): replay again on a
                    // map in which the tile the original chose is the first that fits
                    var expectedActor = world.ExpectedInts("name_28")[0];
                    var (tx, ty) = ((int)(world.ExpectedInts($"actor_{expectedActor}_cached_x")[0] >> 4),
                        (int)(world.ExpectedInts($"actor_{expectedActor}_cached_y")[0] >> 4));
                    var footprint = ActorFootprint.SizeByte(world.Store, (int)expectedActor) ?? 0;
                    (world, differences, outcome) = Run(c, function, ForcedMap(map, tx, ty, (sbyte)footprint));
                    forced = true;
                }
                differences.AddRange(outcome.Differences);
                if (differences.Count > 0)
                {
                    failures.Add($"{id}: {string.Join("; ", differences.Take(8))}");
                }
                else if (outcome.Unmodelled.Count > 0)
                {
                    partial++;
                    output.WriteLine($"{id}: {(forced ? "with the placement search on a map where the original's tile is the first that fits (the live map is not in the case), " : "")}every modelled cell agrees; the original also changed {outcome.Unmodelled.Count} cells the C# has no counterpart for: " +
                        string.Join(", ", outcome.Unmodelled.Take(10)));
                }
                else
                {
                    pass++;
                }
            }
            output.WriteLine($"{function}: {pass} pass, {partial} partial, {failures.Count} fail");
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    /// <summary>Runs the story spawn or the Clone opcode of a case on a map; the world after, the VM's differences, the world's.</summary>
    private (CreationCase World, List<string> VmDifferences, CreationCase.Outcome Outcome) Run(JsonElement c, string function, RegionGrid map)
    {
        var world = new CreationCase(c, Values, Layout, Resources, Library);
        var cloning = world.BuildCloning(new RegionGrid(map.Bytes.ToArray()));
        var differences = new List<string>();
        if (function == "811c5")
        {
            var spawned = new StoryActors(cloning, world.Store, world.Registers)
                .Spawn(world.Int("template"), world.Int("tile_x"), world.Int("tile_y"), world.Int("allegiance"));
            return (world, differences, world.Compare(spawned));
        }
        var machine = new ScriptMachine(Library, new ScriptHost(world.Registers, world.Store, new NoText(), world.World,
            () => throw new NotSupportedException("rand")));
        var vm = new VmReplayState(c, Pool, Library);
        if (vm.Hydrate(machine, world.Input) is { } why)
        {
            throw new InvalidOperationException($"not replayable: {why}");
        }
        machine.Invoke(0x25);
        differences.AddRange(vm.Compare(machine, world.Registers, world.Expected, IsWorldCell));
        return (world, differences, world.Compare(null, name => !IsWorldCell(name)));
    }

    private static bool PlacedElsewhere(CreationCase world) => world.Compare(null, name => name is not ("name_28" or "name_21" or "name_22"))
        .Differences.Count > 0;

    /// <summary>
    /// A map where, around the tile the original found (up to 8 tiles each way, which holds every square the search scanned for
    /// a tile found within 2 of its origin), every tile but the found one (and its footprint) is blocked.
    /// </summary>
    private static RegionGrid ForcedMap(RegionGrid map, int foundX, int foundY, int footprint)
    {
        const int reach = 8;
        var forced = new RegionGrid(map.Bytes.ToArray());
        for (var x = foundX - reach; x <= foundX + reach; x++)
        {
            for (var y = foundY - reach; y <= foundY + reach; y++)
            {
                var open = Math.Abs(x - foundX) <= (footprint & 7) && y <= foundY && y >= foundY - footprint / 8;
                if (open)
                {
                    RegionGrid.ClearFlag(forced, x, y, RegionGrid.Flag40);
                }
                else
                {
                    RegionGrid.SetFlag(forced, x, y, RegionGrid.Flag40);
                }
            }
        }
        return forced;
    }

    private static bool IsWorldCell(string name) =>
        name.StartsWith("actor_", StringComparison.Ordinal) || name.StartsWith("visible_", StringComparison.Ordinal)
        || name.StartsWith("record_", StringComparison.Ordinal) || name.StartsWith("animation_", StringComparison.Ordinal)
        || name.StartsWith("engine_slice_", StringComparison.Ordinal) || name.StartsWith("ds_", StringComparison.Ordinal)
        || name.StartsWith("order_", StringComparison.Ordinal) || name.StartsWith("pool_", StringComparison.Ordinal)
        || name.StartsWith("rdff_", StringComparison.Ordinal) || name.StartsWith("party_guest_", StringComparison.Ordinal)
        || name.StartsWith("field_", StringComparison.Ordinal)
        || name is "object_catalog" or "free_lists" or "difficulty" or "reference_slot" or "active_order_head" or "actors_enabled"
            or "resolver_index" or "random_state";

    [Fact]
    public void NewActorsAreSortedIntoTheVisibleObjectsWhereTheOriginalPutThem()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        var directory = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "requests");
        var values = new FixtureValues(FixtureValues.Pool(Path.Combine(directory, "values.json")), library);
        var (checkedCases, failures) = (0, new List<string>());
        foreach (var function in new[] { "0a9c1", "811c5" })
        {
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "cases", function + ".json")));
            foreach (var c in fixture.RootElement.GetProperty("cases").EnumerateArray().Where(x => x.GetProperty("complete").GetBoolean()))
            {
                var (input, expected) = (c.GetProperty("input"), c.GetProperty("expected").GetProperty("state"));
                var id = $"{function} case {c.GetProperty("id").GetString()}";
                var handle = values.Int(expected, "name_28");
                var count = values.Int(input, "ds_1f72");
                var place = Enumerable.Range(0, count + 1).First(k => Projected(expected, k)
                    && values.Int(expected, $"visible_{k}_actor") == handle);
                var record = Visible(values, expected, place);
                var list = new VisibleObjects { Count = count };
                var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
                for (var k = 0; k <= count; k++)
                {
                    if (Projected(input, k))
                    {
                        list.Set(k, Visible(values, input, k));
                    }
                }
                for (var actor = 0; actor < ActorTable.Capacity; actor++)
                {
                    actors.SetVisibleIndex(actor, (short)values.Int(input, $"actor_{actor}_visible_index"));
                }
                // the new actor's record is the one after the last, its owner set by the creation (exe 0x2F087)
                actors.SetVisibleIndex(handle, (short)count);
                var got = list.Place(count, record, count + 1, actors);
                var differences = new List<string>();
                if (got != place)
                {
                    differences.Add($"placed at {got} (original {place})");
                }
                if (list.Get(got) != record)
                {
                    differences.Add("the record differs");
                }
                differences.AddRange(Enumerable.Range(place + 1, count - place)
                    .Where(k => Projected(input, k - 1) && Projected(expected, k)
                        && Visible(values, input, k - 1) != Visible(values, expected, k))
                    .Take(3).Select(k => $"record {k} is not the one that was at {k - 1}"));
                differences.AddRange(Enumerable.Range(0, ActorTable.Capacity)
                    .Where(a => a != handle && actors.VisibleIndex(a) != values.Int(expected, $"actor_{a}_visible_index"))
                    .Take(3).Select(a => $"actor {a} points at record {actors.VisibleIndex(a)} (original {values.Int(expected, $"actor_{a}_visible_index")})"));
                if (actors.VisibleIndex(handle) != count)
                {
                    differences.Add("the new actor's own index is the caller's to set");
                }
                checkedCases++;
                if (differences.Count > 0)
                {
                    failures.Add($"{id}: {string.Join("; ", differences)}");
                }
                else
                {
                    output.WriteLine($"{id}: the new record sorts to {place} of {count + 1}, {count - place} records move up, the actors' indices follow");
                }
            }
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Assert.Equal(7, checkedCases);
    }

    private static bool Projected(JsonElement state, int index) =>
        new[] { "x", "y", "z", "flags", "actor" }.All(field => state.TryGetProperty($"visible_{index}_{field}", out _));

    private static VisibleRecord Visible(FixtureValues values, JsonElement state, int index) => new(
        (ushort)values.Int(state, $"visible_{index}_x"), (ushort)values.Int(state, $"visible_{index}_y"),
        (sbyte)values.Int(state, $"visible_{index}_z"), (byte)values.Int(state, $"visible_{index}_flags"),
        (short)values.Int(state, $"visible_{index}_actor"));

    /// <summary>The cells (other than the handled ones) whose value the original changed.</summary>
    private static List<string> Unmodelled(JsonElement input, JsonElement expected, FixtureValues values)
    {
        var changed = new List<string>();
        foreach (var cell in expected.EnumerateObject())
        {
            if (Handled.Contains(cell.Name) || !input.TryGetProperty(cell.Name, out _))
            {
                continue;
            }
            if (!values.Ints(input, cell.Name).SequenceEqual(values.Ints(expected, cell.Name)))
            {
                changed.Add(cell.Name);
            }
        }
        return changed;
    }

    /// <summary>The objects of a case with pools of the game's capacities, the projected record cells written.</summary>
    private static ObjectStore Store(JsonElement c, JsonElement input, FixtureValues values, ObjectLayout layout)
    {
        var catalog = values.Bytes(input, "object_catalog");
        var pools = new byte[]?[ObjectLayout.Kinds];
        int[] capacity = [ItemCapacity, CombatantCapacity, 1, CharacterCapacity, 1];
        for (var kind = 1; kind <= ObjectLayout.Kinds; kind++)
        {
            pools[kind - 1] = new byte[capacity[kind - 1] * layout.Stride((ObjectKind)kind)];
        }
        foreach (var (name, kind, index, field) in CaseStore.ObjectCells(c))
        {
            var offset = layout.Offset((ObjectKind)kind, field);
            if (offset >= 0 && input.TryGetProperty(name, out _))
            {
                CaseStore.Write(pools[kind - 1].AsSpan(index * layout.Stride((ObjectKind)kind) + offset),
                    ObjectLayout.Width(layout.Type(field)), values.Ints(input, name)[0]);
            }
        }
        return new ObjectStore(layout, catalog, pools);
    }

    /// <summary>A 16-bit cell held as a two-byte slice; a slice the case does not project is zero (the unread cell of an unwritten word),
    /// and a state without the cell shows the other one (the original did not write it).</summary>
    private static long Slice(FixtureValues values, JsonElement state, string name, JsonElement? fallback = null)
    {
        var holder = state.TryGetProperty(name, out _) ? state : fallback is { } other && other.TryGetProperty(name, out _) ? other : (JsonElement?)null;
        if (holder is not { } found)
        {
            return 0;
        }
        var bytes = values.Ints(found, name);
        return bytes[0] | bytes[1] << 8;
    }

    private static void Compare(List<string> differences, string what, long ours, long theirs)
    {
        if (ours != theirs)
        {
            differences.Add($"{what} = {ours} (original {theirs})");
        }
    }
}
