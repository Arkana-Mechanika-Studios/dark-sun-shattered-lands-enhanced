using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

// The callers of the per-target wrapper that belong to the engine's own part: the attack, the rest script and the counter hook.
public sealed partial class PowerEngine
{
    /// <summary>Applies a blow's hit as the attack caller pushes it; the damage may be changed. Returns the result byte.</summary>
    // orig: sub_62E5A exe 0x5883A's call of sub_80F98: descriptor -1, the native mask, twice the damage, word 7 = distance above 1, word 8 = 4
    // for a flanking blow, word 10 the attack's byte, word 11 the attacker's first class level, word 12 its allegiance
    public PowerResult ApplyHit(in HitInfo hit, ref int damage)
    {
        var word = unchecked((ushort)damage);
        var power = new PowerHit((short)hit.Target, (short)hit.Attacker, (short)hit.Power, (ushort)hit.Flags, unchecked((ushort)hit.DoubledDamage),
            (byte)(hit.Ranged ? 1 : 0), (short)hit.FlankBits, (short)hit.Distance, (byte)hit.Swing, (byte)hit.AttackerLevel, (byte)hit.AttackerAllegiance);
        var result = ApplyToTarget(power, ref word);
        damage = (short)word;
        return result;
    }

    /// <summary>The rest script's power application: a power of a caster on a target, without the cast dispatcher's permission or debit.</summary>
    // orig: request_rest_spell sub_885E2 exe 0x809A2 (descriptor, target, caster, ability): sub_80F98(target, caster, descriptor, 0, &damage = 0,
    // 0, 0, 0, distance 8, 99, ability, caster's allegiance & 7)
    public PowerResult RestScript(short descriptor, short target, short caster, byte ability)
    {
        ushort damage = 0;
        var allegiance = (byte)(Records.CombatantOf(caster)[CombatRecords.Allegiance] & 7);
        return ApplyToTarget(new PowerHit(target, caster, descriptor, 0, 0, 0, 0, 8, 99, ability, allegiance), ref damage);
    }

    /// <summary>The condition counter hook's core call: poison (kind 1) hurts the actor by 2d4.</summary>
    // orig: sub_80E1B exe 0x7897B: rolls 2d4 for every kind; kind 1 calls sub_80F98(actor, actor, 18, mask 64, &roll, auxiliary 8, 0, word 8 = 2,
    // distance 8, 99, level = the effect strength of the kind, allegiance 7); the hook returns 1
    public int ConditionTick(short actor, short kind)
    {
        var roll = (ushort)Dice.Roll(World.Random.Next, 2, 4);
        if (kind == 1)
        {
            var level = (byte)World.CombatEffects.EffectStrength(actor, kind);
            ApplyToTarget(new PowerHit(actor, actor, 0x12, 0x40, 8, 0, 2, 8, 99, level, 7), ref roll);
        }
        return 1;
    }
}
