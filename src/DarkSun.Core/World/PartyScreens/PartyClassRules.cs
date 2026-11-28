using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>The rules of the party screen that adds a class to a member (overlay 196).</summary>
// orig: overlay 196: sub_8E644 exe 0x86E94 (mechanical asm); tests: PartyScreenRulesTests
public sealed class PartyClassRules(CharacterRules rules, CreationTables tables)
{
    private const int Alignment = 26;
    private const int ThirdClass = 35;



    // 38D4:0xCA + 2 * class: the class's code in the score tables; 38D4:0x180 + 3 * code: the score the class asks the most of (a word)
    private const int ClassCodes = 0xCA;
    private const int ClassCodeStride = 2;
    private const int PrimeScores = 0x180;
    private const int PrimeScoreStride = 3;

    // 40B1:0x24 + class: the class's race and class mask (a signed byte)
    private const int ClassMasks = 0x24;

    private const int CurrentClassScore = 15;
    private const int NewClassScore = 17;
    private const int MinimumLevel = 2;

    /// <summary>
    /// Whether a party member may take another class: a human (record race 1) whose first class has a prime score of at least 15 and who has a score of
    /// at least 17 for the new class, with a free third class slot and a first level of at least 2, whose classes' masks do not overlap the new class's,
    /// and, for a priest class (13 to 16) or one of 5 to 8, an alignment those classes allow.
    /// </summary>
    /// <param name="slot">The party slot.</param>
    /// <param name="newClass">The class number.</param>
    // orig: sub_8E644 exe 0x86E94 (a6 the slot, a8 the class), checked against the asm; DS:1661 + 0x47 * slot and DS:1665 + 0x3A * slot are the two pools'
    // records of the slot
    // C: the class bytes are signed (a class below 0 reads the tables before their start, as the 16-bit address wraps: CreationTables masks it); the prime
    // score index is a word added to the record address; the scores are compared as signed bytes
    // C: the overlap of the masks is tested as a signed word, so two masks with bit 7 set (sign extended to bit 15) count as no overlap
    // C: the "third class slot is free" test reads the byte at +35 and the level test the byte at +36 (the first class's level)
    // the classes 13 to 16 ask for an alignment of 1, 4 or 7 (record +26, 1 to 9), the classes 5 to 8 for 5
    public bool CanTake(int slot, int newClass)
    {
        var character = rules.Character(slot);
        if (character[CombatRecords.Race] != (int)Race.Human)
        {
            return false;
        }
        var combat = rules.Combat(slot);
        var current = (sbyte)character[CombatRecords.ClassIds];
        if ((sbyte)combat[CombatRecords.Abilities + PrimeScore(ClassCode(current))] < CurrentClassScore)
        {
            return false;
        }
        if ((sbyte)combat[CombatRecords.Abilities + PrimeScore(ClassCode(newClass))] < NewClassScore)
        {
            return false;
        }
        if (character[ThirdClass] != 0 || (sbyte)character[CombatRecords.ClassLevels] < MinimumLevel)
        {
            return false;
        }
        var held = 0;
        for (var i = 0; i < 3; i++)
        {
            held |= ClassMask((sbyte)character[CombatRecords.ClassIds + i]);
        }
        if ((short)(held & ClassMask(newClass)) > 0)
        {
            return false;
        }
        var alignment = character[Alignment];
        if (newClass is >= 13 and <= 16 && alignment is not (1 or 4 or 7))
        {
            return false;
        }
        return !(newClass is >= 5 and <= 8) || alignment == 5;
    }

    // the code of a class: the byte at 38D4:0xCA + 2 * class
    private int ClassCode(int cls) => tables.Byte(CreationTables.Creation, ClassCodes + cls * ClassCodeStride);

    // the score index the class's code names: the word at 38D4:0x180 + 3 * code
    private int PrimeScore(int code) => (short)tables.Word(CreationTables.Creation, PrimeScores + code * PrimeScoreStride);

    // the mask byte of a class, sign extended: 40B1:0x24 + class
    private int ClassMask(int cls) => tables.SByte(CreationTables.Groups, ClassMasks + cls);
}
