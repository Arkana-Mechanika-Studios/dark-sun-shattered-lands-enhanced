using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Combat;

/// <summary>
/// The combat modifier and ability tables and the stat accessors: speed class and initiative modifier from conditions, the ability
/// bonuses, skill levels, the weapon size modifiers and the party size.
/// </summary>
// orig: sub_8465C exe 0x7C26C and sub_847A1 exe 0x7C3B1 (matched, overlay 183), the ability accessors sub_68B7C exe 0x5EC1C, sub_6898D
// 0x5EA2D, sub_689A6 0x5EA46, sub_689BF 0x5EA5F, sub_689D8 0x5EA78, sub_689F1, sub_68A0A (matched, overlay 161), skill reads sub_6872F
// exe 0x5E7CF, sub_687BF 0x5E85F (matched), sub_675D4 exe 0x5D504 (mechanical asm), sub_68969 exe 0x5EA09, the weapon modifiers
// sub_68A91 exe 0x5EB31 and sub_68B09 exe 0x5EBA9 (mechanical asm); tests: CombatStatsTests
public static class CombatStats
{
    /// <summary>The speed classes sub_8465C gives: immobile, slowed, normal, hasted, and the fifth class.</summary>
    public const int Immobile = 0;
    public const int Slowed = 1;
    public const int Normal = 2;
    public const int Hasted = 4;
    public const int Fast = 5;

    // The ability bonus tables, 26 entries each, indexed by an ability score; the executable's data segment holds them at DS:1960,
    // 1986, 2012, 2038, 2064 and 2090 (the AD&D 2nd edition strength / dexterity / constitution / wisdom adjustments)
    private static readonly sbyte[] StrengthDamageTable = [0, -4, -2, -1, -1, -1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 4, 7, 8, 9, 10, 11, 12, 14];
    private static readonly sbyte[] StrengthHitTable = [0, -5, -3, -3, -2, -2, -1, -1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 3, 4, 4, 5, 6, 7];
    private static readonly sbyte[] DexterityReactionTable = [0, -6, -4, -3, -2, -1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 2, 2, 3, 3, 4, 4, 4, 5, 5];
    private static readonly sbyte[] DexterityDefenceTable = [0, 5, 5, 4, 3, 2, 1, 0, 0, 0, 0, 0, 0, 0, 0, -1, -2, -3, -4, -4, -4, -5, -5, -5, -6, -6];
    private static readonly sbyte[] ConstitutionTable = [0, -2, -1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4];
    private static readonly sbyte[] WisdomTable = [0, -6, -4, -3, -2, -1, -1, -1, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 4, 4, 4, 4, 4, 4, 4, 4];

    // The weapon class adjustments, indexed by the low four bits of an item template's class byte (0..3), read from the jump tables
    // that follow sub_68A91 (exe 0x5EBA1) and sub_68B09 (exe 0x5EC14)
    private static readonly int[] HitSizeAdjustment = [-3, -1, -2, -2];
    private static readonly int[] DamageSizeAdjustment = [-2, -1, -1, -1];


    /// <summary>The speed class: 0 immobile (byte 4 bit 4), 5 (byte 6 bit 8), 1 slowed (byte 5 bit 0x80), 4 hasted (byte 2 bit 0x40), else 2.</summary>
    // orig: sub_8465C exe 0x7C26C (matched): used to double, halve or zero movement and blows
    public static int SpeedClass(ReadOnlySpan<byte> conditions)
    {
        if (ActorConditions.Test(conditions, EffectKind.Paralyzed))
        {
            return Immobile;
        }
        if (ActorConditions.Test(conditions, EffectKind.Stuck))
        {
            return Fast;
        }
        if (ActorConditions.Test(conditions, EffectKind.Slowed))
        {
            return Slowed;
        }
        return ActorConditions.Test(conditions, EffectKind.Hasted) ? Hasted : Normal;
    }

    public static int SpeedClass(GameWorld world, int actor) => SpeedClass(world.ConditionsOf(actor).Bytes);

