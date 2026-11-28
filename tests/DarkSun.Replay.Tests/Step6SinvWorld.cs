using System.Buffers.Binary;
using System.Text.Json.Nodes;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Replay.Tests;

/// <summary>
/// The C# world a step-6 inventory case describes: the combat world (<see cref="CombatInputWorld"/>) with the typed item and character rows
/// of the case, the effect list and the inventory screen's cells written from a checkpoint's expanded state, and the projection read back
/// for comparison with a later checkpoint. Part "sinv".
/// </summary>
internal sealed class Step6SinvWorld
{
    private readonly Step6Case _case;
    private readonly CombatInputWorld _inner;

    private Step6SinvWorld(Step6Case source, CombatInputWorld inner)
    {
        (_case, _inner) = (source, inner);
    }

    public GameWorld World => _inner.World;

    public CharacterInventory Inventory => World.Inventory;

    /// <summary>The save to restore: the maintainers' saved game SAVE01.SAV (not published) found upward from the test binaries.</summary>
    public static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    /// <summary>Restores the party save and writes the checkpoint's cells.</summary>
    public static Step6SinvWorld Build(Step6Case source, string folder, string save, int checkpoint)
    {
        var state = source.States[checkpoint];
        var inner = CombatInputWorld.Build(folder, save, state, source.Root["load_segment"]!.GetValue<int>());
        var built = new Step6SinvWorld(source, inner);
        built.Apply(state);
        return built;
    }

    // ---- the overlay

    /// <summary>Writes the typed rows, the effect list and the inventory cells of a state.</summary>
    public void Apply(JsonObject state)
    {
        _inner.Apply(state);
        ApplyRows(state, "items", ObjectKind.Item);
        ApplyRows(state, "characters", ObjectKind.Character);
        ApplyFreeLists(state);
        ApplyInventory(state["inventory"]!.AsObject());
    }

    private void ApplyRows(JsonObject state, string list, ObjectKind kind)
    {
        var layout = _case.Types[list]!.AsObject();
        var stride = layout["stride"]!.GetValue<int>();
        var pool = World.Objects.Pool(kind)!;
        foreach (var row in state[list]!.AsArray())
        {
            var index = row!["index"]!.GetValue<int>();
            foreach (var field in layout["fields"]!.AsArray())
            {
                var name = field![1]!.GetValue<string>();
                if (row.AsObject().TryGetPropertyValue(name, out var cell) && cell is not null)
                {
                    Put(pool.AsSpan(index * stride + field[0]!.GetValue<int>()), field[2]!.GetValue<string>(), cell.GetValue<long>());
                }
            }
        }
    }

    private void ApplyFreeLists(JsonObject state)
    {
        var lists = World.Resolver.FreeLists;
        var heads = state["free_lists"]!.AsArray();
        lists.SetHead(CatalogList.OrderSlots, heads[0]!.GetValue<short>());
        lists.SetHead(CatalogList.Reserved, heads[1]!.GetValue<short>());
        lists.SetHead(CatalogList.Actors, heads[2]!.GetValue<short>());
        World.Objects.FreeItemRecord = heads[3]!.GetValue<short>();
        var counts = state["catalog_counts"]!.AsArray();
        lists.SetCount(CatalogList.Reserved, counts[0]!.GetValue<short>());
        lists.SetCount(CatalogList.Actors, counts[1]!.GetValue<short>());
    }

    private void ApplyInventory(JsonObject inventory)
    {
        var s = Inventory.State;
        s.SelectedActor = inventory["selected_actor"]!.GetValue<short>();
        s.SecondaryOwner = inventory["secondary_owner"]!.GetValue<short>();
        s.HeldOwner = inventory["held_owner"]!.GetValue<short>();
        s.HeldNode = inventory["held_node"]!.GetValue<short>();
        s.Currency = inventory["currency"]!.GetValue<uint>();
        var words = inventory["selection_words"]!.AsArray();
        for (var i = 0; i < 5; i++)
        {
            s.SelectionWords[i] = words[i]!.GetValue<short>();
        }
        var graphs = inventory["graphs"]!.AsArray();
        for (var i = 0; i < 4; i++)
        {
            if (graphs[i]!["graph"] is JsonObject graph)
            {
                WriteGraph(s.CharacterGraphs[i], graph);
            }
        }
        if (inventory["held_graph"] is JsonObject held)
        {
            WriteGraph(s.HeldGraph, held);
        }
        s.CellMapPresent = inventory["cell_map_pointer"]!["present"]!.GetValue<bool>();
        var map = inventory["cell_map"]!.AsArray();
        for (var i = 0; i < map.Count && i < InventoryState.Cells; i++)
        {
            s.CellMap[i] = map[i]!.GetValue<short>();
        }
    }

