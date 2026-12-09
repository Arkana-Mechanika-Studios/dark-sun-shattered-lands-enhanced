using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

// The saving throw, its adjustments and the damage adjustment (part "pcore").
public sealed partial class PowerEngine
{
    // orig: the ten-word map at DS:1E75 read by sub_82DC8 exe 0x7A9D8: a save category to the offset of the character's save byte (+54 + n)
    internal static readonly short[] SaveCategoryMap = [1, 1, 1, 2, 3, 3, 4, 5, 5, 5];

    private const int SaveBytes = 54;

    /// <summary>The saving throw of a target against a descriptor; true when the target saves.</summary>
    // orig: sub_81E61 exe 0x79A71 (with the adjustment sub_8212C exe 0x79D3C): byte +31 bit 0 enables it, bits 5..7 the category (6 skips);
    // a target with condition byte 4 bit 4 or status 3 does not save; 1d20, 1 fails, 20 saves, the roll doubles for mask bits 0x86, adds the
    // adjustment and the signed modifier (bits 1..4) as bytes and compares unsigned with the character's save byte
    public bool Save(short target, short source, short descriptor, byte level) => Save(target, source, descriptor, level, saveAsked: false);

    // C: saveAsked is the negative-plane protection's own save (PassesTargetGate), made against descriptor 0x27's record
    private bool Save(short target, short source, short descriptor, byte level, bool saveAsked)
    {
        var record = Descriptor(descriptor);
        var flags = ScareSaveFlags(descriptor, record.SaveFlags, World.Fixed);
        flags = AskedSaveFlags(flags, saveAsked && World.Fixed);
        if ((flags & 1) == 0)
        {
            return false;
        }
        var mask = record.DamageMask;
        var targetConditions = World.ConditionsOf(target);
        var sourceConditions = World.ConditionsOf(source);
        var category = flags >> 5 & 7;
        if (category == 6)
        {
            return false;
        }
        var combat = Records.CombatantOf(target);
        if (ActorConditions.Test(targetConditions, EffectKind.Paralyzed) || combat[CombatRecords.Status] == (byte)CombatStatus.OutCold)
        {
            return false;
        }
        var map = SaveCategoryMap[category];
        var threshold = Records.CharacterOf(target)[SaveBytes + map];
        var roll = (byte)Dice.Roll(World.Random.Next, 1, 20);
        if (roll == 1)
        {
            return false;
        }
        if (roll == 20)
        {
            return true;
        }
        if ((mask & 0x86) != 0)
        {
            roll = (byte)(roll << 1);
        }
        var adjustment = SaveAdjustment(target, source, targetConditions, sourceConditions, (short)category, descriptor, level);
        return SavePasses(roll, adjustment, SignedModifier(flags), threshold, World.Fixed);
    }

    /// <summary>The save byte of Scare's record (descriptor 21) as the save reads it.</summary>
    // C: the first read of Save; SaveAdjustment's own rule for descriptor 21 (+100 from level 6, else -100) is reached only through it
    // BUG: Scare's record has the save bit clear, so no creature saves and the level-6 immunity of the adjustment never comes into play
    internal static byte ScareSaveFlags(short descriptor, byte flags, bool fixedMode) =>
        // FIX(scare-no-save): Scare's save is made (with the record's own category), so the adjustment's level rule decides it
        fixedMode && descriptor == 0x15 ? (byte)(flags | 1) : flags;

    /// <summary>The save byte for the save the negative-plane protection asks for (made against descriptor 0x27's record).</summary>
    // BUG: the protection's save is made against the record of descriptor 0x27, whose save bit is clear, so it always fails and the
    // protection never stops an undead's draining blow nor hurts the undead
    internal static byte AskedSaveFlags(byte flags, bool fixedAsked) =>
        // FIX(negative-plane-protection-no-save): the save the protection asks for is made (with the record's own category)
        fixedAsked ? (byte)(flags | 1) : flags;

    /// <summary>Whether a (doubled) roll with the adjustment and the modifier reaches the save byte.</summary>
    // C: the last step of Save, the original's byte arithmetic in the Classic mode
    internal static bool SavePasses(byte roll, short adjustment, int modifier, byte threshold, bool fixedMode)
    {
        // FIX(save-unsigned-compare): the sum is signed, so a "cannot save" adjustment of -100 fails the save
        if (fixedMode)
        {
            return roll + adjustment + modifier >= threshold;
        }
        // BUG: the sum is kept in a byte and compared unsigned, so a -100 adjustment wraps to a large number and the target always saves
        roll = (byte)(roll + (byte)adjustment);
        roll = (byte)(roll + modifier);
        return roll >= threshold;
    }

    // orig: shl ax, 11; sar ax, 12 of byte +31: bits 1..4 as a signed four-bit number
    private static int SignedModifier(byte flags) => unchecked((short)((flags & 0x1F) << 11)) >> 12;

