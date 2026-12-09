using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

/// <summary>What the per-target engine shows: the impact, the damage and the target after an effect. Null by default.</summary>
// orig: far calls 42F2:0048 and 42F2:004D of sub_81009 (42F2:0043 is Viewport.CreateAnimateRemove) and sub_81DF1 (overlay 192); the sounds go to ICombatHost.Sound (sub_29C5F)
// UNCERTAIN: pcast's IPowerPresentation may take these members over
public interface ICorePresentation
{
    /// <summary>The damage shown on a target (42F2:0048).</summary>
    void DamageShown(short damage, short target, ushort mask);

    /// <summary>The target shown (42F2:004D).</summary>
    void TargetShown(short target);
}

/// <summary>The presentation of a world that shows nothing.</summary>
public sealed class NullCorePresentation : ICorePresentation
{
    public static NullCorePresentation Instance { get; } = new();

    public void DamageShown(short damage, short target, ushort mask)
    {
    }

    public void TargetShown(short target)
    {
    }
}

// The per-target wrapper and body, the duration and the damage presenter (part "pcore").
public sealed partial class PowerEngine
{
    private const int WeaponBlow = -1;
    private const int NullPowerDescriptor = 0xC0;
    private const short UnlimitedDuration = -9999;
    private const ushort CombatIconHidden = 41;

    /// <summary>What the engine shows; nothing until the host supplies it.</summary>
    public ICorePresentation CorePresentation { get; set; } = NullCorePresentation.Instance;

    /// <summary>Set while an item's passive power is applied: the duration is then -9999 (no expiry).</summary>
    // orig: word DS:5402 (set by the item wear code, the maintainers' notes (not published))
    public bool PassivePower { get; set; }

    /// <summary>Applies a power or a blow to one target: the wrapper of the per-target engine. Returns the result byte.</summary>
    // orig: sub_80F98 exe 0x78BA8: a melee power (sub_846A1) or a damage pointer with a nonzero offset counts the source's effects 23 and 24
    // down (sub_7EF53), then the body runs, the deferred stack drains and the body's result returns
    public PowerResult ApplyToTarget(in PowerHit hit, ref ushort damage)
    {
        if (IsMeleeDescriptor(hit.Descriptor) || !hit.NullDamagePointer)
        {
            World.CombatEffects.RemoveEffect(hit.Source, 0x17);
            World.CombatEffects.RemoveEffect(hit.Source, 0x18);
        }
        var result = Resolve(hit, ref damage);
        DrainDeferred();
        return result;
    }

    // orig: sub_846A1 exe 0x7C2B1: -1 reads as kind 4; kinds 0 and 2 are melee
    private bool IsMeleeDescriptor(short descriptor) => descriptor != WeaponBlow && (Descriptor(descriptor).RepeatInfo & 3) is 0 or 2;

    /// <summary>The per-target engine's body. Returns the result byte.</summary>
    // orig: sub_81009 exe 0x78C19
    // DIVERGENCE: the target's combat row is read for the icon word only when the target is a combatant (the original reads whatever the
    // catalog index names)
    public PowerResult Resolve(in PowerHit hit, ref ushort damage)
    {
        var records = Records;
        var target = hit.Target;
        var source = hit.Source;
        var descriptor = hit.Descriptor;
        var result = PowerResult.None;
        var kind = records.Kind(target);
        if (kind == ObjectKind.Combatant && (ushort)CombatRecords.Word(records.CombatantOf(target), 22) == CombatIconHidden)
        {
            return result;
        }
        if (descriptor == NullPowerDescriptor)
        {
            return result;
        }
        if (kind == ObjectKind.Item)
        {
            if (damage > 0)
            {
                World.Damage.Apply(target, (short)damage);
                result = PowerResult.Damage;
            }
            return result;
        }
        var blow = descriptor == WeaponBlow;
        if (!blow && (Descriptor(descriptor).Flags & 0x0200) != 0)
        {
            // orig: the mode word 377E:0019 (name 0x20): 0 and 1 reject
            if (World.Registers.Mode is CombatMode.None or CombatMode.Starting)
            {
                return result;
            }
        }
        var targetConditions = World.ConditionsOf(target);
        var sourceConditions = World.ConditionsOf(source);
        short condition = 0;
        short duration = 0;
        if (!blow)
        {
            condition = PowerCondition(descriptor, Descriptor(descriptor).Condition, World.Fixed);
            // orig: DS:5402 selects the unlimited duration, else the duration helper 428F:0075 (sub_7F403)
            duration = PassivePower ? UnlimitedDuration : Duration(descriptor, hit.Level);
        }
        var saved = false;
        // C: every false return of the resistance gate writes the percentage first; 100 is only the initial value
        uint percent = 100;
        if (Ineligible(target, source, targetConditions, descriptor, hit.Argument7, hit.Argument8)
            || !PassesTargetGate(target, source, targetConditions, sourceConditions, descriptor, hit.DamageMask, damage, hit.Distance,
                hit.Argument10, hit.Level, hit.SourceAllegiance)
            || Resists(target, targetConditions, descriptor, hit.DamageMask, ref percent, hit.Level))
        {
            return Finish(hit, result);
        }
        if (!blow)
        {
            var flags = Descriptor(descriptor).Flags;
            saved = Save(target, source, descriptor, hit.Level);
            if (saved)
            {
                percent = (flags & 0x8000) != 0 ? 0 : percent >> 1;
            }
            else if (condition != 0)
            {
                var effects = World.Effects ?? throw new ScriptUnsupportedException("The actors' effects are not held by this world.");
                if (Descriptor(descriptor).DurationScale != -1)
                {
                    effects.RemoveKind(target, (byte)condition);
                }
                effects.ApplyChecked(target, source, descriptor, (sbyte)condition, duration, 0);
                result |= PowerResult.Effect;
            }
        }
        damage = AdjustDamage(damage, hit.DamageAuxiliary, target, source, targetConditions, hit.DamageMask, descriptor, (short)(saved ? 1 : 0));
        damage = unchecked((ushort)((uint)damage * percent / 100));
        if (damage > 0)
        {
            result |= PowerResult.Damage;
            PresentDamage(target, descriptor, hit.DamageMask, damage);
        }
        var impact = blow ? (short)-1 : ImpactAnimation(descriptor);
        Dispatch(target, source, targetConditions, descriptor, (byte)(saved ? 1 : 0), ref result, hit.Level, hit.SourceAllegiance, duration);
        if ((result & PowerResult.Effect) != 0 && (result & PowerResult.Damage) == 0)
        {
            if (!blow)
            {
                World.CombatHost.Sound(Descriptor(descriptor).Sound);
            }
            if (World.SceneMode == 1)
            {
                var actors = World.Actors;
                if (impact != -1 && (actors.Flags(target) & ActorFlags.Hidden) == 0)
                {
                    var (x, y) = actors.CachedPosition(target);
                    // orig: 42F2:0043, sub_8A55E (template, x, y, force: a party member's impact is shown even off screen)
                    World.Engine.View.CreateAnimateRemove(impact, x, y, target < 4 ? 1 : 0);
                }
            }
            else
            {
                CorePresentation.TargetShown(target);
            }
        }
        return Finish(hit, result);
    }

