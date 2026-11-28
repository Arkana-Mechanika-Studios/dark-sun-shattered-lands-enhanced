namespace DarkSun.Core.World.Inventory;

/// <summary>The order the conditions of a character are listed in.</summary>
public static class ConditionRank
{
    // the case labels of the original's switch from its top to its bottom, each (except the last, 0) followed by one increment of the result: a label's
    // rank is the number of increments from there to the end of the switch
    private static readonly byte[] Cases =
    [
        35, 8, 12, 1, 3, 34, 33, 51, 10, 50, 47, 17, 13, 19, 11, 31, 45, 68, 23, 22, 48, 4, 26, 27, 28, 29, 58, 5, 6, 67, 63, 64, 65, 61, 62, 49, 53, 60,
        59, 56, 57, 2, 46, 7, 9, 16, 18, 20, 21, 55, 24, 25, 30, 32, 36, 37, 38, 39, 40, 41, 42, 43, 44, 52, 54, 66, 14, 15, 0,
    ];

    /// <summary>How many condition ids there are (0..68).</summary>
    public const int Count = 69;

    private static readonly int[] Ranks = BuildRanks();

    /// <summary>
    /// The display priority of a condition id: 68 for the id the switch lists first (35), down to 1 for id 15 and 0 for id 0 (the last label, no increment); an id outside 0..68 has rank 0 (differential rules-40: id 15 returns 1). A
    /// larger rank sorts earlier in the listing.
    /// </summary>
    // orig: sub_7AC30 exe 0x71F40 (matched); tests: ConditionRankTests
    // C: the result is a counter that every case of the switch increments on its way down to the end, so the rank is the position from the bottom
    public static int Of(int conditionId) => (uint)conditionId < Count ? Ranks[conditionId] : 0;

    private static int[] BuildRanks()
    {
        var ranks = new int[Count];
        for (var i = 0; i < Cases.Length; i++)
        {
            ranks[Cases[i]] = Cases.Length - 1 - i;
        }
        return ranks;
    }
}
