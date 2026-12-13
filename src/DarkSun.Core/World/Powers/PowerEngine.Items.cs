using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Combat;
using DarkSun.Core.Text;

namespace DarkSun.Core.World.Powers;

// The leaves of the descriptor-specific dispatch that act on items and records (part "pdispatch").
public sealed partial class PowerEngine
{
    private const int ItemPriorityThreshold = 6;

    /// <summary>
    /// Gives an actor an item made from a template in an inventory slot; false, after the message, when none could be made.
    /// </summary>
    // orig: sub_81DBE exe 0x799CE (count, template, receiver, giver 9999, slot): sub_744B1 (Give with a slot) then, on 0, sub_5FCAE's text
    // [WeaponInHand]
    // C: Give with no giver makes items for the first object the receiver selector names, in the slot (3 here)
    internal bool CreateItemInSlot(int count, int template, int receiver, int slot)
    {
        var objects = World.Objects;
        var cursor = 0;
        var holder = objects.Next(ref cursor, receiver);
        var made = 0;
        if (holder != ObjectStore.NoObject && objects.Entry(holder).Kind is ObjectKind.Combatant or ObjectKind.Item)
        {
            made = World.CreateItems(holder, Math.Abs((short)template), (short)count, slot, null, null);
        }
        if (made != 0)
        {
            return true;
        }
        World.Notice(OriginalText.Get(OriginalMessage.WeaponInHand));
        return false;
    }

    /// <summary>The corrosion of the actor's first fitting melee weapon: it may be destroyed. Returns 1 (true) when one was.</summary>
    // orig: sub_82E4A exe 0x7AA5A: the first weapon entry (sub_6362A from -2, melee distance 1); 1d20 >= 8 - its enchantment keeps it
    internal bool CorrodeWeapon(short actor)
    {
        var list = new AttackList();
        list.Collect(World, actor);
        var entry = list.NextWeapon(Records, -2, 1, out _);
        if (entry == -1)
        {
            return false;
        }
        var enchantment = (sbyte)Records.Item(list.Index(entry))[CombatRecords.ItemEnchant];
        if (Dice.Roll(World.Random.Next, 1, 20) >= 8 - enchantment)
        {
            return false;
        }
        World.Notice((OriginalText.Get(OriginalMessage.WeaponCorroded) + "\n"));
        World.Contents.Graphs.Release(list.Bytes, entry);
        return true;
    }

    /// <summary>The wear of the actor's lowest-priority item: always 1, whether or not an item was used up.</summary>
    // orig: sub_82EDB exe 0x7AAEB: among the item entries the one with the lowest priority byte (+16) below 6 (the first of equals); 1d20 <
    // 15 - its enchantment consumes one of it (sub_63381)
    private bool WearOutItem(short actor)
    {
        var list = new AttackList();
        var count = list.Collect(World, actor);
        var chosen = -1;
        var lowest = ItemPriorityThreshold;
        for (var entry = 0; entry < count; entry++)
        {
            if (list.Kind(entry) != (int)ObjectKind.Item)
            {
                continue;
            }
            var priority = (sbyte)Records.Item(list.Index(entry))[CombatRecords.ItemPriorityByte];
            if (priority < lowest)
            {
                chosen = entry;
                lowest = priority;
            }
        }
        if (chosen != -1)
        {
            var enchantment = (sbyte)Records.Item(list.Index(chosen))[CombatRecords.ItemEnchant];
            if (Dice.Roll(World.Random.Next, 1, 20) < 15 - enchantment)
            {
                list.Consume(World, list.Index(chosen), chosen, 1);
            }
        }
        return true;
    }

    /// <summary>Whether acid destroys a piece of armour, from its special-power byte (+15) and its enchantment (+20); <paramref name="roll"/> rolls 1d20.</summary>
    internal static bool ArmorCorrodes(sbyte special, sbyte enchantment, Func<int> roll, bool fixedMode)
    {
        // FIX(acid-armour-reads-power-byte): the armour saves on its enchantment, as a weapon and a worn item do: destroyed on 1d20 < 10 - its plus
        if (fixedMode)
        {
            return roll() < 10 - enchantment;
        }
        // BUG: the armour's test reads its special-power byte where the weapon's and the wear's read the enchantment: armour with no power always goes, armour with one nearly never
        return special == 0 || roll() < 10 - special;
    }

