using DarkSun.Core.Objects;
using DarkSun.Core.World;

namespace DarkSun.Core.World.Combat;

/// <summary>
/// The rules an attack consults: the target's armour class and the conditions that change it, the attacker's to-hit modifier, the
/// weapon dice of a hand slot, the skill-adjusted damage, the backstab multiplier, the defence adjustment of a special attack, and the
/// small tests on a creature's race and traits.
/// </summary>
// orig: sub_633F3 exe 0x58DD3, sub_84947 exe 0x7C557, sub_847D9 exe 0x7C3E9 (matched), sub_83A5C exe 0x7B66C (matched), sub_84601 exe 0x7C211
// (matched), sub_63BE4 exe 0x595C4 (matched), sub_63C0C exe 0x595EC (matched), sub_846A1 exe 0x7C2B1 (matched), sub_8413B exe 0x7BD4B,
// sub_83355 exe 0x7AF65, sub_8470E exe 0x7C31E, sub_84210 exe 0x7BE20, sub_84C50 exe 0x7CBB0 (matched), sub_7BE66 exe 0x73176 (matched),
// sub_8080E exe 0x7836E (matched); tests: AttackTests
public sealed class CombatRules(GameWorld world)
{
    // The creature trait masks of the special-defence word (the table at exe 0x43850, one dword per word), UNCERTAIN in length: the
    // first 40 entries are before other data
    private static readonly uint[] TraitMasks =
    [
        0x0, 0x200A0, 0x0, 0x1400400, 0x1, 0x10002080, 0x1, 0x800, 0x400, 0x10100001, 0x10080020, 0x24000, 0x20010001, 0x628, 0x40000,
        0x624, 0x10220000, 0x12000400, 0x3C000400, 0x0, 0x80000, 0x90000000, 0x10001010, 0x4A0, 0xA0, 0x10000802, 0x8002, 0x10000201,
        0x38000400, 0x10000000, 0x40, 0x80, 0x802, 0x402, 0x19020820, 0x802, 0x402, 0xA01, 0x601, 0x800020,
    ];

    private CombatRecords Records => world.CombatRecords;

    /// <summary>The effects' conditions as ten bytes.</summary>
    private ReadOnlySpan<byte> Conditions(int handle) => world.ConditionsOf(handle).Bytes;

    /// <summary>
    /// The armour class a target defends with, lower being better: 10 for what is neither an item nor a combatant (5 for an item,
    /// -99 for other kinds), a combatant's base armour class from its character, worn armour (item entries held in the armour slot, whose
    /// template has the armour flag, less their enchantment and armour value, shields only when the attack is not a flank) and the
    /// conditions' adjustment.
    /// </summary>
    // orig: sub_633F3 exe 0x58DD3 (mechanical asm)
    // C: the result is the base value plus the second sum; body armour, helmets and slot 9 change the base, other slots the second sum
    public int ArmorClass(int target, int attacker, bool flank)
    {
        var objects = world.Objects;
        var armor = 10;
        var extra = 0;
        var (kind, index) = objects.Entry(target);
        AttackList? list = null;
        var count = 0;
        switch (kind)
        {
            case ObjectKind.Item:
                return 5;
            case ObjectKind.Combatant:
                list = new AttackList();
                count = list.Collect(world, target);
                armor = (sbyte)Records.Character(Records.CharacterOfCombatant(index))[CombatRecords.BaseArmorClass];
                break;
            default:
                return -99;
        }
        for (var entry = 0; entry < count; entry++)
        {
            if (list.Kind(entry) != (int)ObjectKind.Item || list.SlotProperty(entry) != AttackList.ArmorProperty)
            {
                continue;
            }
            var item = Records.Item(list.Index(entry));
            var type = CombatRecords.Word(item, CombatRecords.ItemType);
            if ((ushort)type >= ObjectStore.NoObject)
            {
                continue;
            }
            var template = Records.Template(type);
            if ((template[CombatRecords.TypeFlags2] & 0x80) == 0)
            {
                continue;
            }
            if ((CombatRecords.Word(template, CombatRecords.TypeFlags) & 4) != 0 && flank)
            {
                continue;
            }
            var slot = (sbyte)item[CombatRecords.ItemSlot];
            var value = -(sbyte)item[CombatRecords.ItemEnchant] - (sbyte)template[CombatRecords.TypeArmor];
            if (slot is 0 or 6 or 9)
            {
                armor += value;
            }
            else
            {
                extra += value;
            }
        }
        if ((CombatRecords.Word(Records.Character(Records.CharacterOfCombatant(index)), CombatRecords.ClassFlags) & 0x40) != 0)
        {
            extra -= CombatStats.SkillLevel(objects, target, 0x0A) / 5;
        }
        extra += ConditionDefence(target, attacker, flank, ref armor);
        return armor + extra;
    }