    /// <summary>The initiative modifier: -2 slowed (byte 1 bit 1), +2 hasted (byte 2 bit 0x40), -2 (byte 5 bit 0x80).</summary>
    // orig: sub_847A1 exe 0x7C3B1 (matched)
    public static int InitiativeModifier(ReadOnlySpan<byte> conditions)
    {
        var result = 0;
        if (ActorConditions.Test(conditions, EffectKind.Blind))
        {
            result -= 2;
        }
        if (ActorConditions.Test(conditions, EffectKind.Hasted))
        {
            result += 2;
        }
        if (ActorConditions.Test(conditions, EffectKind.Slowed))
        {
            result -= 2;
        }
        return result;
    }

    public static int InitiativeModifier(GameWorld world, int actor) => InitiativeModifier(world.ConditionsOf(actor).Bytes);

    /// <summary>The ability score of a handle's combat record (which 0..5: strength, dexterity, constitution, intelligence, wisdom, charisma), 9 when the handle is not a combatant.</summary>
    // orig: sub_68B7C exe 0x5EC1C (matched): the byte at combat +0x22 + which, 9 for a handle that is not below 0x270F or not of kind 2
    // C: the handle and the catalog index compare as unsigned words against 0x270F
    public static int AbilityScore(ObjectStore objects, int handle, int which)
    {
        if ((ushort)handle >= ObjectStore.NoObject)
        {
            return 9;
        }
        var (kind, index) = objects.Entry(handle);
        if (kind != ObjectKind.Combatant || (ushort)index >= ObjectStore.NoObject)
        {
            return 9;
        }
        return new CombatRecords(objects).Combatant(index)[CombatRecords.Abilities + which];
    }

    /// <summary>The strength damage bonus.</summary>
    // orig: sub_6898D exe 0x5EA2D (matched): table DS:1960 by the strength score
    public static int StrengthDamage(ObjectStore objects, int handle) => Table(StrengthDamageTable, AbilityScore(objects, handle, 0));

    /// <summary>The strength to-hit bonus.</summary>
    // orig: sub_689A6 exe 0x5EA46 (matched): table DS:1986
    public static int StrengthHit(ObjectStore objects, int handle) => Table(StrengthHitTable, AbilityScore(objects, handle, 0));

    /// <summary>The dexterity reaction (missile to-hit) bonus, also the initiative bonus.</summary>
    // orig: sub_689BF exe 0x5EA5F (matched): table DS:2012 by the dexterity score
    public static int DexterityReaction(ObjectStore objects, int handle) => Table(DexterityReactionTable, AbilityScore(objects, handle, 1));

    /// <summary>The dexterity defence adjustment (armour class).</summary>
    // orig: sub_689D8 exe 0x5EA78 (matched): table DS:2038
    public static int DexterityDefence(ObjectStore objects, int handle) => Table(DexterityDefenceTable, AbilityScore(objects, handle, 1));

    /// <summary>The constitution hit point adjustment.</summary>
    // orig: sub_689F1 exe 0x5EA91 (matched): table DS:2064 by the constitution score
    public static int Constitution(ObjectStore objects, int handle) => Table(ConstitutionTable, AbilityScore(objects, handle, 2));

    /// <summary>The wisdom adjustment.</summary>
    // orig: sub_68A0A exe 0x5EAAA (matched): table DS:2090 by the wisdom score (the call map says ability 4)
    public static int Wisdom(ObjectStore objects, int handle) => Table(WisdomTable, AbilityScore(objects, handle, 4));

    // DIVERGENCE: the original reads DS:table + score for any byte score (up to 255, into the following data); the rewrite holds the
    // 26 entries of each table and answers 0 past them (scores above 25 do not occur in a game)
    private static int Table(sbyte[] table, int score) => (uint)score < (uint)table.Length ? table[score] : 0;