    /// <summary>The corrosion of the actor's armour: the first item entry of slot 0, 6 or 9 may be destroyed. True when one was.</summary>
    // orig: sub_82FB4 exe 0x7ABC4: an item with a special byte (+15) of 0 always goes; otherwise it goes on 1d20 < 10 - the byte; the
    // scan goes on after a failed roll
    private bool CorrodeArmor(short actor)
    {
        var list = new AttackList();
        var count = list.Collect(World, actor);
        for (var entry = 0; entry < count; entry++)
        {
            if (list.Kind(entry) != (int)ObjectKind.Item)
            {
                continue;
            }
            var item = Records.Item(list.Index(entry));
            var slot = (sbyte)item[CombatRecords.ItemSlot];
            if (slot is not (0 or 6 or 9))
            {
                continue;
            }
            if (ArmorCorrodes((sbyte)item[CombatRecords.ItemSpecial], (sbyte)item[CombatRecords.ItemEnchant], () => Dice.Roll(World.Random.Next, 1, 20), World.Fixed))
            {
                World.Notice((OriginalText.Get(OriginalMessage.ArmorCorroded) + "\n"));
                World.Contents.Graphs.Release(list.Bytes, entry);
                return true;
            }
        }
        return false;
    }

    /// <summary>The check of a race-9 target: a roll against a level-adjusted number kills it, else the source's resident helper runs.</summary>
    // orig: sub_831A7 exe 0x7ADB7 (target, source, near result pointer, level): the target's character by sub_2D38F, race 9; its first
    // class level (above 4 plus one, at most 13) against the level (at most 14, minus one above 10 and again above 12); 1d20 >= 3 * the
    // difference + 10 (22 is 20) presents 1000 damage with descriptor and mask -1 and ORs bit 1; else sub_res_1a2f1 (an empty far routine
    // at exe 0x1F6F1 that ignores its argument) is called
    internal void DeathCheck(short target, short source, ref PowerResult result, byte level)
    {
        if (ActorFootprint.Character(World.Objects, target) is not { } character)
        {
            return;
        }
        var record = Records.Character(character);
        if (record[CombatRecords.Race] != 9)
        {
            return;
        }
        var classLevel = (int)(sbyte)record[CharacterLevel];
        if (classLevel > 4)
        {
            classLevel = Math.Min(classLevel + 1, 13);
        }
        var adjusted = Math.Min((int)level, 14);
        if (adjusted > 10)
        {
            adjusted--;
            if (adjusted > 12)
            {
                adjusted--;
            }
        }
        var threshold = (short)((classLevel - adjusted) * 3 + 10);
        if (threshold == 22)
        {
            threshold = 20;
        }
        if (Dice.Roll(World.Random.Next, 1, 20) >= threshold)
        {
            PresentDamage(target, -1, 0xFFFF, 1000);
            result |= PowerResult.Damage;
        }
    }

    /// <summary>Whether a target can be raised: not race 3 or 9, with both counters and the combat byte above zero, and status 5.</summary>
    // orig: sub_832CC exe 0x7AEDC (matched)
    private bool CanRevive(short target)
    {
        var combat = Records.CombatantOf(target);
        var character = Records.CharacterOf(target);
        return !(character[CombatRecords.Race] == 3 || character[CombatRecords.Race] == 9 || (sbyte)character[CombatRecords.BaseStrength] <= 0
            || (sbyte)combat[CombatAbility] <= 0 || (sbyte)character[CharacterRaiseCounter] <= 0 || (sbyte)combat[CombatRaiseCounter] <= 0
            || combat[CombatRecords.Status] != (byte)CombatStatus.Dead);
    }

    /// <summary>Gives the target condition 69 for 600 with an auxiliary, then puts it back in condition when it was down.</summary>
    // orig: sub_840D2 exe 0x7BCE2 (target, source, auxiliary byte, descriptor): the checked insertion, then sub_845BD
    internal void AddTemporaryHitPoints(short target, short source, byte auxiliary, short descriptor)
    {
        Effects().ApplyChecked(target, source, descriptor, (sbyte)EffectKind.ExtraHitpoints, 600, auxiliary);
        World.EffectServices.RestoreStatus(target);
    }

