using DarkSun.Core.Text;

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
    public static string Format(PartsData data, int blows, int dice, int sides, int bonus)
    {
        ArgumentNullException.ThrowIfNull(data);
        blows = (short)blows;
        bonus = (short)bonus;
        if (blows > 2)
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
}