    /// <summary>
    /// A combatant's level in a class or skill id: the level of the slot holding the id; a human (race 1) with several classes
    /// counts a later slot's level only when it exceeds the first slot's.
    /// </summary>
    // orig: sub_6872F exe 0x5E7CF (matched) with sub_2D38F exe 0x2278F for the record lookup (0 for a handle that has no character)
    public static int SkillLevel(ObjectStore objects, int handle, int skill)
    {
        if (ActorFootprint.Character(objects, handle) is not { } character)
        {
            return 0;
        }
        var record = new CombatRecords(objects).Character(character);
        var found = 0;
        var slot = 0;
        while (slot < 3)
        {
            if ((sbyte)record[CombatRecords.ClassIds + slot] == (short)skill)
            {
                found = (sbyte)record[CombatRecords.ClassLevels + slot];
                break;
            }
            slot++;
        }
        if (found == 0 || slot == 0 || record[CombatRecords.Race] != 1 || (sbyte)record[CombatRecords.ClassLevels] > found)
        {
            return found;
        }
        return 0;
    }

    /// <summary>The highest level of a combatant: a human's first level, otherwise the greatest level of the slots with a class.</summary>
    // orig: sub_687BF exe 0x5E85F (matched)
    public static int HighestLevel(ObjectStore objects, int handle)
    {
        if (ActorFootprint.Character(objects, handle) is not { } character)
        {
            return 0;
        }
        var record = new CombatRecords(objects).Character(character);
        if (record[CombatRecords.Race] == 1)
        {
            return (sbyte)record[CombatRecords.ClassLevels];
        }
        var best = 0;
        for (var slot = 0; slot < 3; slot++)
        {
            if (record[CombatRecords.ClassIds + slot] != 0)
            {
                best = Math.Max(best, (int)(sbyte)record[CombatRecords.ClassLevels + slot]);
            }
        }
        return best;
    }

    /// <summary>The level of a class id in the three class slots of a handle's character; 1 for id 12 when absent, else 0.</summary>
    // orig: sub_675D4 exe 0x5D504 (mechanical asm): reads the catalog index and the character through the combat record without a kind test
    public static int ClassLevel(ObjectStore objects, int handle, int classId)
    {
        var records = new CombatRecords(objects);
        var record = records.CharacterOf(handle);
        for (var slot = 0; slot < 3; slot++)
        {
            if (record[CombatRecords.ClassIds + slot] == (byte)classId)
            {
                return (sbyte)record[CombatRecords.ClassLevels + slot];
            }
        }
        return (byte)classId == 12 ? 1 : 0;
    }

    /// <summary>How many of the four party catalog slots are occupied.</summary>
    // orig: sub_68969 exe 0x5EA09 (matched)
    public static int PartySize(ObjectStore objects)
    {
        var count = 0;
        for (var handle = 0; handle < 4; handle++)
        {
            if (objects.Entry(handle).Kind != ObjectKind.None)
            {
                count++;
            }
        }
        return count;
    }

    /// <summary>The to-hit adjustment of an unenchanted weapon of low class: -3, -1, -2, -2 for the class 0..3, otherwise 0.</summary>
    // orig: sub_68A91 exe 0x5EB31 (mechanical asm; the jump table at exe 0x5EBA1): 0 for an item or template at or past 0x270F, a template
    // whose class byte is negative, or an item with an enchantment
    public static int HitSizeModifier(ObjectStore objects, int item, int type) => SizeModifier(objects, item, type, HitSizeAdjustment);

    /// <summary>The damage adjustment of an unenchanted weapon of low class: -2, -1, -1, -1.</summary>
    // orig: sub_68B09 exe 0x5EBA9 (mechanical asm; the jump table at exe 0x5EC14)
    public static int DamageSizeModifier(ObjectStore objects, int item, int type) => SizeModifier(objects, item, type, DamageSizeAdjustment);

    private static int SizeModifier(ObjectStore objects, int item, int type, int[] adjustments)
    {
        if ((ushort)item >= ObjectStore.NoObject || (ushort)type >= ObjectStore.NoObject)
        {
            return 0;
        }
        var records = new CombatRecords(objects);
        var template = records.Template(type);
        if ((template[CombatRecords.TypeClass] & 0x80) != 0 || records.Item(item)[CombatRecords.ItemEnchant] != 0)
        {
            return 0;
        }
        var kind = template[CombatRecords.TypeClass] & 0xF;
        return kind <= 3 ? adjustments[kind] : 0;
    }
}
