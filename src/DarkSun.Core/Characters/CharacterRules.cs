using System.Buffers.Binary;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Characters;

/// <summary>
/// The character rules of the party records (the character pool, 71 bytes a record, and the combat pool, 58 bytes): the class-group levels, the
/// hit points a level adds, the hit dice, the to-hit base, the saving throws and the legal classes. The rules creation recomputes a record with
/// after every class or score change (and a level gain would).
/// </summary>
// orig: overlay 197 sub_8EC33 exe 0x876C3 (mechanical asm), sub_8E905 0x87395, sub_8EA20 0x874B0, sub_8EAA5 0x87535, sub_8EAEC 0x8757C, sub_8EB4F 0x875DF,
// sub_8EBD6 0x87666, sub_8ED2E 0x877BE, sub_8ED5B 0x877EB (mechanical asm), sub_8E7C0 0x87250 (matched C); overlay 161 sub_68680 exe 0x5E720 (matched C);
// tests: FrontCreateTests
public sealed class CharacterRules(GameWorld world, CreationTables tables)
{
    /// <summary>The character record size.</summary>
    public const int CharacterSize = 71;

    /// <summary>The combat record size.</summary>
    public const int CombatSize = 58;

    // character record fields
    private const int BaseHitPoints = 8;
    private const int MaximumHitPoints = 10;
    private const int LegalClasses = 18;
    private const int Constitution = 29;
    private const int HighestLevels = 63;
    private const int Saves = 55;

    // combat record fields: the ability scores the hit point and psionic bonuses read, and the psionic points
    private const int ConstitutionScore = 36;
    private const int IntelligenceScore = 37;
    private const int WisdomScore = 38;
    private const int MaximumPoints = 12;
    private const int CurrentPoints = 2;

    // the class-group row (40B1:group * 4): the hit die, the last level it rolls, the fixed hit points above it
    private const int GroupRow = 4;

    /// <summary>The character record of a party slot.</summary>
    public Span<byte> Character(int slot) =>
        (world.Objects.Pool(ObjectKind.Character) ?? throw Missing("Character")).AsSpan(slot * CharacterSize, CharacterSize);

    /// <summary>The combat record of a party slot.</summary>
    public Span<byte> Combat(int slot) =>
        (world.Objects.Pool(ObjectKind.Combatant) ?? throw Missing("Combatant")).AsSpan(slot * CombatSize, CombatSize);

    private static Scripting.ScriptUnsupportedException Missing(string pool) => new($"The {pool} pool is not loaded.");

    /// <summary>
    /// Fills eight bytes with, per class group, the highest level and the level counted (capped by the group's limit), and returns the largest counted
    /// level. A second class of a human counts only when the first class is the higher level, unless asked to count it anyway.
    /// </summary>
    // orig: sub_8EC33 exe 0x876C3 (character, out, flag)
    public int ClassGroupLevels(int slot, Span<sbyte> output, bool countAll)
    {
        output.Clear();
        var record = Character(slot);
        var best = 0;
        for (var classSlot = 0; classSlot < 3; classSlot++)
        {
            var classId = (sbyte)record[CombatRecords.ClassIds + classSlot];
            if (classId == 0)
            {
                continue;
            }
            if (record[CombatRecords.Race] == (byte)Race.Human && classSlot != 0 && !countAll && !((sbyte)record[CombatRecords.ClassLevels] > (sbyte)record[CombatRecords.ClassLevels + classSlot]))
            {
                continue;
            }
            var group = tables.SByte(CreationTables.Groups, 0x10 + classId);
            var level = (sbyte)record[CombatRecords.ClassLevels + classSlot];
            if (level > output[group * 2])
            {
                output[group * 2] = level;
                output[group * 2 + 1] = level;
                if (level > tables.SByte(CreationTables.Groups, group * GroupRow + 1))
                {
                    output[group * 2 + 1] = tables.SByte(CreationTables.Groups, group * GroupRow + 1);
                }
                if (output[group * 2 + 1] > best)
                {
                    best = output[group * 2 + 1];
                }
            }
        }
        return best;
    }

    /// <summary>The sum of three signed bytes.</summary>
    // orig: sub_8E905 exe 0x87395
    public static int Sum3(ReadOnlySpan<byte> bytes) => (sbyte)bytes[0] + (sbyte)bytes[1] + (sbyte)bytes[2];

    /// <summary>The number of classes the hit points are shared by (1 for a human).</summary>
    // orig: sub_8EAA5 exe 0x87535
    public int ClassCount(int slot) => ClassCount(Character(slot));