    private static void WriteGraph(byte[] buffer, JsonObject graph)
    {
        foreach (var node in graph["nodes"]!.AsArray())
        {
            var at = node!["index"]!.GetValue<int>() * 10;
            buffer[at] = (byte)node["operation"]!.GetValue<int>();
            buffer[at + 1] = (byte)node["parent_or_count"]!.GetValue<int>();
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(at + 2), node["kind"]!.GetValue<ushort>());
            BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan(at + 4), node["pool_index"]!.GetValue<short>());
            BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan(at + 6), node["attachment_field"]!.GetValue<short>());
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(at + 8), node["payload"]!.GetValue<ushort>());
        }
    }

    // ---- the projection

    /// <summary>Every difference between the world and a checkpoint's expanded state, over the cells this part models.</summary>
    public List<string> Differences(JsonObject expected)
    {
        var differences = _inner.Differences(expected, only: ["combat", "catalog", "random_state", "death_count"]);
        CompareRows(expected, "items", ObjectKind.Item, differences);
        CompareRows(expected, "characters", ObjectKind.Character, differences);
        CompareEffects(expected, differences);
        CompareFreeLists(expected, differences);
        CompareInventory(expected["inventory"]!.AsObject(), differences);
        return differences;
    }

    private void CompareRows(JsonObject expected, string list, ObjectKind kind, List<string> differences)
    {
        var layout = _case.Types[list]!.AsObject();
        var stride = layout["stride"]!.GetValue<int>();
        var pool = World.Objects.Pool(kind)!;
        foreach (var row in expected[list]!.AsArray())
        {
            var index = row!["index"]!.GetValue<int>();
            foreach (var field in layout["fields"]!.AsArray())
            {
                var name = field![1]!.GetValue<string>();
                if (row.AsObject().TryGetPropertyValue(name, out var cell) && cell is not null)
                {
                    var type = field[2]!.GetValue<string>();
                    var got = Get(pool.AsSpan(index * stride + field[0]!.GetValue<int>()), type);
                    if (got != cell.GetValue<long>())
                    {
                        differences.Add($"{list}[{index}].{name}: original {cell}, C# {got}");
                    }
                }
            }
        }
    }

    private void CompareEffects(JsonObject expected, List<string> differences)
    {
        var table = World.Effects!.Table;
        if (table.Count != expected["effect_count"]!.GetValue<int>())
        {
            differences.Add($"effect_count: original {expected["effect_count"]}, C# {table.Count}");
        }
        foreach (var row in expected["effects"]!.AsArray().Take(table.Count))
        {
            var i = row!["index"]!.GetValue<int>();
            (string, long)[] cells =
            [("owner", table.Owner(i)), ("source", table.Source(i)), ("parameter", table.Parameter(i)), ("kind", table.Kind(i)),
             ("serial", table.Serial(i)), ("countdown", table.Countdown(i)), ("auxiliary", table.Auxiliary(i))];
            differences.AddRange(cells.Where(c => c.Item2 != row[c.Item1]!.GetValue<long>()).Select(c => $"effects[{i}].{c.Item1}: original {row[c.Item1]}, C# {c.Item2}"));
        }
    }

    private void CompareFreeLists(JsonObject expected, List<string> differences)
    {
        var lists = World.Resolver.FreeLists;
        long[] got = [lists.Head(CatalogList.OrderSlots), lists.Head(CatalogList.Reserved), lists.Head(CatalogList.Actors), World.Objects.FreeItemRecord];
        var want = expected["free_lists"]!.AsArray();
        for (var i = 0; i < 4; i++)
        {
            if (got[i] != want[i]!.GetValue<long>())
            {
                differences.Add($"free_lists[{i}]: original {want[i]}, C# {got[i]}");
            }
        }
        var counts = expected["catalog_counts"]!.AsArray();
        if (lists.Count(CatalogList.Reserved) != counts[0]!.GetValue<int>() || lists.Count(CatalogList.Actors) != counts[1]!.GetValue<int>())
        {
            differences.Add($"catalog_counts: original {counts[0]},{counts[1]}, C# {lists.Count(CatalogList.Reserved)},{lists.Count(CatalogList.Actors)}");
        }
    }

    private void CompareInventory(JsonObject expected, List<string> differences)
    {
        var s = Inventory.State;
        void Check(string name, long original, long got)
        {
            if (original != got)
            {
                differences.Add($"inventory.{name}: original {original}, C# {got}");
            }
        }
        Check("selected_actor", expected["selected_actor"]!.GetValue<long>(), s.SelectedActor);
        Check("secondary_owner", expected["secondary_owner"]!.GetValue<long>(), s.SecondaryOwner);
        Check("held_owner", expected["held_owner"]!.GetValue<long>(), s.HeldOwner);
        Check("held_node", expected["held_node"]!.GetValue<long>(), s.HeldNode);
        Check("currency", expected["currency"]!.GetValue<long>(), s.Currency);
        var words = expected["selection_words"]!.AsArray();
        for (var i = 0; i < 5; i++)
        {
            Check($"selection_words[{i}]", words[i]!.GetValue<long>(), s.SelectionWords[i]);
        }
        // cells 0..3 and 30..35 of the map are heap residue that a rebuild never writes
        var map = expected["cell_map"]!.AsArray();
        for (var i = 4; i < map.Count; i++)
        {
            if (i is >= 4 and < 30 or >= 36)
            {
                Check($"cell_map[{i}]", map[i]!.GetValue<long>(), s.CellMap[i]);
            }
        }
        var graphs = expected["graphs"]!.AsArray();
        for (var i = 0; i < 4; i++)
        {
            if (graphs[i]!["graph"] is JsonObject graph)
            {
                CompareGraph($"graphs[{i}]", s.CharacterGraphs[i], graph, differences);
            }
        }
        if (expected["held_graph"] is JsonObject held)
        {
            CompareGraph("held_graph", s.HeldGraph, held, differences);
        }
    }

    // the nodes up to the terminator; the stale rows after it are the original's buffer residue
    private static void CompareGraph(string name, byte[] buffer, JsonObject graph, List<string> differences)
    {
        var count = graph["count"]!.GetValue<int>();
        foreach (var node in graph["nodes"]!.AsArray().Take(count + 1))
        {
            var i = node!["index"]!.GetValue<int>();
            var at = i * 10;
            (string, long, long)[] cells =
            [("operation", node["operation"]!.GetValue<long>(), (sbyte)buffer[at]),
             ("parent_or_count", node["parent_or_count"]!.GetValue<long>(), (sbyte)buffer[at + 1]),
             ("kind", node["kind"]!.GetValue<long>(), BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(at + 2))),
             ("pool_index", node["pool_index"]!.GetValue<long>(), BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(at + 4))),
             ("attachment_field", node["attachment_field"]!.GetValue<long>(), BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(at + 6)))];
            differences.AddRange(cells.Where(c => c.Item2 != c.Item3).Select(c => $"inventory.{name}[{i}].{c.Item1}: original {c.Item2}, C# {c.Item3}"));
        }
    }

    // ---- typed cells

    private static int Width(string type) => type[1..] switch { "8" => 1, "16" => 2, _ => 4 };

    private static long Get(ReadOnlySpan<byte> at, string type) => WorldFieldTables.Read(at, Width(type), type[0] == 'i');

    private static void Put(Span<byte> at, string type, long value)
    {
        switch (Width(type))
        {
            case 1: at[0] = (byte)value; break;
            case 2: BinaryPrimitives.WriteInt16LittleEndian(at, (short)value); break;
            default: BinaryPrimitives.WriteInt32LittleEndian(at, (int)value); break;
        }
    }
}
