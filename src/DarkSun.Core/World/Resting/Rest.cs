using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;
using DarkSun.Core.Text;

namespace DarkSun.Core.World.Resting;

/// <summary>Resting the party: recovery, status normalisation, the recovery spells, the time that passes and the events due (part "srest").</summary>
// orig: sub_882AD exe 0x8066D (the maintainers' notes (not published), the maintainers' notes (not published)); tests: Step6RestTests, Step6RestReplayTests
public sealed class Rest(GameWorld world)
{
    // orig: the strings DS:2524 and DS:253D (sub_5FCAE)
    private static string RefusalText => OriginalText.Get(OriginalMessage.RestRefusal);
    private static string RestingText => OriginalText.Get(OriginalMessage.PartyRests);

    private const int StatusOk = (int)CombatStatus.Okay;
    private const int StatusOutCold = (int)CombatStatus.OutCold;
    private const int StatusStunned = (int)CombatStatus.Stunned;
    private const int StatusGone = (int)CombatStatus.Gone;
    private const int LethalDamage = 1000;
    private const int FirstSkill = 0x0B;
    // orig: the recovery powers rest casts for the party's best ability: three at a score of 5, a fourth at 7 (the numbers 96 and 118 have no name yet)
    private static readonly int[] StrongSpells = [96, (int)PowerId.RaiseStrengthToBase, (int)PowerId.FreeMovement105];
    private const int HighSpell = 118;

    /// <summary>The world whose party rests.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The spell counters rest rebuilds.</summary>
    public RestCache Cache { get; } = new(world);

    /// <summary>Rests the party for a number of hours; revive 1 also raises the fallen.</summary>
    // orig: sub_882AD exe 0x8066D (revive, signed hours)
    // C: the early refusal returns without touching anything; Request 1 passes (1, hours) and Request 4 (0, hours)
    public void Run(short revive, short hours)
    {
        // orig: 377E:0019 (the mode word) forbids resting: the message, nothing else
        if (World.Registers.InCombat)
        {
            World.Notice(RefusalText);
            return;
        }
        // orig: DS:0BC9 == 1 (the scene runs) shows the resting message and goes on
        if (World.SceneMode == SceneModes.Running)
        {
            World.Notice(RestingText);
        }

        var healers = RebuildAndFindHealers(revive);

        // second pass: the conditions are taken before anything is removed
        for (var actor = World.NextPartyMember(ObjectStore.NoObject); actor != ObjectStore.NoObject; actor = World.NextPartyMember(actor))
        {
            Recover(actor, revive, healers);
        }

        // orig: sub_64479 (far 41BE:00ED) forgets the prepared powers; the time passes; the events due run
        World.Flow.End.ForgetPowers();
        World.Time.PassHours((short)(hours * 60));
        World.Time.Dispatch();
    }

    /// <summary>The party members whose recovery abilities are the best, and their scores.</summary>
    private readonly record struct Healers(int FirstScore, int FirstActor, int SecondScore, int SecondActor);

    // first pass: rebuilds every member's counters, normalises the statuses (revive 1 sets all well; the stunned and out cold wake up) and finds
    // the best two recovery abilities among the members that are well
    private Healers RebuildAndFindHealers(short revive)
    {
        var bestFirst = 0;
        var bestFirstActor = 0;
        var bestSecond = 0;
        var bestSecondActor = 0;
        for (var actor = World.NextPartyMember(ObjectStore.NoObject); actor != ObjectStore.NoObject; actor = World.NextPartyMember(actor))
        {
            Cache.Rebuild(actor);
            var record = Direct(actor);
            if (revive == 1 || record[CombatRecords.Status] is StatusStunned or StatusOutCold)
            {
                record[CombatRecords.Status] = StatusOk;
            }
            if (record[CombatRecords.Status] != StatusOk)
            {
                continue;
            }
            var first = World.Powers.StatMaxFirst((short)actor);
            if (first > bestFirst)
            {
                (bestFirst, bestFirstActor) = (first, actor);
            }
            var second = World.Powers.StatMaxLow((short)actor);
            if (second > bestSecond)
            {
                (bestSecond, bestSecondActor) = (second, actor);
            }
            // orig: the best skill 11 is kept but never read
            _ = CombatStats.ClassLevel(World.Objects, actor, FirstSkill);
        }
        return new Healers(bestFirst, bestFirstActor, bestSecond, bestSecondActor);
    }

