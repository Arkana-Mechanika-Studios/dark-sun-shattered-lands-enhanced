using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Inventory;

/// <summary>Which weapon each of an actor's weapon lines shows: the first line the ranged weapon, the second the first melee weapon, each later line the next melee weapon.</summary>
// orig: the three finds sub_6362A makes in the attack lines (AttackLines.Draw) and in the statistics screen's weapon drawing (StatisticsLines.DrawWeaponLines): with the previous -2 and the distance 2, the
// previous -2 and the distance 1, then the previous result and the distance 1
public static class WeaponLines
{
    /// <summary>The result of a line with no weapon.</summary>
    public const int None = -1;

    private const int Ranged = 2;
    private const int Melee = 1;
    private const int Start = -2;

    /// <summary>The weapon entry of a line.</summary>
    /// <param name="list">the actor's attack list</param>
    /// <param name="records">the combat records</param>
    /// <param name="line">the line (0 first, 1 second, then the following ones)</param>
    /// <param name="previous">the entry the previous line found, <see cref="None"/> when it found none</param>
    /// <returns>the list entry of the line's weapon, <see cref="None"/> when it has none</returns>
    public static int Next(AttackList list, CombatRecords records, int line, int previous) => line switch
    {
        0 => list.NextWeapon(records, Start, Ranged, out _),
        1 => list.NextWeapon(records, Start, Melee, out _),
        _ => previous != None ? list.NextWeapon(records, previous, Melee, out _) : previous,
    };
}
