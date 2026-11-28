using DarkSun.Core.Objects;

using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

/// <summary>
/// The hit and spell effect engine behind combat: a hit and a cast go to the power engine, effect counters count down (and tick), healing
/// and effect strengths work.
/// </summary>
// orig: sub_80F98 exe 0x78BA8 (through PowerEngine.ApplyHit), sub_7F9F5 exe 0x772A5 (through PowerEngine.Cast), sub_7EF53 exe 0x76803 with
// sub_80E1B exe 0x7897B (matched), sub_8400D exe 0x7BC1D with sub_845BD exe 0x7C1CD (mechanical asm, to move to EffectServices.Heal),
// sub_7EEDC exe 0x7678C with sub_89636 exe 0x81B16 (mechanical asm)
public sealed class PowerEffects(GameWorld world) : ICombatEffects
{
    private const int FirstSpellPower = 0x8A;
    private const int SpellSlotsPerMember = 0x22;

    /// <inheritdoc />
    // orig: sub_80F98 exe 0x78BA8 through the power engine (PowerEngine.ApplyHit maps the hit as the attack caller pushes it)
    public bool ApplyHit(in HitInfo hit, ref int damage) => world.Powers.ApplyHit(hit, ref damage) != PowerResult.None;

    /// <inheritdoc />
    // orig: sub_7F9F5 exe 0x772A5
    public bool CastPower(in CastRequest request) => world.Powers.Cast(request) != 0;

    /// <inheritdoc />
    // orig: sub_7EF53 exe 0x76803 (matched): the effects of the kind that count down lose one per call; at 0 a party member's prepared flag
    // of the power goes (bit 2 of the table at 37F0:0077) and the effect is removed
    public void RemoveEffect(int actor, int kind)
    {
        if (world.Effects is not { } effects)
        {
            return;
        }
        var table = effects.Table;
        var index = table.FindKind((short)actor, (byte)kind);
        while (table.Owner(index) == actor && index < table.Count)
        {
            if (table.Kind(index) != (byte)kind || table.Countdown(index) == 0)
            {
                index++;
                continue;
            }
            table.SetCountdown(index, (byte)(table.Countdown(index) - Tick(actor, kind)));
            if (table.Countdown(index) != 0)
            {
                index++;
                continue;
            }
            var (parameter, source) = (table.Parameter(index), table.Source(index));
            if (!(parameter < FirstSpellPower || source >= PartyRoster.Size))
            {
                world.CombatState.PowerFlags[source * SpellSlotsPerMember + parameter - FirstSpellPower] &= 0xFD;
            }
            effects.RemoveSerial((short)actor, table.Serial(index));
        }
    }

    // orig: sub_80E1B exe 0x7897B (matched): the effect's tick (PowerEngine.ConditionTick)
    private int Tick(int actor, int kind) => world.Powers.ConditionTick((short)actor, (short)kind);

    private int EffectStrengthOf(int actor, int kind) => EffectStrength(actor, kind);

    /// <inheritdoc />
    // orig: sub_8400D exe 0x7BC1D with sub_845BD exe 0x7C1CD: EffectServices.Heal
    public void Heal(int actor, int amount) => world.EffectServices.Heal((short)actor, (short)amount);

    /// <inheritdoc />
    // orig: sub_7EEDC exe 0x7678C (matched): the sum over the actor's effects of the kind of the caster level of the effect's source and power
    public int EffectStrength(int actor, int kind)
    {
        if (world.Effects?.Table is not { } table)
        {
            return 0;
        }
        var index = table.FindKind((short)actor, (byte)kind);
        var sum = 0;
        while (table.Owner(index) == actor && index < table.Count)
        {
            if (table.Kind(index) == (byte)kind)
            {
                sum += CasterLevel(table.Source(index), table.Parameter(index));
            }
            index++;
        }
        return sum;
    }

    /// <summary>The level at which a source cast a power: its spell-class skill, its first class level, or the best of its skills.</summary>
    // orig: sub_89636 exe 0x81B16 (mechanical asm): the powers below 0x8A pick the best of the skills whose school mask matches the power
    // the two tables of that choice (3FB9:019D and 3800:0118) are the ExecutablePowerTable's; a world without one counts such a power as level 0 (recorded-entry batch 8 replays it against 16 captured calls)
    internal int CasterLevel(int source, int power)
    {
        var objects = world.Objects;
        if (power < FirstSpellPower)
        {
            // orig: sub_89636 exe 0x81B16, the powers below 0x8A: the best level (sub_6872F of the class and the source, a thirteenth to sixteenth class counting 7 less)
            // among the classes 1 to 19 whose mask (3800:0118 + 4 * class) shares a bit with the power's school mask (3FB9:019D + 7 * power)
            if (world.PowerTable is not ExecutablePowerTable executable || power < 0)
            {
                return 0;
            }
            var school = executable.SchoolMask(power);
            var best = 0;
            for (var classId = 1; classId < 20; classId++)
            {
                if ((executable.ClassMask(classId) & school) == 0)
                {
                    continue;
                }
                var found = CombatStats.SkillLevel(objects, source, classId);
                if (classId is >= 0x0D and <= 0x10)
                {
                    found -= 7;
                }
                best = Math.Max(best, found);
            }
            return best;
        }
        if (power < 0xAC)
        {
            return CombatStats.SkillLevel(objects, source, 0x0C);
        }
        if (power == 0xBE)
        {
            var best = 0;
            for (var skill = 1; skill < 5; skill++)
            {
                best = Math.Max(best, CombatStats.SkillLevel(objects, source, skill));
            }
            return best;
        }
        var character = world.CombatRecords.CharacterOf(source);
        var level = 0;
        for (var slot = 0; slot < 3; slot++)
        {
            level = Math.Max(level, (int)(sbyte)character[CombatRecords.ClassLevels + slot]);
        }
        return level;
    }

    /// <inheritdoc />
    // orig: sub_846A1 exe 0x7C2B1: the low two bits of the descriptor's byte 0; -1 and a world without a table read kind 4 (not melee)
    // DIVERGENCE: a world without a power table answers 4 for every power
    public int PowerKind(int power) => power == -1 || world.PowerTable is not { } table ? 4 : table.Record(power)[0] & 3;
}
