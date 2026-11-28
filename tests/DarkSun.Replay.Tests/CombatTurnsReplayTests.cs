using DarkSun.Content;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the turn machine of the combat cases arena-opening and arena-turns (oracle/contracts/combat, the maintainers' notes (not published)
/// sections 1, 2 and 5) against the C# combat flow. Each segment starts from a recorded checkpoint (every projected cell the C# models
/// is written into the restored party save), runs the C# function the original ran between two checkpoints, and compares every
/// projected cell with the later checkpoint; a cell the C# does not model must be unchanged by the original. The recorded clock and
/// game time are inputs (the captures use the running timer, not the manual 96 Hz clock), so the clock cell is not compared and
/// the timer-driven animation cells of a segment that runs a whole frame are reported apart from the turn machine's cells.
/// </summary>
public sealed class CombatTurnsReplayTests(ITestOutputHelper output)
{
    private sealed class StopReplay : Exception;

    internal static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    private static readonly string[] AnimationFields =
    [
        "sprite_x", "sprite_y", "anchor_x", "anchor_y", "bitmap_cache_index", "bitmap_frame", "width", "height", "animation_state", "animation",
        "animation_frame", "animation_tick",
    ];

    /// <summary>Cells the running timer and the animation pass move: the clock itself, the animation words of the actors and their screen records.</summary>
    private static bool IsTimerDriven(string cell)
    {
        var parts = cell.Split(' ')[0].Split('/');
        return parts[0] is "clock" or "animation_pending" or "rolling_cursor" or "rolling_time" or "camera" or "visible" or "visible#listed"
            || (parts[0] == "actors" && AnimationFields.Contains(parts[2]));
    }

    private static bool PendingBitOnly(string difference)
    {
        // "actors/N/flags = ours (original theirs)" where only bit 0 differs
        var parts = difference.Split(' ');
        if (!parts[0].EndsWith("/flags", StringComparison.Ordinal) || !parts[0].StartsWith("actors/", StringComparison.Ordinal))
        {
            return false;
        }
        var ours = long.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture);
        var theirs = long.Parse(parts[4].TrimEnd(')'), System.Globalization.CultureInfo.InvariantCulture);
        return (ours ^ theirs) == 1;
    }

    /// <summary>Every cell the original's state names against what the C# holds (see the class comment for the unmodelled rule).</summary>
    internal static (List<string> Differences, List<string> Unmodelled, int Compared) Compare(Cells actual, Cells expected, Cells before)
    {
        var differences = new List<string>();
        var unmodelled = new List<string>();
        var compared = 0;
        foreach (var (key, value) in expected)
        {
            if (actual.TryGetValue(key, out var ours))
            {
                compared++;
                if (ours != value)
                {
                    differences.Add($"{key} = {ours} (original {value})");
                }
            }
            else if (before.TryGetValue(key, out var was) && was != value)
            {
                unmodelled.Add($"{key} {was} -> {value}");
            }
        }
        return (differences, unmodelled, compared);
    }

    internal static string Group(string cell)
    {
        var parts = cell.Split(' ')[0].Split('/');
        return parts.Length > 2 ? parts[0] + "/*/" + parts[2] : parts[0];
    }

    private CombatCase? Open(string name)
    {
        var @case = CombatCase.Load(name, GameDirectory.Locate(), Save());
        if (@case.Problems.Count > 0)
        {
            output.WriteLine("NOT REPLAYABLE: " + string.Join("; ", @case.Problems));
            return null;
        }
        return @case;
    }

    /// <summary>One segment's result.</summary>
    private sealed record Outcome(string Label, List<string> Differences, List<string> Timer, List<string> Unmodelled, int Compared);

    /// <summary>
    /// Writes checkpoint <paramref name="from"/> over the restored save, runs the C#, and compares with checkpoint <paramref name="to"/>.
    /// <paramref name="owned"/> names cells a part of the original the C# cannot run owns in this segment (reported, not compared).
    /// </summary>
    private Outcome Segment(CombatCase @case, int from, int to, string label, Action<CombatReplayWorld> run, bool frame = false, params string[] owned)
    {
        var world = CombatReplayWorld.Restore(GameDirectory.Locate()!, Save()!);
        world.Apply(@case.States[from]);
        try
        {
            run(world);
        }
        catch (StopReplay)
        {
        }
        var (all, unmodelled, compared) = Compare(world.Project(), @case.States[to], @case.States[from]);
        var differences = new List<string>();
        var timer = new List<string>();
        foreach (var difference in all)
        {
            var cell = difference.Split(' ')[0];
            if (IsTimerDriven(difference) && (frame || cell == "clock"))
            {
                timer.Add(difference);
            }
            else if (cell.StartsWith("catalog/520/", StringComparison.Ordinal))
            {
                // the object system's scratch reference handle: every graph walk and field access through a reference leaves its last use here
                timer.Add("scratch " + difference);
            }
            else if (frame && PendingBitOnly(difference))
            {
                // the animation pass the original's pumps run clears the actor's pending bit; the host's pump here is a no-op
                timer.Add("pending-bit " + difference);
            }
            else if (!owned.Any(o => cell == o || cell.StartsWith(o + "/", StringComparison.Ordinal) || (o.StartsWith("re:", StringComparison.Ordinal)
                && System.Text.RegularExpressions.Regex.IsMatch(cell, o[3..]))))
            {
                differences.Add(difference);
            }
            else
            {
                timer.Add("owned " + difference);
            }
        }
        return new Outcome($"{@case.Name} cp{from} {@case.Boundary(from)} -> cp{to} {@case.Boundary(to)}: {label}", differences, timer, unmodelled, compared);
    }

    private void Report(Outcome o)
    {
        output.WriteLine($"{o.Label}: {o.Compared} cells compared, {o.Differences.Count} differ, {o.Timer.Count} timer-driven or owned elsewhere, " +
            $"{o.Unmodelled.Count} changed cells have no C# counterpart");
        foreach (var group in o.Differences.GroupBy(Group))
        {
            output.WriteLine($"    DIFFER {group.Key}: {group.Count()} e.g. {string.Join("; ", group.Take(4))}");
        }
        foreach (var group in o.Timer.Where(t => !t.StartsWith("clock", StringComparison.Ordinal)).GroupBy(Group))
        {
            output.WriteLine($"    timer/owned {group.Key}: {group.Count()} e.g. {string.Join("; ", group.Take(2))}");
        }
        foreach (var group in o.Unmodelled.GroupBy(Group))
        {
            output.WriteLine($"    unmodelled {group.Key}: {group.Count()} e.g. {string.Join("; ", group.Take(2))}");
        }
    }

    private void Check(Outcome o)
    {
        Report(o);
        Assert.True(o.Differences.Count == 0, $"{o.Label}: {string.Join("; ", o.Differences.Take(8))}");
    }

    [Theory]
    [InlineData("arena-opening")]
    [InlineData("arena-turns")]
    public void TheCasesAreBoundToTheGameAndTheirExpansionReproducesTheDigests(string name)
    {
        var @case = CombatCase.Load(name, GameDirectory.Locate(), Save());
        if (@case.Problems.Count > 0)
        {
            output.WriteLine("NOT REPLAYABLE: " + string.Join("; ", @case.Problems));
            Assert.DoesNotContain(@case.Problems, p => p.Contains("digest", StringComparison.Ordinal));
            return;
        }
        output.WriteLine($"{name}: {@case.States.Count} checkpoints bound and expanded, every state digest reproduced");
    }

    [Theory]
    [InlineData("arena-opening")]
    [InlineData("arena-turns")]
    public void TheRestoredSaveIsTheFirstCheckpointWhereTheEngineHasNotChangedIt(string name)
    {
        var @case = Open(name);
        if (@case is null)
        {
            return;
        }
        var world = CombatReplayWorld.Restore(GameDirectory.Locate()!, Save()!);
        var (differences, _, compared) = Compare(world.Project(), @case.States[0], @case.States[0]);
        output.WriteLine($"{name} checkpoint 0: {compared} cells compared, {differences.Count} differ");
        foreach (var group in differences.GroupBy(Group))
        {
            output.WriteLine($"  {group.Key}: {group.Count()} e.g. {string.Join("; ", group.Take(2))}");
        }
        // what a load leaves different from the running engine: its timer-driven and screen cells and the combat scratch the first combat
        // start initialises (all of which the segments below write from the checkpoints)
        var unexplained = differences.Where(d => !IsTimerDriven(d) && Group(d) is not ("other" or "game_time" or "random_state" or "input_actor"
            or "combat_first_round" or "combat_saved_selected" or "combat_actor_scratch" or "turns/*/priority" or "turns/*/target"
            or "turns/*/attack_direction" or "turns/*/ai_state")).ToList();
        Assert.True(unexplained.Count == 0, string.Join("; ", unexplained.Take(8)));
    }

    [Theory]
    [InlineData("arena-opening")]
    [InlineData("arena-turns")]
    public void RoundOneStartsAndSelectsTheFirstActorWithTheRecordedRandomDraws(string name)
    {
        var @case = Open(name);
        if (@case is null)
        {
            return;
        }
        var pool = 0;
        var picked = -1;
        Check(Segment(@case, 5, 6, "no combatant has initiative: the selector answers 9999", w => picked = w.World.Flow.Order.PickNext(ref pool)));
        Assert.Equal(CombatState.NoActor, picked);
        var gate = false;
        Check(Segment(@case, 6, 7, "round one: eight draws, four priorities and tie words", w => gate = w.World.Flow.Order.NewRound()));
        Assert.True(gate);
        var after = @case.States[7];
        // the spec's first-round table (42/44/45/46: priority 31/20/27/24, tie 32/138/66/79) is the opening's; the turns case rolled its own
        if (name == "arena-opening")
        {
            foreach (var (pool2, priority, tie) in new[] { (6, 31, 32), (7, 20, 138), (8, 27, 66), (9, 24, 79) })
            {
                Assert.Equal(priority, after[$"turns/{pool2}/priority"]);
                Assert.Equal(tie, after[$"turns/{pool2}/tie_break"]);
            }
        }
        if (name == "arena-opening")
        {
            // the selector takes the highest signed priority: 42 (31)
            Check(Segment(@case, 7, 8, "the selector takes the highest priority and starts its turn", w => picked = w.World.Flow.Order.PickNext(ref pool)));
            Assert.Equal(42, picked);
        }
    }

    [Theory]
    [InlineData("arena-opening", 4, 9)]
    [InlineData("arena-turns", 4, 8)]
    public void TheFirstFrameOfCombatRunsTheDriverUpToTheAiTurnOfActor42(string name, int from, int to)
    {
        var @case = Open(name);
        if (@case is null)
        {
            return;
        }
        var called = -1;
        var outcome = Segment(@case, from, to, "idle frame -> active update -> driver mode 1 -> round 1 -> actor 42 -> AI call", w =>
        {
            w.World.Flow.Links.AiTurn = actor =>
            {
                called = actor;
                throw new StopReplay();
            };
            w.Update.Frame();
        }, true,
            // the cells the original's AI turn of 42 (a cast power) writes before the checkpoint, and the mode word BeginTurn raises
            "mode", "turns/6/actions", "turns/6/target", "turns/6/ai_state", "effects", "effect_count", "random_state");
        Report(outcome);
        Assert.Equal(42, called);
        Assert.True(outcome.Differences.Count == 0, string.Join("; ", outcome.Differences.Take(8)));
    }

    [Theory]
    [InlineData("arena-opening")]
    [InlineData("arena-turns")]
    public void RequestFourteenCreatesTheStoryActorsAndPreparesCombat(string name)
    {
        var @case = Open(name);
        if (@case is null)
        {
            return;
        }
        // checkpoint 2 is the entry of Request 14's story function; checkpoint 4 the next idle pump (the combat mode is 1)
        var outcome = Segment(@case, 2, 4, "Request 14: four spawns, party allegiance 4, promotion, gate, mode 1", w =>
        {
            w.World.Request(14, 3, 0, 0);
        },
            true, "other", "game_time", "rolling_cursor",
            // twelve objects (actors 259..270, templates 10506..10510) the scene's timer-driven scripts create during the same stretch of
            // wall time; the C# world runs no timer here
            "re:^(actors|catalog)/(259|26[0-9]|270)/", "catalog_counts/1", "catalog/271");
        Report(outcome);
        Assert.True(outcome.Differences.Count == 0, string.Join("; ", outcome.Differences.Take(8)));
    }

    [Fact]
    public void ThePoisonedActorTakesItsStartOfTurnHitWithTheRecordedDamage()
    {
        var @case = Open("arena-turns");
        if (@case is null)
        {
            return;
        }
        (int Actor, int Damage)? hit = null;
        var pool = 0;
        var outcome = Segment(@case, 25, 26, "actor 44 starts its turn poisoned: 2d4 = 3", w =>
        {
            w.World.Flow.Links.PoisonTick = (actor, damage) =>
            {
                hit = (actor, damage);
                throw new StopReplay();
            };
            w.World.Flow.Order.PickNext(ref pool);
        });
        Check(outcome);
        // the original's apply_damage entry at call 174 is (44, 3)
        var call = @case.Calls.EnumerateArray().First(c => c.GetProperty("sequence").GetInt32() == 174);
        Assert.Equal("apply_damage", call.GetProperty("name").GetString());
        Assert.Equal((call.GetProperty("argument_words")[0].GetInt32(), call.GetProperty("argument_words")[1].GetInt32()), hit);
    }

    [Fact]
    public void RoundTwoAdvancesGameTimeByAMinuteOfRoundsAndRollsAgain()
    {
        var @case = Open("arena-turns");
        if (@case is null)
        {
            return;
        }
        var pool = 0;
        var picked = -1;
        Check(Segment(@case, 30, 31, "the last actor of round one has gone: the selector answers 9999", w => picked = w.World.Flow.Order.PickNext(ref pool)));
        Assert.Equal(CombatState.NoActor, picked);
        var gate = false;
        Check(Segment(@case, 31, 32, "round two: game time +60, the clocks tick, eight draws", w => gate = w.World.Flow.Order.NewRound()));
        Assert.True(gate);
        Assert.Equal(@case.States[31]["game_time"] + 60, @case.States[32]["game_time"]);
    }

    [Theory]
    [InlineData(24, 46, 42)]
    [InlineData(27, 44, 42)]
    [InlineData(29, 45, 42)]
    public void TheAiAttacksItsEnemyWithTheRecordedResolverArguments(int to, int attacker, int target)
    {
        var @case = Open("arena-turns");
        if (@case is null)
        {
            return;
        }
        // the checkpoint 'to' is the resolver's entry (attack_resolve); the AI's decision is replayed from the state at that entry: the driver is
        // asked for mode 3 and the AI must call the resolver with the recorded attacker, target and distance
        (int Attacker, int Target, int Distance)? seen = null;
        var call = @case.Calls.EnumerateArray().First(c => c.GetProperty("sequence").GetInt32() == @case.CallSequence(to));
        Assert.Equal("attack_resolve", call.GetProperty("name").GetString());
        var words = call.GetProperty("argument_words").EnumerateArray().Select(e => e.GetInt32()).ToArray();
        Assert.Equal((attacker, target), (words[0], words[1]));
        var outcome = Segment(@case, to, to, "mode 3 driver call at the resolver's entry", w =>
        {
            w.World.Flow.Links.AiTurn = a => w.World.CombatAi.TakeTurn(a);
            w.World.CombatAi.Links = new SpyLinks(w.World, (a, t, d) =>
            {
                seen = (a, t, d);
                throw new StopReplay();
            });
            var active = attacker;
            w.World.Flow.Step(3, ref active);
        });
        Report(outcome);
        Assert.NotNull(seen);
        Assert.Equal((attacker, target, words[4]), seen);
    }

    /// <summary>The AI's links with the attack replaced by a spy; everything else is the world's.</summary>
    private sealed class SpyLinks(GameWorld world, Action<int, int, int> attack) : IAiLinks
    {
        private readonly AiLinks _real = new(world);

        public int AiMode(int actor) => _real.AiMode(actor);

        public int Resolve(int attacker, int target, byte[] list, int distance)
        {
            attack(attacker, target, distance);
            return 0;
        }

        public int AmmoLeft(byte[] list, int item, int itemType, bool use) => _real.AmmoLeft(list, item, itemType, use);

        public int DamageBonus(int actor) => _real.DamageBonus(actor);

        public int SizeModifier(int item, int itemType) => _real.SizeModifier(item, itemType);

        public int SkillLevel(int actor, int skill) => _real.SkillLevel(actor, skill);

        public int CasterLevel(int actor) => _real.CasterLevel(actor);

        public void EndTurn(int actor) => _real.EndTurn(actor);

        public void Hold(int actor, int mode) => _real.Hold(actor, mode);

        public void BeginTurn(int actor) => _real.BeginTurn(actor);

        public void CastPower(int caster, int target, int power, int level, int pixelX, int pixelY, int tileX, int tileY) =>
            _real.CastPower(caster, target, power, level, pixelX, pixelY, tileX, tileY);

        public int UsablePowers(int actor, Span<short> into, int kinds, int group) => _real.UsablePowers(actor, into, kinds, group);

        public int PowerUses(int actor, int power) => _real.PowerUses(actor, power);

        public void SpendPowerUse(int actor, int power) => _real.SpendPowerUse(actor, power);

        public int PowerRange(int actor, int power) => _real.PowerRange(actor, power);

        public IReadOnlyList<int> AreaTargets(int actor, int power, int pixelX, int pixelY, int mask) => _real.AreaTargets(actor, power, pixelX, pixelY, mask);

        public bool InnateAvailable(int actor, int power) => _real.InnateAvailable(actor, power);
    }
}