    /// <summary>The save adjustment: condition, damage mask, class, ability and equipment modifiers; it counts effect 9 down in one case.</summary>
    // orig: sub_8212C exe 0x79D3C (matched C); the result is read as a byte by the save
    // C: the arithmetic is 16-bit; a descriptor 21 returns 100 for a target of level 6 or more, else -100 (the original's race test is a
    // disjunction of two unequal values, so it always holds)
    // orig: sub_834B0 exe 0x7B0C0 (mapped by the gap audit: this reproduces it)
    // orig: sub_834F0 exe 0x7B100 (mapped by the gap audit: this reproduces it)
    // orig: sub_83530 exe 0x7B140 (mapped by the gap audit: this reproduces it)
    // orig: sub_83557 exe 0x7B167 (mapped by the gap audit: this reproduces it)
    private short SaveAdjustment(short target, short source, ActorConditions targetBits, ActorConditions sourceBits, short category,
        short descriptor, byte level)
    {
        var records = Records;
        var objects = World.Objects;
        var rules = World.Rules;
        var combat = records.CombatantOf(target);
        var character = records.CharacterOf(target);
        var highest = CombatStats.HighestLevel(objects, target);
        var record = Descriptor(descriptor);
        int mask = record.DamageMask;
        var flags = FearFlags(record.Flags, record.Condition, World.Fixed);
        unchecked
        {
            ushort sum = 0;
            if ((targetBits[5] & 0x20) != 0)
            {
                sum--;
            }
            if (ActorConditions.Test(targetBits, EffectKind.SpiritArmor) && category != 1)
            {
                sum += 3;
            }
            if (ActorConditions.Test(targetBits, EffectKind.Barkskin))
            {
                sum++;
            }
            if (ActorConditions.Test(targetBits, EffectKind.Blessed))
            {
                sum++;
            }
            if (rules.IsAlignment369(source) && (targetBits[4] & 0x40) != 0)
            {
                sum += 2;
            }
            if ((mask & 0x80) != 0 && (targetBits[5] & 2) != 0)
            {
                sum += 4;
            }
            if ((mask & 4) != 0 && (targetBits[4] & 0x10) != 0)
            {
                sum += 3;
            }
            if ((mask & 2) != 0 && (targetBits[5] & 1) != 0)
            {
                sum += 3;
            }
            if (World.Effects?.Table is { } table)
            {
                var index = table.FindKind(target, (byte)EffectKind.Prayer);
                if (index < table.Count && table.Owner(index) == target)
                {
                    var linked = table.Source(index);
                    sum += (ushort)(combat[CombatRecords.Allegiance] == records.CombatantOf(linked)[CombatRecords.Allegiance] ? 1 : -1);
                }
            }
            if (rules.CannotSeeTarget(target, source, targetBits.Bytes, sourceBits.Bytes) && World.Targeting.ReachOf(descriptor, 1) <= 8)
            {
                sum += 4;
            }
            if ((flags & 0x100) != 0 && (targetBits[1] & 2) != 0)
            {
                sum += 4;
                World.CombatEffects.RemoveEffect(target, 9);
            }
            if ((mask & 0x82) != 0 && StatMaxLow(target) > 0)
            {
                sum += 2;
            }
            if (CombatStats.SkillLevel(objects, target, 0x0C) > 0 && (flags & 6) != 0)
            {
                sum += 2;
            }
            if ((flags & 0x40) != 0)
            {
                sum -= (ushort)CombatStats.DexterityDefence(objects, target);
            }
            if ((flags & 0x1E) != 0)
            {
                sum += (ushort)CombatStats.Wisdom(objects, target);
            }
            if (category == 1)
            {
                if (character[CombatRecords.Race] is 2 or 6)
                {
                    sum += (ushort)(((short)(sbyte)combat[36] << 1) / 7);
                }
                sum += (ushort)CombatStats.Constitution(objects, target);
            }
            if (descriptor == 0x38 && StatMaxHigh(target) <= 0)
            {
                sum -= 100;
            }
            if (descriptor == 0x3C)
            {
                sum += (ushort)(highest - level);
            }
            if (descriptor == 0x39 && highest <= 6)
            {
                sum -= 100;
            }
            if (descriptor == 0x15)
            {
                if (highest >= 6)
                {
                    return 100;
                }
                if (ScareDeniesSave(StatMaxAll(target), character[CombatRecords.Race], World.Fixed))
                {
                    return -100;
                }
            }
            return (short)sum;
        }
    }

    /// <summary>The flags word of a power as the save adjustment reads it: bit 0x100 marks a fear power, which Cloak of Bravery (effect 9) helps against.</summary>
    // BUG: no power's record carries the fear bit 0x100, so Cloak of Bravery's +4 never applies and its effect is never used up
    internal static ushort FearFlags(ushort flags, sbyte condition, bool fixedMode) =>
        // FIX(cloak-of-bravery-dead): a power that makes its target afraid (condition 0x11) counts as a fear power
        fixedMode && condition == (sbyte)EffectKind.Afraid ? (ushort)(flags | 0x100) : flags;

