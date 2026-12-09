using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

// The resistance gate and the percentages behind it (part "pgates").
public sealed partial class PowerEngine
{
    private const int WisdomOffset = CombatRecords.Abilities + 4;
    private const int SeenItemType = 0x7545;

    /// <summary>The resistance / immunity gate; true when the target is immune. Writes the damage percentage.</summary>
    // orig: sub_825AF exe 0x7A1BF (target, far target conditions, descriptor, mask, far 32-bit percentage, level); nonzero AX rejects
    public bool Resists(short target, ActorConditions targetConditions, short descriptor, ushort mask, ref uint percent, byte level)
    {
        if (mask != 0)
        {
            if (targetConditions.Has(EffectKind.Stoneskin))
            {
                World.CombatEffects.RemoveEffect(target, (int)EffectKind.Stoneskin);
                if ((mask & 0x38) != 0)
                {
                    return true;
                }
            }
            if ((mask & 0x38) != 0 && targetConditions.Has(EffectKind.Ironskin))
            {
                World.CombatEffects.RemoveEffect(target, (int)EffectKind.Ironskin);
                return true;
            }
        }
        if ((mask & 2) != 0 && (sbyte)CombatStats.ClassLevel(World.Objects, target, 3) >= 5)
        {
            return true;
        }
        // orig: movsx eax, ax into the far dword
        percent = (uint)(int)PsychicPercent(target, targetConditions, mask);
        if (percent == 0)
        {
            return true;
        }
        if (descriptor == -1)
        {
            return false;
        }
        if (descriptor >= 0 && descriptor < 0x8A && ResistanceRoll(target, descriptor, level))
        {
            return true;
        }
        // orig: the call at overlay 183:25C0 is a function that returns 0 (xor ax, ax), so condition 27 never rejects here
        if (targetConditions.Has(EffectKind.ProtParalysis) || targetConditions.Has(EffectKind.FreeAction))
        {
            var condition = Descriptor(descriptor).Condition;
            if (condition == (sbyte)EffectKind.Paralyzed || condition == (sbyte)EffectKind.Slowed)
            {
                return true;
            }
        }
        if (FlagsMask26(descriptor) && !(Group(descriptor) > (short)(SignedAbilityScore(target, 4) - 18)))
        {
            return true;
        }
        if (FlagsBit3(descriptor) && !(Group(descriptor) > (short)(SignedAbilityScore(target, 3) - 18)))
        {
            return true;
        }
        if (IsRace(target, 9))
        {
            if (FlagsMask26(descriptor) || (mask & 0x100) != 0 || (mask & 1) != 0)
            {
                return true;
            }
        }
        if (World.Rules.Trait(target, 5) && FlagsBit2(descriptor))
        {
            return true;
        }
        if (World.Rules.Trait(target, 0x15) && descriptor == 0xB)
        {
            return true;
        }
        if (ReachAtLevelOne(descriptor) > 8 && Descriptor(descriptor).EffectVisual != -1)
        {
            var row = Gate.VisualType(Descriptor(descriptor).EffectVisual) & 0xF;
            if (row != 1)
            {
                if (World.Rules.Trait(target, 0) || World.Rules.Trait(target, 1))
                {
                    return true;
                }
                if (World.Rules.Trait(target, 9) && (Gate.VisualType(Descriptor(descriptor).EffectVisual) & 0xF) == 2)
                {
                    return true;
                }
            }
        }
        switch (descriptor)
        {
            case 0x18:
                return CombatRecords.Word(World.CombatRecords.CombatantOf(target), 22) == 0xC;
            case 0x9B:
                return targetConditions.Has(49);
            case 0xC3:
                var list = new AttackList();
                list.Collect(World, target);
                return HoldsWeapon(SeenItemType, list);
            default:
                return false;
        }
    }

    // orig: sub_68B7C exe 0x5EC1C (CombatStats.AbilityScore) read as a signed byte (cbw)
    private int SignedAbilityScore(short target, int which) => (sbyte)CombatStats.AbilityScore(World.Objects, target, which);

    /// <summary>The target's resistance percentage to a descriptor.</summary>
    // orig: sub_82891 exe 0x7A4A1 (target, descriptor, level): character byte +41 (signed), +75 under condition 32 for descriptors with flags & 0x26,
    // halved under condition 31, less level + 30 for descriptor 64, never below 0; the return is the low byte
    public sbyte ResistancePercent(short target, short descriptor, byte level)
    {
        int value = (sbyte)World.CombatRecords.CharacterOf(target)[41];
        var conditions = World.ConditionsOf(target);
        if (conditions.Has(EffectKind.MindBar) && FlagsMask26(descriptor))
        {
            value += 0x4B;
        }
        if (value == 0)
        {
            return 0;
        }
        if (conditions.Has(EffectKind.LowResistance))
        {
            value /= 2;
        }
        if (descriptor == 0x40)
        {
            value -= level + 0x1E;
        }
        if (value < 0)
        {
            value = 0;
        }
        return (sbyte)value;
    }

