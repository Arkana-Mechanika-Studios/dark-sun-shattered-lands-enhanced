using System.Text.Json.Nodes;

namespace DarkSun.Host.Tests;

/// <summary>
/// The comparison of one replayed stretch of a combat case. The C# world is loaded with the cells of the state before the stretch,
/// the C# code under test runs, and every cell the original projects after the stretch is compared with the C# world's. A cell the C#
/// holds must agree. A cell the C# does not hold must be unchanged by the original (otherwise the stretch is reported partial and the
/// cell is listed). Two declarations narrow the comparison, each with its reason:
/// <list type="bullet">
/// <item><see cref="Foreign"/>: a cell the original changed only through calls the stretch does not replay (the timer's clock, the mode
/// word the driver stores after returning). It is not compared when the original changed it; if the original left it alone it must agree.</item>
/// <item><see cref="Tolerated"/>: a cell whose value depends on frames the capture does not replay tick by tick (the animation pass).
/// A difference is not an error, whether or not the original changed the cell.</item>
/// </list>
/// </summary>
internal sealed class CombatSegment(string name)
{
    private static readonly string[] AnimationCells =
    [
        "animation_frame", "animation_tick", "bitmap_frame", "width", "height", "anchor_x", "anchor_y", "sprite_x", "sprite_y", "animation_state",
        "animation",
    ];

    public string Name { get; } = name;

    /// <summary>Cells the original changed through calls this stretch does not replay: key, cells before, cells after, and the reason.</summary>
    public List<(Func<string, IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, string>, bool> Matches, string Reason)> Foreign { get; } = [];

    /// <summary>Cells compared up to a declared tolerance: key, C# value, original value, cells after; and the reason.</summary>
    public List<(Func<string, string, string, IReadOnlyDictionary<string, string>, bool> Allows, string Reason)> Tolerated { get; } = [];

    public List<string> Failures { get; } = [];

    /// <summary>Cells the original changed that the C# has no counterpart for.</summary>
    public List<string> Unmodelled { get; } = [];

    /// <summary>Cells the original changed through foreign calls (not compared).</summary>
    public List<string> Skipped { get; } = [];

    /// <summary>Differences inside a declared tolerance.</summary>
    public List<string> Tolerances { get; } = [];

    public int Compared { get; private set; }

    public string? NotReplayable { get; set; }

    public bool Passed => NotReplayable is null && Failures.Count == 0;

    /// <summary>The timer's clock is an input of the temporal capture, not a result.</summary>
    public CombatSegment Clock() => ForeignPrefix("clock", "the running timer's clock (an input of the capture, not a result)");

    /// <summary>Declares the cells whose name starts with a prefix foreign.</summary>
    public CombatSegment ForeignPrefix(string prefix, string reason)
    {
        Foreign.Add(((key, _, _) => key.StartsWith(prefix, StringComparison.Ordinal), reason));
        return this;
    }

    /// <summary>
    /// A stretch of whole frames: the animation pass advances the animation cells of the actors on the map at ticks the capture does not
    /// replay one by one, assigns animation slots, and toggles the redraw bits (0x01, 0x40) of the actor flags. For an actor still on the
    /// map (flags other than 255) these are tolerated, changed or not; everything else about the actor is compared. A party actor's bit 0x01 is
    /// the attack stance's pending command (AttackAnimation), which the original's sub_89FC8 plays out on its clock; this host has none.
    /// </summary>
    public CombatSegment AnimationPass()
    {
        Tolerated.Add(((key, mine, theirs, expected) =>
        {
            if (!key.StartsWith("actors[", StringComparison.Ordinal))
            {
                return false;
            }
            var close = key.IndexOf(']');
            var field = key[(close + 2)..];
            if (!expected.TryGetValue(key[..(close + 1)] + ".flags", out var flags) || flags == "255")
            {
                return false;
            }
            return AnimationCells.Contains(field) || (field == "flags" && ((int.Parse(mine) ^ int.Parse(theirs)) & ~0x41) == 0);
        }, "the animation pass advances the animation cells, slots and redraw bits of the actors on the map at ticks the capture does not replay"));
        return this;
    }

    /// <summary>Tolerates any difference in one cell, with the reason.</summary>
    public CombatSegment TolerateAlways(string key, string reason)
    {
        Tolerated.Add(((k, _, _, _) => k == key, reason));
        return this;
    }

    /// <summary>Loads <paramref name="before"/>, runs <paramref name="run"/> and compares the world with <paramref name="after"/>.</summary>
    public CombatSegment Replay(CombatWorld world, JsonObject before, JsonObject after, Action run)
    {
        world.Load(before);
        var pre = CombatCase.Cells(before);
        var expected = CombatCase.Cells(after);
        // the load must not alter what the case projects
        var loaded = world.Project();
        foreach (var (key, value) in pre.Where(p => loaded.TryGetValue(p.Key, out var v) && v != p.Value))
        {
            Failures.Add($"the load of {key} gave {loaded[key]} (case {value})");
        }
        try
        {
            run();
        }
        catch (DarkSun.Core.Scripting.ScriptUnsupportedException e)
        {
            Failures.Add("the C# stopped: " + e.Message);
            return this;
        }
        var actual = world.Project();
        foreach (var (key, value) in expected)
        {
            var changed = pre.TryGetValue(key, out var was) && was != value;
            if (!actual.TryGetValue(key, out var mine))
            {
                if (changed)
                {
                    Unmodelled.Add($"{key} {was} -> {value}");
                }
                continue;
            }
            var foreign = Foreign.FirstOrDefault(f => f.Matches(key, pre, expected));
            if (foreign.Matches is not null && changed)
            {
                Skipped.Add($"{key} {was} -> {value} ({foreign.Reason})");
                continue;
            }
            if (mine != value && Tolerated.FirstOrDefault(t => t.Allows(key, mine, value, expected)) is { Allows: not null } tolerance)
            {
                Tolerances.Add($"{key} = {mine} (original {value}; {tolerance.Reason})");
                continue;
            }
            Compared++;
            if (mine != value)
            {
                Failures.Add($"{key} = {mine} (original {value}{(changed ? $", was {was}" : ", unchanged")})");
            }
        }
        return this;
    }

    public override string ToString()
    {
        var text = NotReplayable is not null
            ? $"{Name}: NOT REPLAYABLE: {NotReplayable}"
            : $"{Name}: {(Failures.Count == 0 ? (Unmodelled.Count == 0 ? "PASS" : "PARTIAL") : "FAIL")}, {Compared} cells compared, "
                + $"{Skipped.Count} foreign cells skipped, {Tolerances.Count} cells within a declared tolerance, {Unmodelled.Count} changed cells not modelled";
        if (Unmodelled.Count > 0)
        {
            text += "\n    not modelled: " + string.Join("; ", Unmodelled.Take(12));
        }
        if (Skipped.Count > 0)
        {
            text += "\n    foreign: " + string.Join("; ", Skipped.Take(8)) + (Skipped.Count > 8 ? $"; ... {Skipped.Count - 8} more" : "");
        }
        if (Tolerances.Count > 0)
        {
            text += "\n    tolerated: " + string.Join("; ", Tolerances.Take(3)) + (Tolerances.Count > 3 ? $"; ... {Tolerances.Count - 3} more" : "");
        }
        if (Failures.Count > 0)
        {
            text += "\n    DIFFERENCES: " + string.Join("\n      ", Failures.Take(25)) + (Failures.Count > 25 ? $"\n      ... {Failures.Count - 25} more" : "");
        }
        return text;
    }
}