    /// <summary>
    /// What the target's and the attacker's conditions do to the defence: the dexterity adjustment (not when flanked), caps on the armour
    /// class from held, entangled or protected conditions, and bonuses or penalties for sleep, paralysis, size and the like. The armour
    /// class may be lowered through <paramref name="armor"/>.
    /// </summary>
    // orig: sub_84947 exe 0x7C557 (mechanical asm); the near helpers sub_83355, sub_8470E and sub_8413B are below
    // UNCERTAIN: in the original two locals read when the condition byte 7 bit 0x10 is clear are stale stack words; here that cap is only
    // compared when the bit is set
    public int ConditionDefence(int target, int attacker, bool flank, ref int armor)
    {
        var targetBits = Conditions(target);
        var attackerBits = Conditions(attacker);
        var adjust = 0;
        var cap = 0;
        var capAdjust = 0;
        var capSet = false;
        if (!flank)
        {
            adjust += CombatStats.DexterityDefence(world.Objects, target);
        }
        if (ActorConditions.Test(targetBits, EffectKind.MagicalVestments))
        {
            var strength = world.CombatEffects.EffectStrength(target, (int)EffectKind.MagicalVestments);
            cap = 5 - (strength > 5 ? (strength - 5) / 3 : 0);
            capAdjust = adjust;
            capSet = true;
        }
        if (ActorConditions.Test(targetBits, EffectKind.SpiritArmor))
        {
            if (armor > 4)
            {
                armor = 4;
            }
        }
        else if (ActorConditions.Test(targetBits, EffectKind.ImprovedAC) && armor > 6)
        {
            armor = 6;
        }
        if (ActorConditions.Test(targetBits, EffectKind.Barkskin))
        {
            var limit = 6 - world.CombatEffects.EffectStrength(target, (int)EffectKind.Barkskin) / 4;
            if (armor > limit)
            {
                armor = limit;
            }
        }
        if (!flank && (targetBits[5] & 0x40) != 0 && armor > 4)
        {
            armor = 4;
        }
        if (capSet && armor + adjust > cap + capAdjust)
        {
            armor = cap;
            adjust = capAdjust;
        }
        if (ActorConditions.Test(targetBits, EffectKind.FleshArmor))
        {
            var limit = 10 - world.CombatEffects.EffectStrength(target, (int)EffectKind.FleshArmor);
            if (armor > limit)
            {
                armor = limit;
            }
        }
        if (ActorConditions.Test(targetBits, EffectKind.Displacement))
        {
            adjust -= 2;
        }
        if ((targetBits[6] & 0x10) != 0 && IsRace(attacker, 14))
        {
            adjust -= 7;
        }
        if (ActorConditions.Test(targetBits, EffectKind.Blind))
        {
            adjust += 4;
        }
        if (ActorConditions.Test(targetBits, EffectKind.Slowed))
        {
            adjust += 4;
        }
        if (IsAlignment369(attacker) && (targetBits[4] & 0x40) != 0)
        {
            adjust -= 2;
        }
        if (CannotSeeTarget(target, attacker, targetBits, attackerBits))
        {
            adjust -= 4;
        }
        if (ActorConditions.Test(targetBits, EffectKind.Biofeedback))
        {
            adjust--;
        }
        return adjust;
    }