    /// <summary>The number of classes of a character record (1 for a human, else those it has, at least one).</summary>
    // orig: sub_8EAA5 exe 0x87535 (far 4312:002F)
    public static int ClassCount(ReadOnlySpan<byte> record)
    {
        if (record[CombatRecords.Race] == (byte)Race.Human)
        {
            return 1;
        }
        var classCount = 0;
        for (var i = 0; i < 3; i++)
        {
            if (record[CombatRecords.ClassIds + i] != 0)
            {
                classCount++;
            }
        }
        return classCount == 0 ? 1 : classCount;
    }

    /// <summary>The constitution bonus to hit points: per level of the second group and above the cap.</summary>
    // orig: sub_8EAEC exe 0x8757C
    public int ConstitutionBonus(int slot)
    {
        Span<sbyte> groups = stackalloc sbyte[8];
        var count = ClassGroupLevels(slot, groups, true);
        count -= groups[3];
        int bonus = tables.SByte(CreationTables.Groups, 0x52 + (sbyte)Combat(slot)[ConstitutionScore]);
        var uncapped = bonus * groups[3];
        if (bonus > 2)
        {
            bonus = 2;
        }
        return (short)(uncapped + count * bonus);
    }

    /// <summary>The hit points the record has at its levels: the rolled total spread over the levels and the classes, plus the constitution bonus, at least the level sum.</summary>
    // orig: sub_8EA20 exe 0x874B0
    public short HitPointsAtLevels(int slot)
    {
        var record = Character(slot);
        var levels = Sum3(record.Slice(CombatRecords.ClassLevels, 3));
        var highest = Sum3(record.Slice(HighestLevels, 3));
        var earned = BinaryPrimitives.ReadInt16LittleEndian(record[MaximumHitPoints..]);
        var value = (short)((short)(earned * levels) / highest / ClassCount(slot));
        value = (short)(value + ConstitutionBonus(slot));
        return value < highest ? (short)highest : value;
    }

    /// <summary>The hit points gained at one level of one class: rolled, or the fixed amount above the group's last rolled level.</summary>
    // orig: sub_8E7C0 exe 0x87250 (matched): slot, class (the party record's gameplay class), level
    public void RollLevelHitPoints(int slot, int classId, int level)
    {
        var record = Character(slot);
        if (record[CombatRecords.Race] == (byte)Race.Human && ((sbyte)record[CombatRecords.ClassLevels + 1] >= level || (sbyte)record[CombatRecords.ClassLevels + 2] >= level))
        {
            return;
        }
        int group = tables.SByte(CreationTables.Groups, 0x10 + classId);
        if (Sum3(record.Slice(HighestLevels, 3)) <= Sum3(record.Slice(CombatRecords.ClassLevels, 3)))
        {
            int gained;
            if (tables.SByte(CreationTables.Groups, group * GroupRow + 1) < level)
            {
                gained = tables.SByte(CreationTables.Groups, group * GroupRow + 2);
            }
            else
            {
                gained = world.CombatState.Roll(1, tables.SByte(CreationTables.Groups, group * GroupRow));
                var floor = tables.SByte(CreationTables.Groups, 0x38 + (sbyte)record[Constitution]);
                if (floor > gained)
                {
                    gained = floor;
                }
                if (record[CombatRecords.Race] == (byte)Race.HalfGiant)
                {
                    gained *= 2;
                }
            }
            var earned = BinaryPrimitives.ReadInt16LittleEndian(record[MaximumHitPoints..]);
            BinaryPrimitives.WriteInt16LittleEndian(record[MaximumHitPoints..], (short)(earned + gained));
        }
        var before = BinaryPrimitives.ReadInt16LittleEndian(record[BaseHitPoints..]);
        var after = HitPointsAtLevels(slot);
        BinaryPrimitives.WriteInt16LittleEndian(record[BaseHitPoints..], after);
        if (after > before)
        {
            var combat = Combat(slot);
            BinaryPrimitives.WriteInt16LittleEndian(combat, (short)(BinaryPrimitives.ReadInt16LittleEndian(combat) + after - before));
        }
    }

    /// <summary>
    /// The character's melee attack rate, in blows per two rounds (<see cref="CombatRecords.Blows"/>, +42): 2 plus one for each step of the warrior group's level
    /// (above 0, 6 and 12). The first attack slot's count (+43) gets the same number; a thri-kreen gets 8 there and 2 in its third slot (+45).
    /// </summary>
    // The attack code reads +42 as the blows of a melee round (AttackResolver, DamageLine) and +43..+45 as the counts of the three attack slots (AttackLines,
    // CombatRules); the port once called this method SetHitDice and the bytes the hit dice and their cap (2026-11-21)
    // orig: sub_8EB4F exe 0x875DF
    public void SetBlows(int slot)
    {
        Span<sbyte> groups = stackalloc sbyte[8];
        ClassGroupLevels(slot, groups, false);
        var dice = 2;
        if (groups[2] > 0)
        {
            dice++;
            if (groups[2] > 6)
            {
                dice++;
                if (groups[2] > 0xC)
                {
                    dice++;
                }
            }
        }
        var record = Character(slot);
        record[CombatRecords.Blows] = (byte)dice;
        if (record[CombatRecords.Race] == (byte)Race.ThriKreen)
        {
            dice = 8;
            record[CombatRecords.AttackCounts + 2] = 2;
        }
        record[CombatRecords.AttackCounts] = (byte)dice;
    }

