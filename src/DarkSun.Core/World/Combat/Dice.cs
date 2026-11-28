namespace DarkSun.Core.World.Combat;

/// <summary>The combat code's dice: sums of rand() * sides / 0x8000 + 1 over the game's own random numbers.</summary>
// orig: roll_dice sub_63272 exe 0x58C52 (matched, overlay 156) and its twin without a bonus, sub_6E311 exe 0x648C1 (matched, overlay 167);
// the same maths, so one helper; tests: CombatStatsTests
public static class Dice
{
    /// <summary>
    /// bonus + the sum of <paramref name="count"/> rolls of 1..sides; the draws are made in order, none for a count below 1. The
    /// result is a 16-bit int as in the original.
    /// </summary>
    // C: each roll is (int)((long)rand() * sides / 0x8000L) + 1 with a signed 16-bit sides; the sum and the bonus wrap at 16 bits
    public static int Roll(Func<int> rand, int count, int sides, int bonus = 0)
    {
        ArgumentNullException.ThrowIfNull(rand);
        var total = 0;
        for (var roll = 0; roll < (short)count; roll++)
        {
            total = (short)(total + (short)((long)rand() * (short)sides / BorlandRandom.Range) + 1);
        }
        return (short)(total + (short)bonus);
    }

    /// <summary>The roll of sub_6E311: count dice of the sides, 0 for a count below 1.</summary>
    // orig: sub_6E311 exe 0x648C1
    public static int Roll(Func<int> rand, int count, int sides) => (short)count < 1 ? 0 : Roll(rand, count, sides, 0);

    /// <summary>One draw scaled to 0..limit-1, as the combat code writes it: rand() * limit / 0x8000.</summary>
    // orig: the inline (int)((long)rand() * limit / 0x8000L) of sub_62E5A (limit 20), sub_64178 (8 and 20), sub_61A34 (10 and 200)
    public static int Scaled(Func<int> rand, int limit) => (int)((long)rand() * limit / BorlandRandom.Range);
}