    /// <summary>The condition a power gives an unsaved target, as the core reads it from the record (byte +25).</summary>
    // BUG: the preserver's Dispel Magic (record 26) gives condition 50 (no spell use), so everyone in its area, the caster's party too, is barred from casting
    internal static short PowerCondition(short descriptor, sbyte condition, bool fixedMode) =>
        // FIX(preserver-dispel-no-spell-use): the preserver's Dispel Magic gives no condition, as the priest's (record 98) gives none
        fixedMode && descriptor == (short)PowerId.DispelByChance26 ? (short)0 : condition;

    // orig: the tail at exe 0x78FAB (label 0391), reached by the gates' rejections too: a blow's sound, 5 for a miss, else the target's
    // character sound word +0x42 (4 when zero)
    private PowerResult Finish(in PowerHit hit, PowerResult result)
    {
        if (hit.Descriptor == WeaponBlow)
        {
            if ((result & PowerResult.Damage) != 0)
            {
                var sound = CombatRecords.Word(Records.CharacterOf(hit.Target), 0x42);
                World.CombatHost.Sound(sound == 0 ? 4 : sound);
            }
            else
            {
                World.CombatHost.Sound(5);
            }
        }
        return result;
    }

    // orig: sub_81009: the descriptor's word +20, else the effect-visual row's impact word (3C81:0003 + 18 * row), else -1
    private short ImpactAnimation(short descriptor)
    {
        var record = Descriptor(descriptor);
        if (record.Impact != -1)
        {
            return record.Impact;
        }
        var row = record.EffectVisual;
        if (row == -1)
        {
            return -1;
        }
        return (short)(Gate.VisualByte(row, 3) | Gate.VisualByte(row, 4) << 8);
    }

    /// <summary>The duration of a descriptor's condition at a level.</summary>
    // orig: the far call 428F:0075 = sub_7F403 exe 0x76CB3: word +7 * (dice (byte +4: low nibble count, high nibble sides, sub_63272) +
    // word +5 * (max(level, 1) + signed high nibble of byte +30) / max(byte +29 & 7, 1)), capped at 0x7FFF; word +7 of -9999 returns -9999;
    // the body reads AX
    public short Duration(short descriptor, byte level)
    {
        if (descriptor == WeaponBlow)
        {
            return 0;
        }
        if (level < 1)
        {
            level = 1;
        }
        var record = Descriptor(descriptor);
        if (record.DurationScale == UnlimitedDuration)
        {
            return UnlimitedDuration;
        }
        int divisor = record.Bytes[0x1D] & 7;
        if (divisor < 1)
        {
            divisor = 1;
        }
        int nibble = unchecked((short)(record.Bytes[0x1E] << 8)) >> 12;
        var quotient = unchecked((int)((uint)(ushort)record.Word(5) * (uint)(level + nibble))) / divisor;
        var dice = Dice.Roll(World.Random.Next, record.Bytes[4] & 0xF, record.Bytes[4] >> 4 & 0xF, 0);
        var product = record.DurationScale * (dice + quotient);
        return unchecked((short)(product > 0x7FFF ? 0x7FFF : product));
    }

    /// <summary>Presents damage on a target and applies it through the final damage service.</summary>
    // orig: sub_81DF1 exe 0x79A01 (target, descriptor, mask, damage): a nonzero damage of a descriptor whose reach (sub_8C76F at level 1) is above
    // 8 against a target with trait 0x17 gains 1000; the target's effect 2 counts down; the damage is shown; sub_62BBA applies it
    public void PresentDamage(short target, short descriptor, ushort mask, ushort damage)
    {
        if (damage != 0 && descriptor != -1 && World.Targeting.ReachOf(descriptor, 1) > 8 && World.Rules.Trait(target, 0x17))
        {
            damage = unchecked((ushort)(damage + 1000));
        }
        World.CombatEffects.RemoveEffect(target, 2);
        if (World.SceneMode == 1)
        {
            CorePresentation.DamageShown((short)damage, target, mask);
        }
        else
        {
            CorePresentation.TargetShown(target);
        }
        World.Damage.Apply(target, (short)damage);
    }
}
