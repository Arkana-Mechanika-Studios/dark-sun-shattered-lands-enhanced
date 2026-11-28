using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Resting;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the four rest cases of oracle/contracts/step6: the lockstep party save with the first checkpoint's modelled
/// cells written over it; the case's native preparations (an injury, a condition inserted or removed, a strength written) done by the C# equivalents or
/// by writing the checkpoint after them; then <see cref="Rest.Run"/>. The cells compared with the case's checkpoint after the rest: the combat rows (hit
/// points, status, strength), the character rows, the effect list, the death queue and count, the timed queues and the random state. The game time and
/// the clocks follow the original's running timer (clock_policy: "Original running clock observed; not manual-96hz"); only the part rest adds is checked.
/// </summary>
public sealed class Step6RestReplayTests(ITestOutputHelper output)
{
    private static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    private sealed record Ready(Step6Case Case, CombatInputWorld World, string Folder);

    private Ready? Open(string file)
    {
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "SEGOBJEX.GFF")))
        {
            output.WriteLine($"{file}: NOT REPLAYABLE, the player's game is not at hand");
            return null;
        }
        var (c, reason) = Step6Case.Load(file, folder, Save());
        if (c is null)
        {
            output.WriteLine($"{file}: NOT REPLAYABLE, {reason}");
            return null;
        }
        var world = CombatInputWorld.Build(folder, Save()!, c.States[0], c.Root["load_segment"]!.GetValue<int>());
        return new Ready(c, world, folder);
    }

    // the cells of a checkpoint the rest and its preparations change and the C# models, compared one by one
    private static List<string> Compare(Step6Case c, CombatInputWorld world, int checkpoint, bool timer)
    {
        var game = world.World;
        var want = c.States[checkpoint];
        // game_time and the clocks follow the running timer; the random state is compared too (the original's startup generator)
        var failures = world.Differences(want, only: ["combat", "death_queue", "death_count", "random_state"]);
        _compared = world.Compared;
        var table = game.Effects!.Table;
        if (table.Count != want["effect_count"]!.GetValue<int>())
        {
            failures.Add($"effect_count: original {want["effect_count"]}, C# {table.Count}");
        }
        foreach (var row in want["effects"]!.AsArray().Take(table.Count + 1))
        {
            var i = row!["index"]!.GetValue<int>();
            (string, long)[] cells =
            [("owner", table.Owner(i)), ("source", table.Source(i)), ("parameter", table.Parameter(i)), ("kind", table.Kind(i)), ("serial", table.Serial(i)),
             ("countdown", table.Countdown(i)), ("auxiliary", table.Auxiliary(i))];
            failures.AddRange(cells.Where(x => x.Item2 != row[x.Item1]!.GetValue<long>()).Select(x => $"effects[{i}].{x.Item1}: original {row[x.Item1]}, C# {x.Item2}"));
        }
        var fields = c.Types["characters"]!["fields"]!.AsArray().Select(f => (Offset: f![0]!.GetValue<int>(), Type: f[2]!.GetValue<string>(), Name: f[1]!.GetValue<string>())).ToList();
        foreach (var row in want["characters"]!.AsArray())
        {
            var index = row!["index"]!.GetValue<int>();
            var record = game.CombatRecords.Character(index);
            foreach (var (offset, type, name) in fields.Where(f => row.AsObject().ContainsKey(f.Name)))
            {
                long value = type switch
                {
                    "i16" => BitConverter.ToInt16(record[offset..]),
                    "u16" => BitConverter.ToUInt16(record[offset..]),
                    "i8" => (sbyte)record[offset],
                    _ => record[offset],
                };
                if (value != row[name]!.GetValue<long>())
                {
                    failures.Add($"characters[{index}].{name}: original {row[name]}, C# {value}");
                }
            }
        }
        var queues = want["timed_queues"]!.AsArray();
        for (var q = 0; q < queues.Count; q++)
        {
            if (game.Time.Queue.Count(q) != queues[q]!["count"]!.GetValue<int>())
            {
                failures.Add($"timed_queues[{q}].count: original {queues[q]!["count"]}, C# {game.Time.Queue.Count(q)}");
            }
        }
        _ = timer;
        return failures;
    }

    private static int _compared;

    private void Report(string step, List<string> failures, List<string> all)
    {
        output.WriteLine($"{step}: {(failures.Count == 0 ? "equal" : string.Join("; ", failures))} ({_compared} combat/queue cells compared)");
        all.AddRange(failures);
    }

    // the game time rest adds is hours * 60 (16 bit) * 60; the original's running timer adds a few more game-time units during the call
    private void CheckTime(Step6Case c, CombatInputWorld world, int before, int after, int added, List<string> failures)
    {
        var from = c.States[before]["game_time"]!.GetValue<long>();
        var original = c.States[after]["game_time"]!.GetValue<long>();
        var csharp = world.World.Registers.Time;
        output.WriteLine($"game_time: {from} + {added} expected; original {original} (running timer +{original - from - added}), C# {csharp}");
        if (csharp != from + added)
        {
            failures.Add($"game_time: C# {csharp}, expected {from + added}");
        }
        if (original - from - added is < 0 or > 60)
        {
            failures.Add($"game_time: the original's drift {original - from - added} is not the running timer's");
        }
    }

    private const string NotReplayable = "NOT REPLAYABLE: the clock, timed_clocks and game_time cells beyond the 60 * 60 * hours rest adds (the original's running timer), and the "
        + "actors, visible and catalog cells (presentation); the dispatch of due events is called with both queues empty, as in the original";

    [Fact]
    public void RestOneHour()
    {
        if (Open("party-rest-one-hour.json") is not { } r)
        {
            return;
        }
        var game = r.World.World;
        var failures = new List<string>();
        game.Attacks.ApplyDamage(0, 5);
        Report("native injury", Compare(r.Case, r.World, 4, false), failures);
        r.World.Apply(r.Case.States[5]);
        game.Rest.Run(0, 1);
        Report("rest(0,1)", Compare(r.Case, r.World, 7, false), failures);
        CheckTime(r.Case, r.World, 5, 7, 3600, failures);
        output.WriteLine(NotReplayable);
        Assert.Equal(27, CombatRecords.Word(game.CombatRecords.Combatant(0), CombatRecords.HitPoints));
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void RestReviveFourHours()
    {
        if (Open("party-rest-revive-four-hours.json") is not { } r)
        {
            return;
        }
        var game = r.World.World;
        var failures = new List<string>();
        game.Attacks.ApplyDamage(0, 5);
        Report("native injury", Compare(r.Case, r.World, 4, false), failures);
        r.World.Apply(r.Case.States[5]);
        game.Rest.Run(1, 4);
        Report("rest(1,4)", Compare(r.Case, r.World, 7, false), failures);
        CheckTime(r.Case, r.World, 5, 7, 14400, failures);
        output.WriteLine(NotReplayable);
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void RestStrengthCondition13()
    {
        if (Open("party-rest-strength-condition13.json") is not { } r)
        {
            return;
        }
        var game = r.World.World;
        var failures = new List<string>();
        game.Effects!.Insert(0, 0, 0, 13, -1, 0);
        Report("condition 13 inserted", Compare(r.Case, r.World, 2, false), failures);
        // the native field-23 setter lowers the derived strength (combat +34) to 12 without touching the character's base strength
        r.World.Apply(r.Case.States[4]);
        Report("strength reduced", Compare(r.Case, r.World, 4, false), failures);
        game.Rest.Run(0, 1);
        Report("rest with condition 13", Compare(r.Case, r.World, 7, false), failures);
        CheckTime(r.Case, r.World, 5, 7, 3600, failures);
        r.World.Apply(r.Case.States[8]);
        game.Effects.RemoveKind(0, 13);
        Report("condition 13 removed", Compare(r.Case, r.World, 9, false), failures);
        r.World.Apply(r.Case.States[11]);
        game.Rest.Run(0, 1);
        Report("rest without condition 13", Compare(r.Case, r.World, 14, false), failures);
        CheckTime(r.Case, r.World, 12, 14, 3600, failures);
        output.WriteLine(NotReplayable);
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void RestCondition35()
    {
        if (Open("party-rest-condition35.json") is not { } r)
        {
            return;
        }
        var game = r.World.World;
        var failures = new List<string>();
        game.Effects!.Insert(0, 0, 0, 35, -1, 0);
        Report("condition 35 inserted", Compare(r.Case, r.World, 2, false), failures);
        r.World.Apply(r.Case.States[3]);
        game.Rest.Run(1, 4);
        Report("rest(1,4)", Compare(r.Case, r.World, 8, false), failures);
        CheckTime(r.Case, r.World, 3, 8, 14400, failures);
        Assert.Equal(1, game.CombatState.DeathCount);
        Assert.Equal(5, game.CombatRecords.Combatant(0)[CombatRecords.Status]);
        Assert.Equal(0, game.CombatState.DeathQueue[0]);
        output.WriteLine(NotReplayable);
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}
