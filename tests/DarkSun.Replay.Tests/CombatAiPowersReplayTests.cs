using DarkSun.Content;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// The first AI turn of the arena fight in the original case arena-turns (oracle/contracts/combat): actor 42 (the companion) casts at
/// creature 44, whose apply_damage entry (call 52, checkpoint 8) is (44, 4). The segment starts at the selector's entry (checkpoint 7, the
/// random state 3736036224) and runs the C# turn through the combat machine; what the original recorded between the two is ten random draws.
/// </summary>
public sealed class CombatAiPowersReplayTests(ITestOutputHelper output)
{
    [Fact]
    public void TheCompanionsFirstTurnCastsAtCreature44WithTheRecordedDraws()
    {
        var @case = CombatCase.Load("arena-turns", GameDirectory.Locate(), CombatTurnsReplayTests.Save());
        if (@case.Problems.Count > 0)
        {
            output.WriteLine("NOT REPLAYABLE: " + string.Join("; ", @case.Problems));
            return;
        }
        var world = CombatReplayWorld.Restore(GameDirectory.Locate()!, CombatTurnsReplayTests.Save()!);
        // the case projects no character classes, levels, spell list or combat power chance: the story actors are created as Request 14 does (their
        // records are the game's own), then the checkpoint's cells are written over them
        world.World.Request(14, 3, 0, 0);
        world.Apply(@case.States[7]);
        var casts = new List<string>();
        var inner = new AiLinks(world.World);
        world.World.CombatAi.Links = new CastSpy(inner, casts);
        var before = world.Project();
        var active = CombatState.NoActor;
        var result = world.World.Flow.Step(4, ref active);
        output.WriteLine($"Step(4) -> {result}, active {active}, casts [{string.Join("; ", casts)}], random {world.World.Random.State} "
            + $"(checkpoint 7 {@case.States[7]["random_state"]}, checkpoint 8 {@case.States[8]["random_state"]})");
        var after = world.Project();
        foreach (var key in after.Keys.Where(k => k.EndsWith("/hit_points", StringComparison.Ordinal) && before.TryGetValue(k, out var was) && was != after[k]))
        {
            output.WriteLine($"  {key}: {before[key]} -> {after[key]}");
        }
        Assert.Equal(42, active);
        Assert.Equal(2, result);
        // the companion draws a weight for each of its five powers and picks power 18 (a missile), which lands on creature 44 (pool 7, 72 hit
        // points) for 4: the original's apply_damage(44, 4), after ten draws that leave the random state of checkpoint 8
        Assert.Equal(["42 -> -1 power 18 at (536,456)"], casts);
        Assert.Equal((uint)@case.States[8]["random_state"], (uint)world.World.Random.State);
        Assert.Equal(72, before["combat/7/hit_points"]);
        Assert.Equal(68, after["combat/7/hit_points"]);
        Assert.Equal(@case.States[8]["combat/7/hit_points"], before["combat/7/hit_points"]);
    }

    private sealed class CastSpy(IAiLinks inner, List<string> casts) : IAiLinks
    {
        public int AiMode(int actor) => inner.AiMode(actor);

        public int Resolve(int attacker, int target, byte[] list, int distance) => inner.Resolve(attacker, target, list, distance);

        public int AmmoLeft(byte[] list, int item, int itemType, bool use) => inner.AmmoLeft(list, item, itemType, use);

        public int DamageBonus(int actor) => inner.DamageBonus(actor);

        public int SizeModifier(int item, int itemType) => inner.SizeModifier(item, itemType);

        public int SkillLevel(int actor, int skill) => inner.SkillLevel(actor, skill);

        public int CasterLevel(int actor) => inner.CasterLevel(actor);

        public void EndTurn(int actor) => inner.EndTurn(actor);

        public void Hold(int actor, int mode) => inner.Hold(actor, mode);

        public void BeginTurn(int actor) => inner.BeginTurn(actor);

        public void CastPower(int caster, int target, int power, int level, int pixelX, int pixelY, int tileX, int tileY)
        {
            casts.Add($"{caster} -> {target} power {power} at ({pixelX},{pixelY})");
            inner.CastPower(caster, target, power, level, pixelX, pixelY, tileX, tileY);
        }

        public int UsablePowers(int actor, Span<short> into, int kinds, int group) => inner.UsablePowers(actor, into, kinds, group);

        public int PowerUses(int actor, int power) => inner.PowerUses(actor, power);

        public void SpendPowerUse(int actor, int power) => inner.SpendPowerUse(actor, power);

        public int PowerRange(int actor, int power) => inner.PowerRange(actor, power);

        public IReadOnlyList<int> AreaTargets(int actor, int power, int pixelX, int pixelY, int mask) => inner.AreaTargets(actor, power, pixelX, pixelY, mask);

        public bool InnateAvailable(int actor, int power) => inner.InnateAvailable(actor, power);
    }
}
