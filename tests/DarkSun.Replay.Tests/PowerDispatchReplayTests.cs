using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays oracle/contracts/powers/direct-heal-condition.json: a native injury of 5,
/// then the dispatcher on descriptor 71 (heal) and on descriptor 132 (condition 50), both direct casts on actor 0 at level 6. Compared: the combat rows,
/// the random state, the death count and the effect list; the actors, the visible list, the catalog and the clock are the presentation and the running timer
/// and are reported, never counted as a pass.
/// </summary>
public sealed class PowerDispatchReplayTests(ITestOutputHelper output)
{
    private static JsonObject Expand(JsonArray checkpoints, out List<JsonObject> states)
    {
        states = [];
        JsonObject current = [];
        foreach (var checkpoint in checkpoints)
        {
            var next = JsonNode.Parse(current.ToJsonString())!.AsObject();
            foreach (var (name, value) in checkpoint!["state"]!.AsObject())
            {
                if (value is JsonArray rows && name != "visible" && rows.Count > 0 && rows[0] is JsonObject first && first.ContainsKey("index")
                    && next[name] is JsonArray existing)
                {
                    var byIndex = existing.ToDictionary(r => r!["index"]!.GetValue<int>(), r => JsonNode.Parse(r!.ToJsonString())!.AsObject());
                    foreach (var row in rows)
                    {
                        var index = row!["index"]!.GetValue<int>();
                        if (!byIndex.TryGetValue(index, out var merged))
                        {
                            byIndex[index] = merged = [];
                        }
                        foreach (var (field, cell) in row.AsObject())
                        {
                            merged[field] = JsonNode.Parse(cell?.ToJsonString() ?? "null");
                        }
                    }
                    next[name] = new JsonArray([.. byIndex.OrderBy(p => p.Key).Select(p => (JsonNode)p.Value)]);
                }
                else
                {
                    next[name] = JsonNode.Parse(value?.ToJsonString() ?? "null");
                }
            }
            if (CombatInputCase.Hash(next) != checkpoint["state_sha256"]!.GetValue<string>())
            {
                throw new InvalidDataException($"checkpoint {checkpoint["index"]} does not expand to its hash");
            }
            states.Add(current = next);
        }
        return current;
    }

    private static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    private static List<string> Compare(CombatInputWorld world, GameWorld game, JsonObject expected)
    {
        var differences = world.Differences(expected, only: ["combat", "random_state", "death_count"]);
        var table = game.Effects!.Table;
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
            differences.AddRange(cells.Where(c => c.Item2 != row[c.Item1]!.GetValue<long>())
                .Select(c => $"effects[{i}].{c.Item1}: original {row[c.Item1]}, C# {c.Item2}"));
        }
        return differences;
    }

    [Fact]
    public void TheDirectHealAndConditionCasts()
    {
        var folder = GameDirectory.Locate();
        var save = Save();
        var path = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "powers", "direct-heal-condition.json");
        if (folder is null || save is null || !File.Exists(Path.Combine(folder, "SEGOBJEX.GFF")) || !File.Exists(path))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game, the maintainers' saved game SAVE01.SAV (not published) or the case is not at hand");
            return;
        }
        var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        if (CaseFiles.Hash(save) != root["save_sha256"]!.GetValue<string>()
            || CaseFiles.Hash(Path.Combine(folder, "DSUN.EXE")) != root["exe_sha256"]!.GetValue<string>())
        {
            output.WriteLine("NOT REPLAYABLE: the saved game or the executable is not the captured one");
            return;
        }
        Expand(root["checkpoints"]!.AsArray(), out var states);
        var world = CombatInputWorld.Build(folder, save, states[1], root["load_segment"]!.GetValue<int>());
        var game = world.World;
        var failures = new List<string>();

        game.Attacks.ApplyDamage(0, 5);
        var injury = Compare(world, game, states[3]);
        output.WriteLine($"injury: {(injury.Count == 0 ? "equal checkpoint 3" : string.Join("; ", injury))}");
        failures.AddRange(injury);

        world.Apply(states[4]);
        var heal = game.Powers.Cast(new CastRequest(0, 0, 71, 6, 488, 168, 488, 168, null, 1, 0));
        Assert.Equal(0, heal);
        var healed = Compare(world, game, states[14]);
        output.WriteLine($"descriptor 71: {(healed.Count == 0 ? "equal checkpoint 14" : string.Join("; ", healed))}");
        failures.AddRange(healed);

        world.Apply(states[15]);
        var condition = game.Powers.Cast(new CastRequest(0, 0, 132, 6, 488, 168, 488, 168, null, 1, 0));
        Assert.Equal(0, condition);
        var added = Compare(world, game, states[26]);
        output.WriteLine($"descriptor 132: {(added.Count == 0 ? "equal checkpoint 26" : string.Join("; ", added))}");
        // the original's last draw is the attack-trigger script that descriptor 132's flag 0x4000 fires after the engine returns (script_fired: list 3,
        // script 1068, call 16); the replay world runs no scripts, so the random state is compared at the engine's return (checkpoint 20)
        var rng = added.Where(d => d.StartsWith("random_state", StringComparison.Ordinal)).ToList();
        var atReturn = states[20]["random_state"]!.GetValue<long>();
        output.WriteLine($"random state at the engine's return: original {atReturn}, C# {game.Random.State}");
        if (game.Random.State != atReturn)
        {
            failures.Add($"random_state at the engine's return: original {atReturn}, C# {game.Random.State}");
        }
        failures.AddRange(added.Except(rng));
        output.WriteLine("NOT REPLAYABLE: the attack-trigger script's draw (random_state 1736415526 -> 1265649887 after the engine), the actors, visible list, catalog, clock and game_time cells (impact presentation, the script and the running timer), the timed event of condition 50");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}
