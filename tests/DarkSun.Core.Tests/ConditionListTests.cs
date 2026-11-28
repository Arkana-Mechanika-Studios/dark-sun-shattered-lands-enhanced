using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>The sorted condition list of a character (sub_7AB60), on hand-made effect lists. The original has no captured case for it.</summary>
public sealed class ConditionListTests
{
    private static EffectTable Effects(params (short Owner, byte Kind)[] rows)
    {
        var table = new EffectTable();
        foreach (var (owner, kind) in rows)
        {
            table.Open(table.Count);
            table.Write(table.Count - 1, owner, 0, 0, kind, 1, 0, 0);
        }
        return table;
    }

    // the kinds 3 and 10 have their classification bit set; every other kind has it clear
    private static EffectKindFlags Flags()
    {
        var bits = new byte[EffectKindFlags.Size];
        bits[0] = 1 << 3;
        bits[1] = 1 << 2;
        return new EffectKindFlags(bits);
    }

    private static List<int> Listed(EffectTable? table, short member, bool onlyClear) =>
        Enumerable.Range(0, 40).Select(place => ConditionList.Nth(table, Flags(), member, (short)place, onlyClear)).TakeWhile(kind => kind != 0).ToList();

    [Fact]
    public void TheKindsAreSortedByRankWithTheClearKindsListedBeforeTheSetOnesAmongEqualRanks()
    {
        // owner 5 holds the kinds 4, 3, 8, 10 and the kinds 15 and 1 (rank 0 for 15); owner 6's kind is not listed
        var table = Effects((5, 4), (5, 3), (5, 8), (5, 10), (5, 15), (5, 1), (6, 7));
        var listed = Listed(table, 5, false);
        // the original's order before the sort: the clear-bit kinds in list order (4, 8, 15, 1), then the set-bit kinds (3, 10); the sort is stable
        var expected = new[] { 4, 8, 15, 1, 3, 10 }.Select((kind, index) => (kind, index)).OrderByDescending(p => ConditionRank.Of(p.kind)).ThenBy(p => p.index).Select(p => p.kind);
        Assert.Equal(expected, listed);
        Assert.Equal(6, listed.Count);
    }

    [Fact]
    public void ThePlaceBeyondTheEndOrOfAnEmptyListAnswersZero()
    {
        var table = Effects((5, 4), (5, 8));
        Assert.NotEqual(0, ConditionList.Nth(table, Flags(), 5, 1, false));
        Assert.Equal(0, ConditionList.Nth(table, Flags(), 5, 2, false));
        Assert.Equal(0, ConditionList.Nth(table, Flags(), 5, -1, false));
        Assert.Equal(0, ConditionList.Nth(table, Flags(), 9, 0, false));
        Assert.Equal(0, ConditionList.Nth(null, Flags(), 5, 0, false));
    }

    [Fact]
    public void WantingOnlyTheClearKindsLeavesOutTheSetOnes()
    {
        var table = Effects((5, 4), (5, 3), (5, 8), (5, 10));
        var listed = Listed(table, 5, true);
        Assert.Equal(new[] { 4, 8 }.OrderByDescending(ConditionRank.Of), listed);
        Assert.DoesNotContain(3, listed);
        Assert.DoesNotContain(10, listed);
    }

    [Fact]
    public void AKindOfARankHigherThanItsNeighbourMovesAheadOfIt()
    {
        // kind 5 ranks below kind 4 and kind 8 above both: whatever the order they were held in, the order listed is by rank
        var ranked = new[] { 5, 4, 8 }.OrderByDescending(ConditionRank.Of).ToList();
        foreach (var order in new[] { new byte[] { 5, 4, 8 }, new byte[] { 8, 4, 5 }, new byte[] { 4, 8, 5 } })
        {
            var table = Effects(order.Select(kind => ((short)5, kind)).ToArray());
            Assert.Equal(ranked, Listed(table, 5, false));
        }
    }

    [Fact]
    public void TheListIsCutToThirtyFiveKinds()
    {
        // 40 effects of the clear kinds 4, 5, 6, 8 and 9 (eight each): the listing stops at 0x23
        var kinds = new byte[] { 4, 5, 6, 8, 9 };
        var table = Effects(Enumerable.Range(0, 40).Select(i => ((short)5, kinds[i % 5])).ToArray());
        var count = Enumerable.Range(0, 60).Count(place => ConditionList.Nth(table, Flags(), 5, (short)place, false) != 0);
        Assert.Equal(ConditionList.MaxListed, count);
    }
}