    /// <summary>The base to-hit number: 20 less the best of the groups' level steps.</summary>
    // orig: sub_8EBD6 exe 0x87666
    public int ToHitBase(int slot)
    {
        Span<sbyte> groups = stackalloc sbyte[8];
        ClassGroupLevels(slot, groups, false);
        var best = 0;
        for (var group = 0; group < 4; group++)
        {
            var step = (short)((groups[2 * group] - 1) * tables.SByte(CreationTables.Groups, 3 + group * GroupRow)) / 0xC;
            if (step > best)
            {
                best = step;
            }
        }
        return 0x14 - best;
    }

    /// <summary>The maximum hit points: the base hit points less the constitution bonus, times the number of classes.</summary>
    // orig: sub_8ED2E exe 0x877BE: (base - constitution bonus) * class count (the product as a word)
    public short MaximumHitPointsOf(int slot)
    {
        var baseHitPoints = BinaryPrimitives.ReadInt16LittleEndian(Character(slot)[BaseHitPoints..]);
        return (short)((short)(baseHitPoints - ConstitutionBonus(slot)) * ClassCount(slot));
    }

    /// <summary>The five saving throws: the lowest the class groups give at their levels.</summary>
    // orig: sub_8ED5B exe 0x877EB
    public void SetSavingThrows(int slot)
    {
        Span<sbyte> groups = stackalloc sbyte[8];
        ClassGroupLevels(slot, groups, true);
        var record = Character(slot);
        for (var i = 0; i < 5; i++)
        {
            record[Saves + i] = 0x63;
        }
        for (var group = 0; group < 4; group++)
        {
            if (groups[group * 2] <= 0)
            {
                continue;
            }
            for (var save = 0; save < 5; save++)
            {
                var row = group * 0xF + save * 3;
                int value = (short)(tables.SByte(CreationTables.Groups, 0x6D + row) * (groups[group * 2] - 1)) / 100;
                var cap = tables.SByte(CreationTables.Groups, 0x6E + row);
                if (value > cap)
                {
                    value = cap;
                }
                if ((group == 1 || group == 4) && (record[CombatRecords.Race] == (byte)Race.Dwarf || record[CombatRecords.Race] == (byte)Race.Halfling))
                {
                    value += (short)((sbyte)Combat(slot)[ConstitutionScore] * 2) / 7;
                }
                value = tables.SByte(CreationTables.Groups, 0x6C + row) - value;
                if ((sbyte)record[Saves + save] > value)
                {
                    record[Saves + save] = (byte)value;
                }
            }
        }
    }

    /// <summary>The classes the record may add: the union of the masks of its classes, the later classes only while below the first's level for a human.</summary>
    // orig: sub_68680 exe 0x5E720 (matched, overlay 161); the masks are DS:0718 (twenty words by class)
    public void SetLegalClasses(int slot)
    {
        var record = Character(slot);
        var limit = 100;
        var legal = 0;
        if (record[CombatRecords.Race] == (byte)Race.Human)
        {
            limit = (sbyte)record[CombatRecords.ClassLevels];
        }
        for (var i = 0; i < 3; i++)
        {
            var level = (sbyte)record[CombatRecords.ClassLevels + i];
            if (i == 0 || (level > 0 && level < limit))
            {
                legal |= tables.Word(0x4356, 0x718 + (sbyte)record[CombatRecords.ClassIds + i] * 2);
            }
        }
        BinaryPrimitives.WriteInt16LittleEndian(record[LegalClasses..], (short)legal);
    }