    /// <summary>Whether Scare (descriptor 21) leaves a target below level 6 with no save at all (-100).</summary>
    // orig: sub_8440D <= 0 || race != 3 || race != 4
    // BUG: the race test is two unequal comparisons joined by "or", so it always holds and no elf or half-elf of the classes the test names keeps a save
    internal static bool ScareDeniesSave(int classLevel, byte race, bool fixedMode) =>
        // FIX(scare-no-save): an elf (3) or a half-elf (4) of those classes keeps the ordinary save
        fixedMode ? classLevel <= 0 || (race != 3 && race != 4) : classLevel <= 0 || race != 3 || race != 4;

    private int ClassMax(short actor, int first, int second, int third, int fourth)
    {
        var objects = World.Objects;
        var low = Math.Max((int)(sbyte)CombatStats.ClassLevel(objects, actor, first), (int)(sbyte)CombatStats.ClassLevel(objects, actor, second));
        var high = Math.Max((int)(sbyte)CombatStats.ClassLevel(objects, actor, third), (int)(sbyte)CombatStats.ClassLevel(objects, actor, fourth));
        return Math.Max(low, high);
    }

    // orig: sub_84249 exe 0x7BE59: the highest level of the classes 1..4
    internal int StatMaxFirst(short actor) => ClassMax(actor, 1, 2, 3, 4);

    // orig: sub_8432B exe 0x7BF3B: the highest level of the classes 5..8
    internal int StatMaxLow(short actor) => ClassMax(actor, 5, 6, 7, 8);

    // orig: sub_8440D exe 0x7C01D: the greater of sub_84249 and sub_8432B
    internal int StatMaxAll(short actor) => Math.Max(StatMaxFirst(actor), StatMaxLow(actor));

    // orig: sub_84437 exe 0x7C047: the highest level of the classes 13..16
    internal int StatMaxTop(short actor) => ClassMax(actor, 13, 14, 15, 16);

    // orig: sub_84519 exe 0x7C129: the greater of (sub_84437, class 9) and (class 10, 0)
    internal int StatMaxHigh(short actor)
    {
        var objects = World.Objects;
        var left = Math.Max(StatMaxTop(actor), (int)(sbyte)CombatStats.ClassLevel(objects, actor, 9));
        var right = Math.Max((int)(sbyte)CombatStats.ClassLevel(objects, actor, 10), 0);
        return Math.Max(left, right);
    }

    /// <summary>The signed damage adjustment: the new damage word.</summary>
    // orig: sub_81FE9 exe 0x79BF9 (matched C): the auxiliary replaces the damage for a target with condition byte 4 bit 4 or status 3; descriptor
    // 75 doubles it against race 9; mask bits 0x38 with condition byte 0 bit 0x10 take 2 off; a positive damage of a source with effect 0x49
    // gains 1 (or loses 1) by the allegiance of the effect's source; descriptor 140 adds the target's armour class; an unsaved mask 0x0800 is
    // the target's hit points + 10; a negative result is 0
    public ushort AdjustDamage(ushort damage, ushort auxiliary, short target, short source, ActorConditions targetConditions, ushort mask,
        short descriptor, short saved)
    {
        var records = Records;
        var combat = records.CombatantOf(target);
        var character = records.CharacterOf(target);
        unchecked
        {
            var value = (short)damage;
            if (ActorConditions.Test(targetConditions, EffectKind.Paralyzed) || combat[CombatRecords.Status] == (byte)CombatStatus.OutCold)
            {
                value = (short)auxiliary;
            }
            if (descriptor == 0x4B && character[CombatRecords.Race] == 9)
            {
                value = (short)(value * 2);
            }
            if ((mask & 0x38) != 0 && (targetConditions[0] & 0x10) != 0)
            {
                value -= 2;
            }
            if (value > 0 && World.Effects?.Table is { } table)
            {
                var index = table.FindKind(source, (byte)EffectKind.Prayer);
                if (index < table.Count && table.Owner(index) == source)
                {
                    var linked = table.Source(index);
                    if (records.CombatantOf(source)[CombatRecords.Allegiance] == records.CombatantOf(linked)[CombatRecords.Allegiance])
                    {
                        value++;
                    }
                    else
                    {
                        value--;
                    }
                }
            }
            if (descriptor == 0x8C)
            {
                value += (short)World.Rules.ArmorClass(target, target, true);
            }
            if (saved == 0 && (mask & 0x800) != 0)
            {
                value = CombatRecords.Word(combat, CombatRecords.HitPoints);
                value += 10;
            }
            if (value < 0)
            {
                value = 0;
            }
            return (ushort)value;
        }
    }
}
