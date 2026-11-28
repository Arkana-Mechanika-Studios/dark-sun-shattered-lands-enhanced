using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DarkSun.Host.Headless.Playthrough;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The rules half of the playthrough projection (part "prules", the maintainers' notes (not published)): every family of the original's initial typed state that
/// the rules own, read from the C# session the playthrough host opens, diffed against the observation. Each remaining difference is declared
/// with its cause; an undeclared one fails.
/// </summary>
public sealed class PlaythroughRulesProjectionTests(ITestOutputHelper output)
{
    /// <summary>The families this part produces (the others belong to the world part).</summary>
    internal static readonly string[] Families =
    [
        "characters", "combat", "combat_actor_scratch", "combat_defeat", "combat_first_round", "combat_saved_selected", "death_count", "death_queue",
        "effect_count", "effects", "inventory", "item_templates", "items", "party_power_flags", "pool_counts", "power_descriptors", "power_queue",
        "power_queue_depth", "power_repeat_counter", "queued_effect_count", "queued_effects", "timed_clocks", "timed_queues", "turns",
    ];

    /// <summary>Differences at the load: regex of the path and text, cause.</summary>
    private static readonly (string Pattern, string Cause)[] LoadCauses =
    [
        (@"^(timed_clocks|timed_queues)\[\d\]\.pointer\.(segment|linear)\b",
            "DOS far pointer: the C# has no memory; the segment is the capture's load segment (2084) plus the data segment, the linear address follows from it"),
        (@"^timed_queues\[\d\]\.pointer\.offset\b", "DOS far pointer: the queue buffers are heap blocks the original's startup allocated; the C# keeps them as arrays"),
        (@"^timed_clocks\[0\]\.value\b", "game time run on by the scene the original ran before the capture (99 in the save, 122 observed; the same cell as game_time)"),
    ];

    [Fact]
    public void TheRulesFamiliesMatchTheObservationsInitialState()
    {
        var (c, reason) = PlaythroughCase.Load();
        if (c is null)
        {
            output.WriteLine($"NOT REPLAYABLE: {reason}");
            return;
        }
        var session = c.Open();
        var (state, unmodelled) = PlaythroughProjection.Project(session.Game);
        Assert.DoesNotContain(Families, unmodelled.Contains);

        var undeclared = new List<string>();
        var declared = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var family in Families)
        {
            Assert.True(state.ContainsKey(family), $"{family} is not produced");
            foreach (var difference in PlaythroughCase.Differences(c.Initial[family], state[family], family))
            {
                var cause = LoadCauses.FirstOrDefault(x => Regex.IsMatch(difference, x.Pattern)).Cause;
                if (cause is null)
                {
                    undeclared.Add(difference);
                }
                else
                {
                    declared[cause] = declared.GetValueOrDefault(cause) + 1;
                }
            }
        }
        foreach (var (cause, count) in declared)
        {
            output.WriteLine($"declared, {count} cells: {cause}");
        }
        Assert.True(undeclared.Count == 0, $"{undeclared.Count} undeclared differences:{Environment.NewLine}{string.Join(Environment.NewLine, undeclared.Take(80))}");
    }
}