    /// <summary>
    /// Works out the psionic points a party member's scores and levels give and raises the maximum (and the current points by the same amount) when
    /// that is more than the maximum it has.
    /// </summary>
    /// <param name="slot">the party member (the character and combat pools' record, and the handle)</param>
    /// <param name="activeCombat">the combat record the active-character pointer DS:11A0 names (the member's own while a member's screen is open)</param>
    // orig: sub_8E922 exe 0x873B2 (member; matched C, overlay 197): the points are the table bytes 38D4:0x11C + constitution, 0x124 + intelligence and
    // 0x12C + wisdom for each score of 15 or more (the combat record's bytes +36, +37, +38), then, when sub_6872F (CombatStats.SkillLevel) finds class 12 at
    // level n above 0, (n - 1) * 10 and, for a wisdom of 15 or more, the byte 38D4:0x134 + wisdom times (n - 1); with no such class four times
    // sub_687BF (CombatStats.HighestLevel); when the character record's maximum (+12) is below the points, the combat record's points (+2) rise by the
    // difference and the maximum takes the points
    // BUG: the wisdom byte added from the 0x12C table is read from the record DS:11A0 names, not from the member's (the test of 15 or more is the member's)
    // C: the sums are 16-bit, the product of the third table and the level is a 16-bit signed product
    public void RaisePsionicPoints(int slot, ReadOnlySpan<byte> activeCombat)
    {
        var combat = Combat(slot);
        var character = Character(slot);
        var points = 0;
        if ((sbyte)combat[ConstitutionScore] >= 0xF)
        {
            points += PsionicBonus(ConstitutionBonuses, (sbyte)combat[ConstitutionScore]);
        }
        if ((sbyte)combat[IntelligenceScore] >= 0xF)
        {
            points += PsionicBonus(IntelligenceBonuses, (sbyte)combat[IntelligenceScore]);
        }
        if ((sbyte)combat[WisdomScore] >= 0xF)
        {
            // FIX(sub_8E922-psionic-wisdom-record): the wisdom byte is read from the member's own record
            var wisdom = world.Fixed ? (sbyte)combat[WisdomScore] : (sbyte)activeCombat[WisdomScore];
            points += PsionicBonus(WisdomBonuses, wisdom);
        }
        var level = CombatStats.SkillLevel(world.Objects, slot, (int)CharacterClass.Psionicist);
        if (level > 0)
        {
            points += (level - 1) * 10;
            if ((sbyte)combat[WisdomScore] >= 0xF)
            {
                points += (short)(PsionicBonus(WisdomLevelBonuses, (sbyte)combat[WisdomScore]) * (level - 1));
            }
        }
        else
        {
            points += CombatStats.HighestLevel(world.Objects, slot) << 2;
        }
        points = (short)points;
        var maximum = BinaryPrimitives.ReadInt16LittleEndian(character[MaximumPoints..]);
        if (maximum < points)
        {
            var current = BinaryPrimitives.ReadInt16LittleEndian(combat[CurrentPoints..]);
            BinaryPrimitives.WriteInt16LittleEndian(combat[CurrentPoints..], (short)(current + points - maximum));
            BinaryPrimitives.WriteInt16LittleEndian(character[MaximumPoints..], (short)points);
        }
    }
    // the four psionic bonus tables of the creation segment, each read at its base + the score
    internal const int ConstitutionBonuses = 0x11C;
    internal const int IntelligenceBonuses = 0x124;
    internal const int WisdomBonuses = 0x12C;
    internal const int WisdomLevelBonuses = 0x134;

    // the byte of a psionic bonus table for a score; in the Fixed mode a score past the table's own entries takes the value of PsionicBonusPastTable
    private int PsionicBonus(int table, int score) =>
        world.Fixed && PsionicBonusPastTable(table, score) is { } value ? value : tables.SByte(CreationTables.Creation, table + score);

    /// <summary>The bonus the Fixed mode gives a score the executable's table does not hold (null: the table's own byte is read).</summary>
    // C: the table reads of RaisePsionicPoints. The tables lie eight bytes apart but are read at base + score from 15 on, so each holds eight scores
    // (constitution 15-22, intelligence 15-21 and a 0 for 22, wisdom 15-22, the wisdom-per-level bytes 15-23) and a higher score reads the next table
    // BUG: the psionic bonus tables stop short of the highest scores: intelligence 22 gives nothing, intelligence 23-25 and the other scores past
    // their table read the next table's bytes
    internal static int? PsionicBonusPastTable(int table, int score) =>
        // FIX(psp-score-tables-short): the missing entries continue the tables' own progressions, which are those of the AD&D 2nd edition Complete
        // Psionics Handbook's psionicist PSP table: constitution and intelligence add one point for each point above 15, wisdom gives 20 at 15 and two
        // more for each point above it, and the per-level wisdom bonus is one for each point above 15
        table switch
        {
            ConstitutionBonuses when score > 22 => score - 15,
            IntelligenceBonuses when score > 21 => score - 15,
            WisdomBonuses when score > 22 => 2 * score - 10,
            WisdomLevelBonuses when score > 23 => score - 15,
            _ => null,
        };
}
