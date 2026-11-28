using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

// The target gate of the per-target engine (part "pgates").
public sealed partial class PowerEngine
{
    private const int ReflectedDescriptor = (int)PowerId.ReflectedBack;
    private const int RetaliationMask = 0x200;
    private const int GateLevel = 6;

    // the percent chance a deflecting target turns a power on itself
    private const int DeflectChance = 75;

    /// <summary>The race test of the retaliations: (the race word is 8, the retaliations are skipped).</summary>
    // orig: sub_82929 writes [bp-4] (exe 0x7A6D5) only when the source's combat word +22 is 0: the race byte, and a race other than 8 skips the
    // retaliations; otherwise exe 0x7A7A5 compares the stale [bp-4] with 8. It held the target's handle in 12 of the 13 reads of packet
    // fights/gpl049-residue-r1 (word +22 was 15; -4000 in the first of the fight) and in both of fights/gpl104-residue-r1
    // BUG: with a nonzero creature word the stale race word is taken as the target's handle, so a target with handle 8 is "race 8"
    internal static (bool RaceEight, bool Skip) RetaliationRace(short creatureWord, sbyte race, short target)
    {
        if (creatureWord != 0)
        {
            return (target == 8, false);
        }
        return (race == 8, race != 8);
    }

    /// <summary>The further condition, distance and targeting gate; true when the power goes on.</summary>
    // orig: sub_82929 exe 0x7A539 (target, source, far target conditions, far source conditions, descriptor, the damage MASK (word 3 of the hit, stack
    // +14, tested against 0x100), the damage word (stack +16, unused), distance (unused), core byte 10, level, allegiance (unused)); zero AL rejects
    // NOTE: the skeleton named the two words (damage, mask); the original's first is the mask, the second the damage
    public bool PassesTargetGate(short target, short source, ActorConditions targetConditions, ActorConditions sourceConditions, short descriptor,
        ushort mask, ushort damage, short distance, byte argument10, byte level, byte allegiance)
    {
        var result = true;
        var attackSlot = 0;
        if (targetConditions.Has(EffectKind.ImprovedAC))
        {
            World.CombatEffects.RemoveEffect(target, (int)EffectKind.ImprovedAC);
        }
        if (targetConditions.Has(EffectKind.CloakOfFear))
        {
            // orig: the reflected descriptor 78 at level 6, source and target reversed
            EnqueueCast(source, target, ReflectedDescriptor, GateLevel);
            World.CombatEffects.RemoveEffect(target, (int)EffectKind.CloakOfFear);
        }
        if (descriptor != -1 && ReachAtLevelOne(descriptor) <= 8 && !(descriptor >= 0x8A && descriptor < 0xAC))
        {
            if (targetConditions.Has(EffectKind.MirrorImages) && Dice.Roll(World.Random.Next, 1, 100) <= DeflectChance)
            {
                World.CombatEffects.RemoveEffect(target, (byte)EffectKind.MirrorImages);
                QueueSelfCast(target);
                return false;
            }
            var reflect = targetConditions.Has(EffectKind.GazeReflection) && FlagsBit7(descriptor) && ReachAtLevelOne(descriptor) <= 8;
            if (!reflect && targetConditions.Has(EffectKind.SpellTurning) && GroupOneToThree(descriptor) && Descriptor(descriptor).EffectVisual == -1)
            {
                World.CombatEffects.RemoveEffect(target, (byte)EffectKind.SpellTurning);
                reflect = true;
            }
            if (reflect)
            {
                // orig: the incoming descriptor with source and target reversed
                EnqueueCast(source, target, descriptor, level);
                return false;
            }
        }
        if (!Adjacent(source, target) || !TryCombatant(source, out var sourceCombat, out var sourceCharacter))
        {
            return result;
        }
        var combat = World.CombatRecords.Combatant(sourceCombat);
        var character = World.CombatRecords.Character(sourceCharacter);
        for (var slot = 0; slot < 3; slot++)
        {
            if ((sbyte)character[CombatRecords.AttackCounts + slot] > 0)
            {
                attackSlot = slot;
            }
        }
        var (raceEight, skipRetaliation) = RetaliationRace(CombatRecords.Word(combat, 22), (sbyte)character[CombatRecords.Race], target);
        if (!skipRetaliation)
        {
            if (argument10 == 0)
            {
                EnqueueIfTrait(target, source, 2, 0xAC);
                EnqueueIfTrait(target, source, 3, 0xAD);
                EnqueueIfTrait(target, source, 4, 0xAE);
                EnqueueIfTrait(target, source, 0x18, 0xBA);
                EnqueueIfTrait(target, source, 0x10, 0xB2);
                if (Dice.Roll(World.Random.Next, 1, 10) == 1)
                {
                    EnqueueIfTrait(target, source, 0x19, 0xB8);
                }
                EnqueueIfTrait(target, source, 0x18, 0xBB);
            }
            if (argument10 == attackSlot)
            {
                EnqueueIfTrait(target, source, 0xD, 0xB0);
                EnqueueIfTrait(target, source, 0xE, 0xB1);
                EnqueueIfTrait(target, source, 0xF, 0x77);
                if (raceEight && CombatStats.HighestLevel(World.Objects, source) >= 5)
                {
                    EnqueueCast(target, source, 0xBD, GateLevel);
                }
            }
        }
        if (targetConditions.Has(42) && (mask & 0x100) != 0 && IsRace(source, 9))
        {
            World.CombatEffects.RemoveEffect(target, 42);
            if (Save(target, source, 0x27, GateLevel))
            {
                var allegiance2 = (byte)(World.CombatRecords.CombatantOf(target)[CombatRecords.Allegiance] & 7);
                var roll = Dice.Roll(World.Random.Next, 2, 6);
                EnqueueCore(source, target, -1, RetaliationMask, (ushort)roll, 1, GateLevel, allegiance2);
                QueueNullCast(target, source);
                result = false;
            }
        }
        if (TryCombatant(target, out _, out var targetCharacter) && sourceConditions.Has(52)
            && World.CombatRecords.Character(targetCharacter)[CombatRecords.Race] == 14)
        {
            PresentDamage(target, -1, 0xFFFF, 1000);
        }
        return result;
    }
}