    // second pass, one member: the recovery spells of the best healers, the fallen raised (revive 1), poison removed, and the points, strength
    // and a lethal revive effect settled
    private void Recover(int actor, short revive, Healers healers)
    {
        var (bestFirst, bestFirstActor, bestSecond, bestSecondActor) = healers;
        var conditions = World.ConditionsOf(actor);
        if (bestFirst >= 5)
        {
            CastAll(actor, bestFirstActor, bestFirst, StrongSpells);
        }
        if (bestSecond >= 5)
        {
            CastAll(actor, bestSecondActor, bestSecond, StrongSpells);
        }
        if (bestSecond >= 7)
        {
            World.Powers.RestScript(HighSpell, (short)actor, (short)bestSecondActor, (byte)bestSecond);
        }
        var effects = World.Effects ?? throw new Scripting.ScriptUnsupportedException("The actors' effects are not held by this world.");
        var direct = Direct(actor);
        if (revive == 1 && direct[CombatRecords.Status] != StatusGone)
        {
            effects.RemoveKind((short)actor, (byte)EffectKind.Poisoned);
            direct = Direct(actor);
            direct[CombatRecords.Status] = StatusOk;
            if (CombatRecords.Word(direct, CombatRecords.HitPoints) < 1)
            {
                CombatRecords.SetWord(direct, CombatRecords.HitPoints, 1);
            }
        }
        effects.RemoveKind((short)actor, (byte)EffectKind.Acid);
        direct = Direct(actor);
        if (direct[CombatRecords.Status] == StatusOk)
        {
            // orig: the hit points and psionic points come back from the character's base words, through the catalog's record
            var records = World.CombatRecords;
            var combat = records.CombatantOf(actor);
            var character = records.Character(records.CharacterOfCombatant(World.Objects.Entry(actor).Index));
            CombatRecords.SetWord(combat, CombatRecords.HitPoints, CombatRecords.Word(character, CombatRecords.BaseHitPoints));
            CombatRecords.SetWord(combat, CombatRecords.PsionicPoints, CombatRecords.Word(character, CombatRecords.BasePsionicPoints));
            // orig: derived strength (combat +34) goes back to the base strength (character +27) unless it is no more than the base and the
            // wasting condition (effect 13) was there before the removals
            var baseStrength = (sbyte)character[CombatRecords.BaseStrength];
            direct = Direct(actor);
            var current = (sbyte)direct[CombatRecords.Abilities];
            if (baseStrength < current || !ActorConditions.Test(conditions, EffectKind.Diseased))
            {
                direct[CombatRecords.Abilities] = (byte)baseStrength;
            }
        }
        // orig: effect 35 in the earlier snapshot (byte 4 bit 8) still kills, though the effect was just removed
        if (PoisonKills(conditions, World.ConditionsOf(actor), World.Fixed))
        {
            World.Attacks.ApplyDamage(actor, LethalDamage);
        }
    }

    /// <summary>Whether the rest kills a poisoned member: from the conditions read before the rest's cures, or from those after them.</summary>
    // C: the last step of Recover
    // BUG: the poison test reads the conditions copied before the cures, so a member whose poison a 7th-level druid's free Neutralize Poison (or a
    // revival) just removed dies anyway
    internal static bool PoisonKills(ActorConditions beforeCures, ActorConditions afterCures, bool fixedMode) =>
        // FIX(rest-poison-before-cure): only a member still poisoned after the rest's cures dies
        ActorConditions.Test(fixedMode ? afterCures : beforeCures, EffectKind.Poisoned);

    // orig: the cast of a recovery spell: sub_885E2 (descriptor, target, caster, ability byte) via a local call
    private void CastAll(int target, int caster, int ability, int[] spells)
    {
        foreach (var spell in spells)
        {
            World.Powers.RestScript((short)spell, (short)target, (short)caster, (byte)ability);
        }
    }

    // orig: the combat record at DS:1665 + 58 * handle (the handle itself, not its catalog index)
    // C: the guest's handle (0x20B) is beyond the pool, so the catalog's record stands in for it
    private Span<byte> Direct(int actor)
    {
        var objects = World.Objects;
        var pool = objects.Pool(ObjectKind.Combatant) ?? throw new Scripting.ScriptUnsupportedException("The Combatant pool is not loaded.");
        var stride = objects.Layout.Stride(ObjectKind.Combatant);
        return (uint)((actor + 1) * stride) <= (uint)pool.Length ? World.CombatRecords.Combatant(actor) : World.CombatRecords.CombatantOf(actor);
    }
}
