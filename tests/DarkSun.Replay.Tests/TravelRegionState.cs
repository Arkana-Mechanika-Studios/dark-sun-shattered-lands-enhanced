using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using DarkSun.Content.Gff;
using DarkSun.Content.World;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Writes the complete state of a travel case's checkpoint (the maintainers' notes (not published), schema dsun.travel-observation.v1) over the lockstep party world: the
/// region and its map, the actor, order, path, catalog, visible, item, character and combat rows, the free lists, the trigger table and the script
/// variables. The case reader (<see cref="Step6Case"/>) has already merged every checkpoint to a complete state; this is the other half of what the
/// region transition leaves behind, written instead of replayed when a case starts in a region the party was teleported to.
/// </summary>
internal static class TravelRegionState
{
    private static Span<byte> Mutable(ReadOnlySpan<byte> span) => MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(span), span.Length);

    private static long Word(JsonNode? node) => node!.GetValue<long>();

    private static void Put(Span<byte> at, string type, long value)
    {
        switch (type)
        {
            case "i8" or "u8": at[0] = (byte)value; break;
            case "i16" or "u16": BinaryPrimitives.WriteInt16LittleEndian(at, (short)value); break;
            default: BinaryPrimitives.WriteInt32LittleEndian(at, (int)value); break;
        }
    }

    /// <summary>The game folder's region archive for a region number (RGN2A.GFF for 42).</summary>
    public static GffArchive RegionArchive(string folder, int region) =>
        GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, $"RGN{region:X2}.GFF")));

    /// <summary>Writes every cell of the state the C# models; returns what it does not model (named, not compared).</summary>
    public static List<string> Load(CombatInputWorld world, JsonObject state, JsonObject types, string folder, ScriptMachine? machine)
    {
        var game = world.World;
        var notModelled = new List<string>();
        var region = (int)Word(state["region"]);
        if (region != game.Region)
        {
            game.Region = (short)region;
            game.Map = new RegionGrid(RegionMap.Read(RegionArchive(folder, region)).Grid.Bytes.ToArray());
        }
        // the scalars, the catalog, actor, combat and turn rows, the camera (the combat cases' overlay)
        world.Apply(state);
        var animations = game.Engine.Animations;
        animations.CommandsEnabled = Word(state["actors_enabled"]) != 0;
        animations.ResourcesEnabled = Word(state["animation_enabled"]) != 0;
        animations.Clock = (uint)Word(state["clock"]);
        game.WorldEnabled = Word(state["world_enabled"]) != 0;
        game.SceneMode = (short)Word(state["region_session"]!["scene_mode"]);
        game.Registers.EventActor = (short)Word(state["other"]);
        game.Objects.Party.GuestJoined = Word(state["party_guest_joined"]) != 0;
        game.Objects.Party.GuestHandle = (short)Word(state["party_guest_handle"]);
        game.Encounters!.LastId = (short)Word(state["encounter_last_id"]);
        typeof(OrderTable).GetProperty(nameof(OrderTable.Head))!.GetSetMethod(true)!.Invoke(game.Orders, [(short)Word(state["active_order_head"])]);
        game.Resolver.Visible.Count = (int)Word(state["visible_count"]);

        var lists = game.Resolver.FreeLists;
        var free = state["free_lists"]!.AsArray();
        lists.SetHead(CatalogList.OrderSlots, (int)Word(free[0]));
        lists.SetHead(CatalogList.Reserved, (int)Word(free[1]));
        lists.SetHead(CatalogList.Actors, (int)Word(free[2]));
        game.Objects.FreeItemRecord = (int)Word(free[3]);
        var counts = state["catalog_counts"]!.AsArray();
        lists.SetCount(CatalogList.Reserved, (int)Word(counts[0]));
        lists.SetCount(CatalogList.Actors, (int)Word(counts[1]));

        var orders = Mutable(game.Orders.Records);
        foreach (var row in state["orders"]!.AsArray())
        {
            var at = (int)Word(row!["index"]) * OrderTable.RecordSize;
            foreach (var (field, offset, width, signed) in WorldFieldTables.CanonicalOrderFields)
            {
                Put(orders[(at + offset)..], width == 1 ? "u8" : width == 2 ? "u16" : "u32", Word(row[field]));
            }
        }
        var paths = Mutable(game.Paths.Records);
        foreach (var row in state["paths"]!.AsArray())
        {
            var at = (int)Word(row!["index"]) * PathTable.RecordSize;
            for (var i = 0; i < 16; i++)
            {
                paths[at + i] = (byte)Word(row["steps"]![i]);
            }
            paths[at + 16] = (byte)Word(row["cursor"]);
            paths[at + 17] = (byte)Word(row["direction"]);
            for (var i = 0; i < 10; i++)
            {
                paths[at + 18 + i] = (byte)Word(row["tail"]![i]);
            }
        }
        var visible = game.Resolver.Visible;
        foreach (var row in state["visible"]!.AsArray())
        {
            visible.Set((int)Word(row!["index"]), new VisibleRecord((ushort)Word(row["x"]), (ushort)Word(row["y"]), (sbyte)Word(row["z"]), (byte)Word(row["flags"]), (short)Word(row["actor"])));
        }

        // the item and character pools, with the fields the case projects at the offsets the types file names
        var step6 = JsonNode.Parse(File.ReadAllText(Path.Combine(Step6Case.Directory(), "types.json")))!.AsObject();
        WriteRecords(game, ObjectKind.Item, state["items"]!.AsArray(), step6["items"]!["fields"]!.AsArray());
        WriteRecords(game, ObjectKind.Character, state["characters"]!.AsArray(), step6["characters"]!["fields"]!.AsArray());

        LoadTriggers(game.Triggers, state["triggers"]!.AsObject(), types);
        if (machine is not null)
        {
            LoadVm(game, machine, state["vm"]!.AsObject());
        }
        return notModelled;
    }

    private static void WriteRecords(GameWorld game, ObjectKind kind, JsonArray rows, JsonArray fields)
    {
        var pool = game.Objects.Pool(kind)!;
        var stride = game.Objects.Layout.Stride(kind);
        foreach (var row in rows)
        {
            var index = (int)Word(row!["index"]);
            foreach (var f in fields.Where(f => row.AsObject().ContainsKey(f![1]!.GetValue<string>())))
            {
                Put(pool.AsSpan(index * stride + f![0]!.GetValue<int>()), f[2]!.GetValue<string>(), Word(row[f[1]!.GetValue<string>()]));
            }
        }
    }

    /// <summary>Puts the trigger pool, free head and list heads of a state in a table (its fields have no setters: a test's reflection).</summary>
    // orig: DS:42CC (200 nodes of 13 bytes), 3781:032D, 377E:0005..0017; the lists in TriggerList order, the heads keyed by their words' offsets
    private static void LoadTriggers(TriggerTable table, JsonObject triggers, JsonObject types)
    {
        var pool = Mutable(table.Pool);
        foreach (var row in triggers["records"]!.AsArray())
        {
            var node = pool[((int)Word(row!["index"]) * TriggerTable.NodeSize)..];
            BinaryPrimitives.WriteUInt16LittleEndian(node, (ushort)Word(row["entry"]));
            BinaryPrimitives.WriteInt16LittleEndian(node[2..], (short)Word(row["chunk"]));
            BinaryPrimitives.WriteInt16LittleEndian(node[4..], (short)Word(row["key1"]));
            BinaryPrimitives.WriteInt16LittleEndian(node[6..], (short)Word(row["key2"]));
            node[8] = (byte)Word(row["byte8"]);
            node[9] = (byte)Word(row["byte9"]);
            node[10] = (byte)Word(row["priority"]);
            BinaryPrimitives.WriteInt16LittleEndian(node[11..], (short)Word(row["next"]));
        }
        typeof(TriggerTable).GetProperty(nameof(TriggerTable.FreeHead))!.GetSetMethod(true)!.Invoke(table, [(int)Word(triggers["free_head"])]);
        var heads = (Dictionary<TriggerList, short>)typeof(TriggerTable).GetField("_heads", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(table)!;
        var lists = Enum.GetValues<TriggerList>().Order().ToArray();
        foreach (var (key, value) in triggers["heads"]!.AsObject())
        {
            heads[lists[(Convert.ToInt32(key, 16) - 5) / 2]] = (short)Word(value);
        }
        _ = types;
    }

    private static void LoadVm(GameWorld game, ScriptMachine machine, JsonObject vm)
    {
        var v = machine.Memory.Variables;
        byte[] Bytes(string name) => [.. vm[name]!.AsArray().Select(x => (byte)Word(x))];
        Bytes("global_flags").CopyTo(v.GlobalFlags, 0);
        Bytes("local_flags").CopyTo(v.LocalFlags, 0);
        Array.Copy(vm["global_words"]!.AsArray().Select(x => (short)Word(x)).ToArray(), v.GlobalWords, v.GlobalWords.Length);
        Array.Copy(vm["local_words"]!.AsArray().Select(x => (short)Word(x)).ToArray(), v.LocalWords, v.LocalWords.Length);
        Array.Copy(vm["global_longs"]!.AsArray().Select(x => (int)Word(x)).ToArray(), v.GlobalLongs, v.GlobalLongs.Length);
        Array.Copy(vm["local_longs"]!.AsArray().Select(x => (int)Word(x)).ToArray(), v.LocalLongs, v.LocalLongs.Length);
        foreach (var (name, value) in vm["names"]!.AsObject())
        {
            game.Registers.Write(Convert.ToInt32(name, 16), (int)Word(value));
        }
    }
}
