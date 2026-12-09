using System.Buffers.Binary;
using DarkSun.Core.Characters;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Resting;

/// <summary>
/// The party's skill checks (a thief's skills; the trap helper and Request 3 use them): whether a roll succeeds,
/// the chance of an actor's skill, how its conditions and carried items bend the bonus, and the test for a carried item of a kind.
/// </summary>
// orig: the check sub_87DFD, the chance sub_87E7B, the roll sub_87FF8, the bonus adjustment sub_88065 and the equipment test sub_881E2 with its two
// list wrappers (part "strap");
// request_skill_check sub_87DFD exe 0x801BD, request_skill_chance sub_87E7B exe 0x8023B, request_skill_roll sub_87FF8 exe 0x803B8,
// request_adjust_skill_bonus sub_88065 exe 0x80425, request_has_equipment sub_881E2 exe 0x805A2, wrappers sub_8802F and sub_8804A (mechanical asm)
public sealed class SkillChecks(GameWorld world)
{
    /// <summary>The selector that means the whole party.</summary>
    public const int PartySelector = ScriptSelector.Party;

    private const int Unlucky = -1000;
    private const int Lucky = 1000;
    private const int EquipmentTerminator = 13;

    /// <summary>The tables, read from the player's executable; the check needs them.</summary>
    public SkillTables? Tables { get; set; }

    private SkillTables T => Tables ?? throw new Scripting.ScriptUnsupportedException("The skill tables are not loaded.");

    /// <summary>
    /// Whether a skill check succeeds: a negative actor never does; the whole party (32766) is walked, each chance computed on a copy of the bonus,
    /// and the roll is made for the best.
    /// </summary>
    // orig: sub_87DFD exe 0x801BD
    // BUG: the best score starts at 0 and only a strictly smaller (unsigned) score replaces it, so the best stays unset and the roll is always actor 0's
    public int Check(int actor, int skill, int bonus)
    {
        actor = (short)actor;
        if (actor < 0)
        {
            return 0;
        }
        if (actor != PartySelector)
        {
            return Roll(actor, skill, bonus);
        }
        var scores = new List<(int Member, ushort Score)>();
        var member = world.NextPartyMember(ObjectStore.NoObject);
        while (member != ObjectStore.NoObject)
        {
            var copy = bonus;
            var chance = Chance(member, skill, ref copy);
            scores.Add((member, (ushort)(chance + (ushort)copy)));
            member = world.NextPartyMember(member);
        }
        var chosen = Choose(scores, world.Fixed);
        return Roll(chosen, skill, bonus);
    }

    /// <summary>The member who rolls for the whole party, from each member's chance plus bonus in party order (0 for an empty party).</summary>
    // C: the original step of Check (see its BUG): the answer is always 0 in the Classic mode
    internal static int Choose(IReadOnlyList<(int Member, ushort Score)> scores, bool fixedMode)
    {
        ushort best = 0;
        short? fixedBest = null;
        var chosen = 0;
        foreach (var (member, score) in scores)
        {
            // FIX(sub_87DFD-party-check-actor-0): the member with the best chance rolls (the first of equal ones)
            if (fixedMode ? fixedBest is null || (short)score > fixedBest : best > score)
            {
                best = score;
                fixedBest = (short)score;
                chosen = member;
            }
        }
        return chosen;
    }

    /// <summary>One roll against the chance plus the (adjusted) bonus.</summary>
    // orig: sub_87FF8 exe 0x803B8: rand() % 100 below the sum of the 16-bit words
    public int Roll(int actor, int skill, int bonus)
    {
        var chance = (short)(Chance(actor, skill, ref bonus) + (short)bonus);
        return world.Random.Next() % 100 < chance ? 1 : 0;
    }

    /// <summary>The chance of an actor's skill, 0 when the actor cannot try it; the bonus is adjusted in place.</summary>
    // orig: sub_87E7B exe 0x8023B
    // C: the dexterity score (sub_68B7C(actor, 1)), the class level of class 17 (sub_675D4), the signed-byte tables at 3FAA, the 16-bit sums
    public int Chance(int actor, int skill, ref int bonus)
    {
        var tables = T;
        var dexterity = CombatStats.AbilityScore(world.Objects, actor, 1);
        var conditions = world.ConditionsOf(actor);
        var level = (sbyte)CombatStats.ClassLevel(world.Objects, actor, (int)CharacterClass.Thief);
        var index = (ushort)skill;
        if (level <= 0 && (skill != 2 || !ActorConditions.Test(conditions, EffectKind.DetectTraps)))
        {
            return 0;
        }
        // orig: sub_8802F exe 0x803EF matched (the wrapper: sub_881E2 with the slot list 3FB6:0000 and no second list)
        if (skill == 5 && HasEquipment(actor, SkillTables.ListA, -1))
        {
            return 0;
        }
        var records = world.CombatRecords;
        var combatant = records.CombatantOf(actor);
        if (!CanUseSkills(combatant[CombatRecords.Status], world.Fixed))
        {
            return 0;
        }
        var race = (sbyte)records.Character(CombatRecords.Word(combatant, CombatRecords.CharacterIndex))[CombatRecords.Race];
        var score = (short)(tables.Signed(index) + tables.Signed((ushort)(8 + (ushort)(race * 8 + index))) + (short)(level << 2));
        var floor = tables.Signed(0x90 + index);
        if (floor > dexterity)
        {
            score -= (short)((floor - dexterity) * 5);
        }
        var low = tables.Signed(0x98 + index);
        if (low < dexterity)
        {
            score += (short)((dexterity - low) * 5);
        }
        var high = tables.Signed(0xA0 + index);
        if (high < dexterity)
        {
            score -= (short)((dexterity - high) * 3);
        }
        // orig: sub_8804A exe 0x8040A matched (the wrapper: sub_881E2 with the slot list 3FB7:0000 and no second list)
        if (HasEquipment(actor, SkillTables.ListB, -1))
        {
            score -= (short)tables.Signed(0xA8 + index);
        }
        AdjustBonus(actor, conditions, (short)skill, ref bonus);
        return score;
    }