    /// <summary>One draw of 1d100 against the target's resistance percentage; true when it resists.</summary>
    // orig: sub_81FB5 exe 0x79BC5: the roll is drawn before the percentage is read (unsigned byte)
    internal bool ResistanceRoll(short target, short descriptor, byte level)
    {
        var roll = Dice.Roll(World.Random.Next, 1, 100);
        return roll < (byte)ResistancePercent(target, descriptor, level);
    }

    /// <summary>The percentage of damage a mask leaves the target: the greatest resistance-record entry that covers the mask, halved or zeroed by conditions.</summary>
    // orig: sub_83882 exe 0x7B492 (target, far conditions, mask) with the psychic defence sub_677E8; 100 for a handle with no character
    private int PsychicPercent(short target, ActorConditions conditions, ushort mask)
    {
        var found = -1;
        var covered = 0;
        if (!TryCombatant(target, out var combat, out _))
        {
            return 100;
        }
        var type = (ushort)CombatRecords.Word(World.CombatRecords.Combatant(combat), 22);
        var record = Gate.ResistanceRecord(type);
        if (record != 0)
        {
            for (var slot = 0; slot < 4; slot++)
            {
                var value = Gate.ResistanceValue(record, slot);
                // C: the mask test is a signed int comparison against 0; the value is an unsigned byte compared with the running int
                if (!((short)(Gate.ResistanceMask(record, slot) & mask) <= 0 || value <= found))
                {
                    found = value;
                }
            }
        }
        if (found == -1)
        {
            found = 100;
        }
        if (conditions.Has(EffectKind.ProtCold))
        {
            covered = 4;
        }
        if (conditions.Has(EffectKind.ProtFire))
        {
            covered |= 2;
        }
        if (conditions.Has(EffectKind.ProtLightning))
        {
            covered |= 0x80;
        }
        if (conditions.Has(EffectKind.FireShield))
        {
            covered |= 6;
        }
        if (!((mask & covered) == 0 || (mask & ~(covered | 0x200)) != 0))
        {
            found /= 2;
        }
        if (conditions.Has(EffectKind.ProtEnergy) && EnergyContainmentStops(mask, World.Fixed))
        {
            found = 0;
        }
        if (mask == 0x400 && PsychicDefence(target, mask))
        {
            found = 0;
        }
        return found;
    }

    /// <summary>Whether Energy Containment (effect 0x25) takes all of a power with this damage mask: fire 2, cold 4, lightning 0x80 and 0x200 only.</summary>
    // C: the Energy Containment step of PsychicPercent
    // BUG: the test only asks that the mask has no other bit, so a power with no damage kind at all (a heal, a blessing) is stopped too
    internal static bool EnergyContainmentStops(ushort mask, bool fixedMode) =>
        (mask & -647) == 0
        // FIX(energy-containment-blocks-all): the mask must also name one of the energies the power holds back
        && (!fixedMode || (mask & 0x286) != 0);

    /// <summary>The psychic defence roll against a psionic mask: true when the target shrugs the power off. May spend the target's psionic points.</summary>
    // orig: sub_677E8 exe 0x5D718 (overlay 159; actor, mask), with the known level of overlay 159:0137 (exe 0x5C9E7) and sub_2D049 (exe 0x22449)
    private bool PsychicDefence(short actor, ushort mask)
    {
        if (!TryCombatant(actor, out var combat, out var character))
        {
            return false;
        }
        if (mask != 0x400)
        {
            return false;
        }
        var record = World.CombatRecords.Combatant(combat);
        var defence = (sbyte)record[WisdomOffset] - 7;
        if (actor < 4)
        {
            var spent = 0;
            for (var special = 0; special < 0x22; special++)
            {
                if (Gate.SpecialKind(special) != 0xFE || ((World.Psionics.Flags(actor, special) >> 1) & 1) == 0)
                {
                    continue;
                }
                var cost = (int)Gate.SpecialCost(special);
                var candidate = ((World.Psionics.Flags(actor, special) >> 3) & 0x1F) + cost / 2;
                if (candidate > defence && !(cost > CombatRecords.Word(record, CombatRecords.PsionicPoints)))
                {
                    defence = candidate;
                    spent = cost;
                }
            }
            CombatRecords.SetWord(record, CombatRecords.PsionicPoints, CombatRecords.Word(record, CombatRecords.PsionicPoints) - spent);
        }
        else
        {
            var level = (sbyte)World.CombatRecords.Character(character)[CombatRecords.ClassLevels];
            if (level > defence)
            {
                defence = level;
            }
        }
        if (defence < 1)
        {
            defence = 1;
        }
        // orig: two draws of sub_2D049(1, defence), the second only when the first is above DS 37F0:0076
        return PsionicRoll < RandomRange(1, defence) && PsionicRoll < RandomRange(1, defence);
    }
}