    /// <summary>Presents damage on the target (descriptor -1, mask 0x200), then gives the source condition 69 for 600 with the damage as
    /// auxiliary.</summary>
    // orig: sub_840FE exe 0x7BD0E (target, source, damage, descriptor): the presenter sub_81DF1, the checked insertion on the source
    // attributed to itself, then sub_845BD on the source
    private void DamageAndTemporaryHitPoints(short target, short source, byte auxiliary, ushort damage, short descriptor)
    {
        PresentDamage(target, -1, 0x200, damage);
        Effects().ApplyChecked(source, source, descriptor, (sbyte)EffectKind.ExtraHitpoints, 600, auxiliary);
        World.EffectServices.RestoreStatus(source);
    }

    /// <summary>
    /// Whether a creature's conditions allow a use of a power of a category (0..6; any other category allows it). Condition bytes are
    /// tested by bit: byte 4 bit 4 (immobile, effect 34) forbids every category.
    /// </summary>
    // orig: sub_83081 exe 0x7AC91 (category, actor, power), called by the spell and psionic wrappers' permission checks; the jump table
    // at exe 0x7AD7C: categories 0 and 1 share a case, 2 adds a test, 3 never, 4, 5 (with the power) and 6
    // C: category is compared unsigned; the conditions are those of the actor (sub_7F094)
    public bool MayUse(short category, short actor, short power)
    {
        var conditions = World.ConditionsOf(actor).Bytes;
        if (ActorConditions.Test(conditions, EffectKind.Paralyzed))
        {
            return false;
        }
        switch ((PowerUseCategory)(ushort)category)
        {
            case PowerUseCategory.Never:
                return false;
            case PowerUseCategory.RangedAttack:
                if (ActorConditions.Test(conditions, EffectKind.Blind))
                {
                    return false;
                }
                goto case PowerUseCategory.Attack;
            case PowerUseCategory.Attack:
            case PowerUseCategory.AttackToo:
                return !ActorConditions.Test(conditions, EffectKind.CantAttack) && !ActorConditions.Test(conditions, EffectKind.Afraid);
            case PowerUseCategory.Casting:
                return !ActorConditions.Test(conditions, EffectKind.NoSpellUse) && !ActorConditions.Test(conditions, EffectKind.Afraid) && !ActorConditions.Test(conditions, EffectKind.Feeblemind) && !ActorConditions.Test(conditions, EffectKind.Berserk);
            case PowerUseCategory.Power:
                if (power == -1 || (HasLongRange(power) && ActorConditions.Test(conditions, EffectKind.Blind)))
                {
                    return false;
                }
                if (World.Rules.IsMeleePower(power) && (ActorConditions.Test(conditions, EffectKind.CantAttack) || ActorConditions.Test(conditions, EffectKind.Afraid)))
                {
                    return false;
                }
                return power is not (0x49 or 0x74 or 0x86) || InListedRegion();
            case PowerUseCategory.Movement:
                return !ActorConditions.Test(conditions, EffectKind.Stuck) && !ActorConditions.Test(conditions, EffectKind.Paralyzed);
            default:
                return true;
        }
    }

    /// <summary>Whether a power reaches beyond 28 pixels at level 1.</summary>
    // orig: sub_846F1 exe 0x7C301: sub_8C6F3 (Targeting.RangeAtLevel) of the power at level 1 above 0x1C
    internal bool HasLongRange(short power) => World.Targeting.RangeAtLevel(power, 1) > 0x1C;

    /// <summary>Whether the current region context is one of 0..12, 15..27, 31..38, 42 and 43 (as a signed word).</summary>
    // orig: sub_84AC2 exe 0x7C6D2 (and its alias sub_84B1D exe 0x7C72D) over the region context 377E:0021 (name 24)
    internal bool InListedRegion()
    {
        var region = World.Registers.RegionContext;
        return region <= 0xC || (region >= 0xF && region <= 0x1B) || (region >= 0x1F && region <= 0x26) || region == 0x2A || region == 0x2B;
    }
}
