using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

/// <summary>Whether a combatant has a weapon that can strike at a distance.</summary>
public sealed class AttackReach(GameWorld world)
{
    private const int FromTheStart = -2;
    private const int MinimumAmmunition = 0;
    private const int AllAttacksMade = 0x63;

    /// <summary>
    /// 1 when the combatant has a ranged weapon (found among its things for a distance of 2) that has ammunition and whose range is at least the
    /// distance, and, in combat (the mode word is not 0), it has neither swung nor acted this round; else 0.
    /// </summary>
    /// <param name="combatRecord">the pool index of the combatant's combat record</param>
    /// <param name="distance">the distance in tiles</param>
    // orig: sub_281AE exe 0x1D5AE (matched C, seg 1587; the hover cursor's attack test): the combat record's word at +4 (the character reference)
    // is taken as the object whose things sub_2BACD (ObjectGraphs.Collect, exe 0x20ECD) lists; sub_6362A (AttackList.NextWeapon, exe 0x5900A) is asked
    // for the first weapon after -2 at distance 2, the stub 156:0075 is sub_632AF (AttackList.Ammunition, exe 0x58C8F) with use 0, the weapon
    // template's range byte (+10 of its 20-byte record) is compared as a signed char, and the two byte arrays 37BD:0181 and 37BD:01AB
    // (CombatState.BlowsUsed and Swings) are read at the same reference
    // C: the ammunition call is made before the range test, so it sets the attack code's scratch byte even when the range fails
    // DIVERGENCE: a reference the 42-entry arrays do not hold reads as 0 (the original reads on past the array); a record the pools do not
    // hold is fatal
    public int Reaches(int combatRecord, int distance)
    {
        var reference = CombatRecords.Word(world.CombatRecords.Combatant(combatRecord), CombatRecords.CharacterIndex);
        var list = new AttackList();
        list.Collect(world, reference);
        return Reaches(list, reference, distance);
    }

    /// <summary>The same for a list of the combatant's things collected already; the reference is the object that was collected.</summary>
    public int Reaches(AttackList list, int reference, int distance)
    {
        ArgumentNullException.ThrowIfNull(list);
        var records = world.CombatRecords;
        var found = list.NextWeapon(records, FromTheStart, 2, out _);
        if (found == -1)
        {
            return 0;
        }
        var item = list.Index(found);
        var type = CombatRecords.Word(records.Item(item), CombatRecords.ItemType);
        if (list.Ammunition(world, item, type, false) > MinimumAmmunition
            && (sbyte)records.Template(type)[CombatRecords.TypeRange] >= (short)distance
            && (!world.Registers.InCombat || (Swings(reference) == 0 && ShotsLeft(Counter(reference), world.Fixed))))
        {
            return 1;
        }
        return 0;
    }

    /// <summary>Whether the round's attack count of the combatant leaves it a shot (the attack code makes the count 99 once all are made).</summary>
    // C: the count test of Reaches
    // BUG: only a count of 0 passes, so after a first shot (one that killed, leaving the pointer on the field) the pointer says the archer
    // cannot shoot although shots remain
    internal static bool ShotsLeft(int count, bool fixedMode) =>
        // FIX(archer-pointer-cant-shoot): any count under 99 leaves a shot, as the attack code itself has it
        fixedMode ? (sbyte)count < AllAttacksMade : count == 0;

    private int Swings(int reference) => (uint)reference < CombatState.Pool ? world.CombatState.Swings[reference] : 0;

    private int Counter(int reference) => (uint)reference < CombatState.Pool ? world.CombatState.BlowsUsed[reference] : 0;
}