    /// <summary>
    /// Whether the attacker cannot see its target, which makes the target 4 points harder to hit (AD&amp;D's -4 for an unseen foe): the attacker is blind (effect kind 8,
    /// <see cref="EffectKind.Blind"/>); or, unless the target has trait 0x1B or the attacker's condition byte 1 bit
    /// 0x80 (seeing the invisible), the target is invisible (kind 23, <see cref="EffectKind.Invisible"/>), or the attacker is of race 9 and the target has condition byte 3 bit 1.
    /// </summary>
    // orig: sub_8413B exe 0x7BD4B (matched): a4 is the target's condition bytes, a8 the attacker's. The port called it Helpless ("at its mercy, a sleeping or
    // held target") until 2026-11-21: its callers make the target 4 harder to hit (ConditionDefence) and give it 4 on its save against a power of reach 8 or
    // less (PowerEngine.Saves), which fits an unseen target and is the opposite of a helpless one
    public bool CannotSeeTarget(int target, int attacker, ReadOnlySpan<byte> targetBits, ReadOnlySpan<byte> attackerBits)
    {
        if (ActorConditions.Test(attackerBits, EffectKind.Blind))
        {
            return true;
        }
        if (!(Trait(target, 0x1B) || (attackerBits[1] & 0x80) != 0))
        {
            if (IsRace(attacker, 9) && (targetBits[3] & 1) != 0)
            {
                return true;
            }
            if (ActorConditions.Test(targetBits, EffectKind.Invisible))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Whether a handle's character is of a race (the byte at +24), read through the combat record without a kind test.</summary>
    // orig: sub_83355 exe 0x7AF65 (race 14) and sub_84210 exe 0x7BE20 (race 9), matched
    public bool IsRace(int handle, int race) => Records.CharacterOf(handle)[CombatRecords.Race] == race;

    /// <summary>The attacker's alignment byte (+26 of the character) is 3, 6 or 9.</summary>
    // orig: sub_8470E exe 0x7C31E (matched)
    public bool IsAlignment369(int handle)
    {
        var alignment = Records.CharacterOf(handle)[26];
        return alignment is 3 or 6 or 9;
    }

    /// <summary>Whether bit <paramref name="bit"/> of the creature's trait mask is set: the mask is looked up by the combat record's word at +22.</summary>
    // orig: sub_84C50 exe 0x7CBB0 (matched), over the table at exe 0x43850; 0 for a handle that is not a combatant of a character
    // DIVERGENCE: the table is 40 entries here; a word past it answers no trait
    public bool Trait(int handle, int bit)
    {
        if ((uint)bit >= 0x20 || ActorFootprint.Character(world.Objects, handle) is null)
        {
            return false;
        }
        var word = (ushort)CombatRecords.Word(Records.CombatantOf(handle), 22);
        return word < TraitMasks.Length && (TraitMasks[word] & (1u << bit)) != 0;
    }

    /// <summary>
    /// The to-hit modifier an attack gets, added to the roll: bonuses from the attacker's conditions and the target's, charm (+1 against a
    /// charmer of the same allegiance as the source), the attacker's strength bonus in melee or dexterity reaction at range.
    /// </summary>
    // orig: sub_847D9 exe 0x7C3E9 (matched): a0 is the target, a2 the attacker (the call map names them the other way round)
    // BUG: the race-6 range clause reads its weapon from the entry before the attack list: for a halfling attacker beyond 0x1C with a list, sub_6362A(-1)
    // answers -1, so the item index is the word at list - 6, the item's word +10 indexes the template rows (DS:1669) and a nonzero word 0 there gives +1
    // C: the click attack sub_28BF2 passes its stack list bp-0x320, whose list - 6 is the segment word it pushed for that far pointer (the stack segment,
    // 0x4B7A on the recording machine): an index far past the 400 item records, into memory after the pool. The native creation stage
    // (oracle/contracts/sweeps/creations/creation-halfling-cleric-c1, cr16_reads halfling_range_rule, with a halfling member) found that read
    // giving no +1 at every event, so the clause adds nothing here; the free attacks (the shared list 3972:0010) attack at distance 1 and never reach it.
    // The AI's list (sub_61E8D) is not recorded
    public int ToHitModifier(int target, int attacker, int distance)
    {
        var targetBits = Conditions(target);
        var attackerBits = Conditions(attacker);
        var result = 0;
        if (ActorConditions.Test(attackerBits, EffectKind.Blessed))
        {
            result++;
        }
        if (ActorConditions.Test(attackerBits, EffectKind.Cursed))
        {
            result--;
        }
        if (ActorConditions.Test(attackerBits, EffectKind.Slowed))
        {
            result -= 4;
        }
        if ((attackerBits[6] & 2) != 0)
        {
            result++;
        }
        if ((targetBits[6] & 0x80) != 0)
        {
            result -= 2;
        }
        if (world.Effects?.Table is { } table)
        {
            var index = table.FindKind((short)attacker, (byte)EffectKind.Prayer);
            if (table.Owner(index) == attacker && index < table.Count)
            {
                var source = Records.Combatant(world.Objects.Entry(table.Source(index)).Index);
                var own = Records.Combatant(world.Objects.Entry(attacker).Index);
                result += (sbyte)own[CombatRecords.Allegiance] == (sbyte)source[CombatRecords.Allegiance] ? 1 : -1;
            }
        }
        result += distance <= 1 ? CombatStats.StrengthHit(world.Objects, attacker) : CombatStats.DexterityReaction(world.Objects, attacker);
        return result;
    }

    /// <summary>The defence adjustment of a special attack (distance above 1) against a defender: 0 for a character with class flag 0x200 or at melee, else minus its reaction bonus, at most 0.</summary>
    // orig: sub_63C0C exe 0x595EC (matched): the first argument is how many weapons fitted the attack (a1 above 1 means several)
    // C: the character is the target of the call's second argument read through the combat record
    public int DefenceAdjustment(int count, int handle)
    {
        var index = world.Objects.Entry(handle).Index;
        var character = Records.Character(Records.CharacterOfCombatant(index));
        if ((CombatRecords.Word(character, CombatRecords.ClassFlags) & 0x200) != 0 || count <= 1)
        {
            return 0;
        }
        var adjustment = -CombatStats.DexterityReaction(world.Objects, handle);
        return adjustment < 0 ? 0 : adjustment;
    }

    /// <summary>The multiplier of a backstab: (the thief skill 0x11 - 1) / 4 + 2, at most 5.</summary>
    // orig: sub_63BE4 exe 0x595C4 (matched)
    public int BackstabMultiplier(int attacker)
    {
        var multiplier = (CombatStats.SkillLevel(world.Objects, attacker, 0x11) - 1) / 4 + 2;
        return multiplier >= 5 ? 5 : multiplier;
    }

    /// <summary>The dice of a hand slot: the character's attack count, dice, sides and bonus; a held-in-place condition forces 2d4, a second one at least 1d10.</summary>
    // orig: sub_83A5C exe 0x7B66C (matched): nothing is written for a handle that is not a combatant
    public (int Count, int Dice, int Sides, int Bonus) WeaponDice(int actor, int slot)
    {
        if (world.Objects.Entry(actor).Kind != ObjectKind.Combatant)
        {
            return default;
        }
        var character = Records.CharacterOf(actor);
        int count = (sbyte)character[CombatRecords.AttackCounts + slot];
        int dice = (sbyte)character[CombatRecords.AttackDice + slot];
        int sides = (sbyte)character[CombatRecords.AttackSides + slot];
        int bonus = (sbyte)character[CombatRecords.AttackBonuses + slot];
        if (slot != 0)
        {
            return (count, dice, sides, bonus);
        }
        var bits = Conditions(actor);
        if (ActorConditions.Test(bits, EffectKind.BodyWeaponry))
        {
            return (count, 2, 4, bonus);
        }
        if (ActorConditions.Test(bits, EffectKind.AnimalAffinity))
        {
            dice = Math.Max(dice, 1);
            sides = Math.Max(sides, 10);
        }
        return (count, dice, sides, bonus);
    }

    /// <summary>A melee damage roll's skill adjustment: the strength damage bonus added, then scaled by (100 + 10 times the strength of effect 16) per cent when the condition holds.</summary>
    // orig: sub_84601 exe 0x7C211 (matched)
    // C: the scale's numerator is a 16-bit product widened to long; the result truncates to an int
    public int SkillDamage(int actor, int damage)
    {
        var bits = Conditions(actor);
        damage += CombatStats.StrengthDamage(world.Objects, actor);
        if (ActorConditions.Test(bits, EffectKind.Enlarged))
        {
            damage = (short)((((long)(short)(world.CombatEffects.EffectStrength(actor, (int)EffectKind.Enlarged) * 10) + 100L) * damage) / 100L);
        }
        return damage;
    }

    /// <summary>Whether a power (-1: a weapon) is of a melee kind: the kind byte of the power table is 0 or 2.</summary>
    // orig: sub_846A1 exe 0x7C2B1 (matched): -1 reads as kind 4 in the original's table, so a weapon is not "melee" here
    public bool IsMeleePower(int power) => power != -1 && world.CombatEffects.PowerKind(power) is 0 or 2;

    /// <summary>An attacker that strikes loses its invisibility: effect 0x17 (counted down) goes when the power is a weapon or a melee kind.</summary>
    // orig: sub_8080E exe 0x7836E (matched): sub_7F1C9 (has the effect), sub_846A1, sub_7EF53
    public void BreakInvisibility(int actor, int power)
    {
        if (HasEffect(actor, (byte)EffectKind.Invisible) && (power == -1 || IsMeleePower(power)))
        {
            world.CombatEffects.RemoveEffect(actor, (byte)EffectKind.Invisible);
        }
    }

    /// <summary>Whether an actor holds an effect of a kind.</summary>
    // orig: sub_7F1C9 exe 0x76A79 (matched)
    public bool HasEffect(int actor, int kind) => world.Effects?.Table is { } table && table.FindKind((short)actor, (byte)kind) != table.Count;

    /// <summary>Resets an item's charge from its template: a template with flag 2 gets its cooldown byte refilled, any other its count.</summary>
    // orig: sub_7BE66 exe 0x73176 (matched)
    public void ResetCharge(int item)
    {
        var record = Records.Item(item);
        var type = CombatRecords.Word(record, CombatRecords.ItemType);
        if (!((ushort)type >= ObjectStore.NoObject || (Records.Template(type)[CombatRecords.TypeFlags2] & 2) == 0))
        {
            record[CombatRecords.ItemCooldown] = record[CombatRecords.ItemSpecial];
            return;
        }
        CombatRecords.SetWord(record, CombatRecords.ItemCount, record[CombatRecords.ItemSpecial]);
    }
}
