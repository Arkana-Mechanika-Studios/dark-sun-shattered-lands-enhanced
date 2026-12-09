using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Inventory;

/// <summary>The text of an attack's dice: "2.5*1D8+3".</summary>
public static class DiceText
{
    // the formats and the half-blow suffixes in the data segment
    private const int WithBlowsAndBonus = 0x1D46;
    private const int WithBlows = 0x1D57;
    private const int WithBonus = 0x1D4B;
    private const int Plain = 0x1D5C;
    private const int HalfBlow = 0x1D54;
    private const int WholeBlow = 0x1A89;

    /// <summary>
    /// Builds the text of an attack: when it strikes more than twice (the count is kept in half blows) the number of blows, ".5" for an odd count, a star,
    /// then the dice and sides; the bonus follows with its sign unless it is 0.
    /// </summary>
    /// <param name="data">the executable's formats</param>
    /// <param name="blows">the attack count in half blows</param>
    /// <param name="dice">the number of dice</param>
    /// <param name="sides">the sides of a die</param>
    /// <param name="bonus">the damage bonus</param>
    // orig: sub_7B7A1 exe 0x72AB1 (matched; the formats DS:1D46, 1D57, 1D4B, 1D5C, the suffixes DS:1D54 and DS:1A89): sub_2D532 with a4 > 2 (signed): a4 >> 1,
    // the suffix of the low bit, a6, a8 and a10 when it is not 0; else a6, a8 and a10 when it is not 0; tests: DiceTextTests
    // C: the bonus is tested as a 16-bit int
    public static string Format(PartsData data, int blows, int dice, int sides, int bonus, bool fixedMode = false)
    {
        ArgumentNullException.ThrowIfNull(data);
        blows = (short)blows;
        bonus = (short)bonus;
        if (ShowsBlowCount(blows, fixedMode))
        {
            var suffix = data.Text((blows & 1) != 0 ? HalfBlow : WholeBlow);
            return bonus != 0
                ? PrintfFormatter.Format(data.Text(WithBlowsAndBonus), blows >> 1, suffix, dice, sides, bonus)
                : PrintfFormatter.Format(data.Text(WithBlows), blows >> 1, suffix, dice, sides);
        }
        return bonus != 0
            ? PrintfFormatter.Format(data.Text(WithBonus), dice, sides, bonus)
            : PrintfFormatter.Format(data.Text(Plain), dice, sides);
    }

    /// <summary>Whether the text tells the count of blows (in half blows) before the dice.</summary>
    // C: the count test of Format
    // BUG: only a count above two is told, so a single half blow (a slowed character's one attack in two rounds) reads as a whole attack
    internal static bool ShowsBlowCount(int blows, bool fixedMode) =>
        // FIX(dam-line-ignores-haste-slow): a single half blow is told too, as "0.5"
        fixedMode ? blows > 2 || blows == 1 : blows > 2;

    /// <summary>The count of blows (in half blows) a DAM line tells for a character of a speed class.</summary>
    // C: the attack doubles the blows of a hasted attacker and halves those of a slowed one (AttackResolver.PlanBlows, sub_62E5A)
    // BUG: the DAM lines of the inventory and the statistics sheet tell the character's own count, whatever Haste or Slow does to it in a fight
    internal static int ShownBlows(int blows, int speedClass, bool fixedMode)
    {
        // FIX(dam-line-ignores-haste-slow): the count is doubled under Haste and halved under Slow, as the attack counts it
        if (!fixedMode)
        {
            return blows;
        }
        return speedClass == CombatStats.Hasted ? (short)(blows * 2) : speedClass == CombatStats.Slowed ? blows / 2 : blows;
    }
}