    /// <summary>Whether a combat status lets a thief use the skills (the chance is 0 otherwise).</summary>
    // C: the status test of Chance
    // BUG: only Okay passes, so a member whose status is still New (0) has a chance of 0 in every thief skill
    internal static bool CanUseSkills(byte status, bool fixedMode) =>
        // FIX(new-status-thief-skills-zero): New passes as Okay does
        status == (byte)Combat.CombatStatus.Okay || (fixedMode && status == (byte)Combat.CombatStatus.New);

    /// <summary>Adds or scales the bonus by the actor's conditions, and by the equipment test.</summary>
    // orig: sub_88065 exe 0x80425 (complete behaviour: the maintainers' notes (not published))
    // BUG: the equipment test is given the scratch words in the order (3FB7:000A, 3FB7:000E): its slot list starts at the item id 0x7D5, which is not
    // below 13, so the test finds nothing unless the words that follow say otherwise; the lists are walked as written
    public void AdjustBonus(int actor, ActorConditions conditions, short skill, ref int bonus)
    {
        var penalty = ActorConditions.Test(conditions, EffectKind.Berserk) || ActorConditions.Test(conditions, EffectKind.Confused) || ActorConditions.Test(conditions, EffectKind.Afraid) || ActorConditions.Test(conditions, EffectKind.Paralyzed)
            || (ActorConditions.Test(conditions, EffectKind.Slowed) && skill == 0)
            || (ActorConditions.Test(conditions, EffectKind.Blind) && skill != 5)
            || ((conditions[3] & 2) != 0 && skill == 4)
            || ((conditions[2] & 0x10) != 0 && (skill == 0 || skill == 4))
            || ((conditions[6] & 2) != 0 && (skill == 0 || skill == 1 || skill == 6))
            || (ActorConditions.Test(conditions, EffectKind.Feeblemind) && skill == 7);
        if (penalty)
        {
            bonus = unchecked(bonus + Unlucky);
            return;
        }
        if ((conditions[2] & 1) != 0)
        {
            var factor = (short)(world.CombatEffects.EffectStrength(actor, (int)EffectKind.Enlarged) * 10 + 100);
            if (skill == 4)
            {
                bonus = unchecked(bonus * 100) / factor;
            }
            else if (skill == 6)
            {
                bonus = unchecked(factor * bonus) / 100;
            }
        }
        T.SetWord(SkillTables.ScratchId, 0x7D5);
        T.SetWord(SkillTables.ScratchSlot, 6);
        var (slots, ids) = EquipmentLists(world.Fixed);
        if (HasEquipment(actor, slots, ids))
        {
            if (skill == 3)
            {
                bonus = unchecked(bonus + Lucky);
                return;
            }
            if (skill == 5)
            {
                bonus = unchecked(bonus + Unlucky);
                return;
            }
        }
        if ((ActorConditions.Test(conditions, EffectKind.DetectTraps) && skill == 2) || (ActorConditions.Test(conditions, EffectKind.Invisible) && skill == 4))
        {
            bonus = unchecked(bonus + Lucky);
        }
    }

    // C: the original step of AdjustBonus (see its BUG): the slot list at the id word and the id list at the slot word in the Classic mode
    internal static (int Slots, int Ids) EquipmentLists(bool fixedMode) =>
        // FIX(sub_88065-equipment-words-order): the slot list is the slot word (6) and the id list the id word (0x7D5), as they were written
        fixedMode ? (SkillTables.ScratchSlot, SkillTables.ScratchId) : (SkillTables.ScratchId, SkillTables.ScratchSlot);

    /// <summary>
    /// Whether one of the actor's carried items (the graph sub_2BACD collects) has a slot in the first list (read while below 13) and, when a second
    /// list is given (offset 0 or more), an item id in it (read while above 0). Offsets are into the list image of <see cref="SkillTables"/>.
    /// </summary>
    // orig: sub_881E2 exe 0x805A2: the item record's byte +17 against the first list, its word +0 against the second; sub_8802F and sub_8804A
    // are its calls with 3FB6:0000 and 3FB7:0000 and no second list
    internal bool HasEquipment(int actor, int slots, int ids)
    {
        var graph = new byte[ObjectGraphs.BufferSize];
        var count = world.Contents.Graphs.Collect(actor, graph);
        var tables = T;
        var records = world.CombatRecords;
        for (var entry = 0; entry < count; entry++)
        {
            if (BinaryPrimitives.ReadUInt16LittleEndian(graph.AsSpan(entry * RdffHeader.Size + 2)) != 1)
            {
                continue;
            }
            var item = records.Item(BinaryPrimitives.ReadInt16LittleEndian(graph.AsSpan(entry * RdffHeader.Size + 4)));
            for (var slot = slots; tables.Word(slot) < EquipmentTerminator; slot += 2)
            {
                if ((sbyte)item[CombatRecords.ItemSlot] != tables.Word(slot))
                {
                    continue;
                }
                if (ids < 0)
                {
                    return true;
                }
                for (var id = ids; tables.Word(id) > 0; id += 2)
                {
                    if (CombatRecords.Word(item, CombatRecords.ItemId) == tables.Word(id))
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }
}
