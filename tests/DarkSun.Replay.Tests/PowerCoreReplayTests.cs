using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the rest-script power case (oracle/contracts/powers/rest-script-wrapper-return.json, the maintainers' notes (not published)): the native helper
/// sub_885E2 (0x809A2) called with (103, 0, 0, 6) at the first loaded world boundary, through the wrapper sub_80F98, the body sub_81009 and the
/// deferred drain. The world is the lockstep party save with the case's first control checkpoint written over it; after
/// <see cref="PowerEngine.RestScript"/> every modelled cell equals the case's last checkpoint. A cell the C# does not model must have been
/// left unchanged by the original (the cells that did change are reported, never counted as a pass).
/// </summary>
public sealed class PowerCoreReplayTests(ITestOutputHelper output)
{
    private static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    [Fact]
    public void TheRestScriptWrapperReturnReplays()
    {
        const string file = "rest-script-wrapper-return.json";
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "SEGOBJEX.GFF")))
        {
            output.WriteLine($"{file}: NOT REPLAYABLE, the player's game is not at hand");
            return;
        }
        var (c, reason) = PowerCase.Load(file, folder, Save());
        if (c is null)
        {
            output.WriteLine($"{file}: NOT REPLAYABLE, {reason}");
            return;
        }
        var before = c.Checkpoint("before_control");
        var after = c.Checkpoint("after_control");
        var world = CombatInputWorld.Build(folder, Save()!, c.States[before], c.Root["load_segment"]!.GetValue<int>());
        var game = world.World;
        ApplyPowerCells(game, c.States[before]);
        var args = c.Root["controlled_preparations"]![0]!["argument_words"]!.AsArray().Select(a => a!.GetValue<int>()).ToArray();
        var result = game.Powers.RestScript((short)args[0], (short)args[1], (short)args[2], (byte)args[3]);
        output.WriteLine($"RestScript{string.Join(",", args)} -> {result}");

        var failures = new List<string>();
        // NOT REPLAYABLE: game_time (115 -> 117) and the clock (3853 -> 3984) advance with the original's running timer during the call (clock_policy:
        // "Original running clock observed; debugger pauses affect timing; not manual-96hz"); the engine does not advance time
        output.WriteLine($"NOT REPLAYABLE: game_time {c.States[before]["game_time"]} -> {c.States[after]["game_time"]} and clock {c.States[before]["clock"]} -> {c.States[after]["clock"]} follow the running timer");
        var differences = world.Differences(c.States[after], except: ["game_time"]);
        output.WriteLine($"modelled base cells: {(differences.Count == 0 ? $"all {world.Compared} equal" : differences.Count + " of " + world.Compared + " differ")}");
        failures.AddRange(differences.Take(20));
        var power = PowerDifferences(game, c);
        output.WriteLine($"power cells: {(power.Count == 0 ? "all equal" : power.Count + " differ")}");
        failures.AddRange(power);
        // the original's return value: the helper returned AX 0, the wrapper and the body AL 0
        Assert.Equal(c.Root["controlled_preparations"]![0]!["returned_ax"]!.GetValue<int>(), (int)result);
        var changed = CombatInputWorld.Unmodelled(c.States[before], c.States[after]);
        output.WriteLine($"changed by the original outside the C# model: {(changed.Count == 0 ? "nothing" : string.Join(", ", changed))}");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    // the power projection's rows: effects, the deferred queue and its depth, the prepared-power bytes, the character fields
    private static void ApplyPowerCells(GameWorld game, JsonObject state)
    {
        if (state["power_queue_depth"] is not null)
        {
            Assert.Equal(-1, state["power_queue_depth"]!.GetValue<int>());
        }
        if (state["party_power_flags"] is JsonArray rows)
        {
            for (var member = 0; member < rows.Count; member++)
            {
                for (var power = 0; power < rows[member]!.AsArray().Count; power++)
                {
                    game.CombatState.PowerFlags[member * 0x22 + power] = rows[member]![power]!.GetValue<byte>();
                }
            }
        }
    }

    private static List<string> PowerDifferences(GameWorld game, PowerCase c)
    {
        var want = c.States[c.Checkpoint("after_control")];
        var failures = new List<string>();
        void Check(string cell, long original, long csharp)
        {
            if (original != csharp)
            {
                failures.Add($"{cell}: original {original}, C# {csharp}");
            }
        }
        Check("power_queue_depth", want["power_queue_depth"]!.GetValue<long>(), game.Powers.DeferredTop);
        Check("effect_count", want["effect_count"]!.GetValue<long>(), game.Effects!.Table.Count);
        foreach (var row in want["effects"]!.AsArray().Take(game.Effects.Table.Count + 2))
        {
            var index = row!["index"]!.GetValue<int>();
            var table = game.Effects.Table;
            Check($"effects[{index}].owner", row["owner"]!.GetValue<long>(), table.Owner(index));
            Check($"effects[{index}].kind", row["kind"]!.GetValue<long>(), table.Kind(index));
        }
        var queue = want["power_queue"]!.AsArray();
        foreach (var row in queue)
        {
            var index = row!["index"]!.GetValue<int>();
            var record = game.Powers.DeferredRecord(index);
            Check($"power_queue[{index}].word_00", row["word_00"]!.GetValue<long>(), BitConverter.ToInt16(record));
            Check($"power_queue[{index}].byte_0c", row["byte_0c"]!.GetValue<long>(), record[12]);
            Check($"power_queue[{index}].tag", row["tag"]!.GetValue<long>(), game.Powers.DeferredTag(index));
        }
        var flags = want["party_power_flags"]!.AsArray();
        for (var member = 0; member < flags.Count; member++)
        {
            for (var power = 0; power < flags[member]!.AsArray().Count; power++)
            {
                Check($"party_power_flags[{member}][{power}]", flags[member]![power]!.GetValue<long>(), game.CombatState.PowerFlags[member * 0x22 + power]);
            }
        }
        var fields = c.Types["characters"]!["fields"]!.AsArray().Select(f => (Offset: f!["offset"]!.GetValue<int>(), Name: f["name"]!.GetValue<string>(),
            Type: f["type"]!.GetValue<string>())).ToList();
        foreach (var row in want["power_characters"]!.AsArray())
        {
            var index = row!["index"]!.GetValue<int>();
            var record = game.CombatRecords.Character(index);
            foreach (var (offset, name, type) in fields.Where(f => row.AsObject().ContainsKey(f.Name)))
            {
                long value = type switch
                {
                    "i16" => BitConverter.ToInt16(record[offset..]),
                    "u16" => BitConverter.ToUInt16(record[offset..]),
                    "i8" => (sbyte)record[offset],
                    _ => record[offset],
                };
                Check($"power_characters[{index}].{name}", row[name]!.GetValue<long>(), value);
            }
        }
        return failures;
    }
}
