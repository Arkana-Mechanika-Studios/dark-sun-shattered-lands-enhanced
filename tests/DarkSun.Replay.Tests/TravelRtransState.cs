using System.Buffers.Binary;
using System.Text.Json.Nodes;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Replay.Tests;

/// <summary>The cells of a travel checkpoint beyond the combat families that the transition changes: paths, characters, items, triggers, script variables and the random state.</summary>
internal static class TravelRtransState
{
    private static long Word(JsonNode? node) => node!.GetValue<long>();

    /// <summary>Compares the state's trigger table, path rows, character and item fields, script variables and random state with the world.</summary>
    public static List<string> Compare(GameWorld game, ScriptMachine? machine, JsonObject want, JsonObject step6Types, ref int compared)
    {
        var failures = new List<string>();
        var count = 0;
        void Cell(string name, long original, long actual)
        {
            count++;
            if (original != actual)
            {
                failures.Add($"{name}: original {original}, C# {actual}");
            }
        }
        foreach (var row in want["paths"]!.AsArray())
        {
            var index = (int)Word(row!["index"]);
            var path = game.Paths.Records.Slice(index * PathTable.RecordSize, PathTable.RecordSize);
            Cell($"paths[{index}].cursor", Word(row["cursor"]), path[16]);
            Cell($"paths[{index}].direction", Word(row["direction"]), (sbyte)path[17]);
        }
        var triggers = want["triggers"]!.AsObject();
        Cell("triggers.free_head", Word(triggers["free_head"]), game.Triggers.FreeHead);
        foreach (var row in triggers["records"]!.AsArray())
        {
            var node = game.Triggers.Node((int)Word(row!["index"]));
            Cell($"triggers[{row["index"]}].entry", Word(row["entry"]), BinaryPrimitives.ReadUInt16LittleEndian(node));
            Cell($"triggers[{row["index"]}].chunk", Word(row["chunk"]), BinaryPrimitives.ReadInt16LittleEndian(node[2..]));
            Cell($"triggers[{row["index"]}].key1", Word(row["key1"]), BinaryPrimitives.ReadInt16LittleEndian(node[4..]));
            Cell($"triggers[{row["index"]}].key2", Word(row["key2"]), BinaryPrimitives.ReadInt16LittleEndian(node[6..]));
            Cell($"triggers[{row["index"]}].next", Word(row["next"]), BinaryPrimitives.ReadInt16LittleEndian(node[11..]));
        }
        foreach (var (key, kind) in new[] { ("characters", ObjectKind.Character), ("items", ObjectKind.Item) })
        {
            var pool = game.Objects.Pool(kind)!;
            var stride = game.Objects.Layout.Stride(kind);
            foreach (var row in want[key]!.AsArray())
            {
                var index = (int)Word(row!["index"]);
                foreach (var f in step6Types[key]!["fields"]!.AsArray().Where(f => row.AsObject().ContainsKey(f![1]!.GetValue<string>())))
                {
                    var at = pool.AsSpan(index * stride + f![0]!.GetValue<int>());
                    var type = f[2]!.GetValue<string>();
                    long actual = type switch { "i8" => (sbyte)at[0], "u8" => at[0], "i16" => BinaryPrimitives.ReadInt16LittleEndian(at), "u16" => BinaryPrimitives.ReadUInt16LittleEndian(at), _ => BinaryPrimitives.ReadInt32LittleEndian(at) };
                    Cell($"{key}[{index}].{f[1]}", Word(row[f[1]!.GetValue<string>()]), actual);
                }
            }
        }
        Cell("random_state", Word(want["random_state"]), game.Random.State);
        if (machine is not null)
        {
            var vm = want["vm"]!.AsObject();
            var v = machine.Memory.Variables;
            for (var i = 0; i < v.GlobalFlags.Length && i < vm["global_flags"]!.AsArray().Count; i++)
            {
                Cell($"vm.global_flags[{i}]", Word(vm["global_flags"]![i]), v.GlobalFlags[i]);
            }
            for (var i = 0; i < v.GlobalWords.Length && i < vm["global_words"]!.AsArray().Count; i++)
            {
                Cell($"vm.global_words[{i}]", Word(vm["global_words"]![i]), v.GlobalWords[i]);
            }
            foreach (var (name, value) in vm["names"]!.AsObject().Where(p => p.Key != "29"))
            {
                Cell($"vm.names[{name}]", Word(value), game.Registers.Read(Convert.ToInt32(name, 16)));
            }
        }
        compared += count;
        return failures;
    }
}
