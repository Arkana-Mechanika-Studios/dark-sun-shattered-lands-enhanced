using System.Buffers.Binary;
using DarkSun.Core.Characters;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>The rule of the party screen that gives a member a new class (overlay 196).</summary>
/// <param name="rules">the character and combat records and the rules recomputed after the change</param>
/// <param name="memory">the party's spell and psionic memory</param>
/// <param name="equipment">the equipment pass of a member</param>
// orig: overlay 196: sub_8E430 exe 0x86C80 (mechanical asm; CanTake, sub_8E644, is PartyClassRules); tests: PartyClassAdderTests
public sealed class PartyClassAdder(CharacterRules rules, SpellMemory memory, StartingEquipmentPass equipment)
{
    // character record fields
    private const int Experience = 0;
    private const int SecondExperience = 4;
    private const int BaseHitPoints = 8;
    private const int HighestLevels = 63;
    private const int Slots = 3;


    private const int PsionicClass = 0xC;
    private const int PreserverClass = 0xB;

    /// <summary>
    /// Gives a member a new class at level 1: the member's classes, levels and highest levels move down one place (the last is lost) and the new class takes the first, with
    /// level 1 and highest level 1; the experience is cleared; the hit points, hit dice, to-hit base, saving throws and legal classes are worked out again; a psionic class
    /// sets the member's three sphere flags; a preserver gets the arcane spells of level 1 (7 and 8), a priest, druid or ranger the spells its class holds; and the
    /// equipment pass runs for the member as a member being edited.
    /// </summary>
    /// <param name="slot">the party slot</param>
    /// <param name="newClass">the class number (1 to 16)</param>
    // orig: sub_8E430 exe 0x86C80 (a6 the slot, a8 the class); the calls are 4312:002A (CharacterRules.HitPointsAtLevels), 4312:0039 (SetBlows), 4312:003E (ToHitBase),
    // 4312:004D (SetSavingThrows), 41F1:0020 (SetLegalClasses), 4239:0034 and 41E8:0043 (SpellMemory.SpellByte and Learn, inside SetUpSpellLists) and sub_70C51 (StartingEquipmentPass.Run)
    // C: the arrays are shifted from the end (index 2 takes index 1, then 1 takes 0), so the old third class is overwritten; the experience words at +0 and +4 are cleared; the
    // base hit points word takes the answer of the hit point rule after the levels changed, the to-hit byte the low byte of the base. For the class 12 the three words of the
    // member's row of the sphere table (37F0:0000 + 7 * slot + 2 * i) are set to 1. For the class 11 the arcane spell bytes 0 to 0x44 are cleared and spells 7 and 8 learnt; for
    // the classes 1 to 8 and 13 to 16 the spell bytes 0x45 to 0x89 are set from the class masks (bit class + 1): 1 when set, else 0 (both are SpellMemory.SetUpSpellLists).
    // The equipment pass runs with the edit slot (DS:0E9C) temporarily set to the member, which the original restores afterwards: here it is the pass's argument.
    public void AddClass(int slot, int newClass)
    {
        var character = rules.Character(slot);
        for (var index = Slots - 1; index > 0; index--)
        {
            character[CombatRecords.ClassIds + index] = character[CombatRecords.ClassIds + index - 1];
            character[CombatRecords.ClassLevels + index] = character[CombatRecords.ClassLevels + index - 1];
            character[HighestLevels + index] = character[HighestLevels + index - 1];
        }
        character[CombatRecords.ClassIds] = (byte)newClass;
        character[HighestLevels] = 1;
        character[CombatRecords.ClassLevels] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(character[SecondExperience..], 0);
        BinaryPrimitives.WriteInt32LittleEndian(character[Experience..], 0);
        BinaryPrimitives.WriteInt16LittleEndian(character[BaseHitPoints..], rules.HitPointsAtLevels(slot));
        rules.SetBlows(slot);
        rules.Combat(slot)[CombatRecords.ToHit] = (byte)rules.ToHitBase(slot);
        rules.SetSavingThrows(slot);
        rules.SetLegalClasses(slot);
        if (newClass == PsionicClass)
        {
            for (var index = 0; index < Slots; index++)
            {
                var at = slot * SpellMemory.SphereRow + index * 2;
                memory.Spheres[at] = 1;
                memory.Spheres[at + 1] = 0;
            }
        }
        var arcane = newClass == PreserverClass;
        var divine = newClass is >= 1 and <= 8 or >= 0xD and <= 0x10;
        if (arcane || divine)
        {
            memory.SetUpSpellLists(slot, preserverLevel: 1, priestClass: newClass, arcane, divine);
        }
        equipment.Run(slot, editSlot: slot);
    }
}
