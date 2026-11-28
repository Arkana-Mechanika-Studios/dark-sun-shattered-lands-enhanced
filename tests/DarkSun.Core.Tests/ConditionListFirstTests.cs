using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>The first clear-bit condition of a character (sub_7AB4A): the call of sub_7AB60 with place 0 and only the clear kinds.</summary>
public sealed class ConditionListFirstTests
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

    [Fact]
    public void TheFirstKindIsTheHighestRankedOfTheClearKindsAndTheSetOnesAreIgnored()
    {
        var table = Effects((5, 3), (5, 4), (5, 8), (5, 10));
        var expected = new[] { 4, 8 }.OrderByDescending(ConditionRank.Of).First();

        Assert.Equal(expected, ConditionList.First(table, Flags(), 5));
        Assert.Equal(ConditionList.Nth(table, Flags(), 5, 0, true), ConditionList.First(table, Flags(), 5));
    }

    [Fact]
    public void ACharacterWithOnlySetKindsOrNoEffectsHasNoFirstKind()
    {
        Assert.Equal(0, ConditionList.First(Effects((5, 3), (5, 10)), Flags(), 5));
        Assert.Equal(0, ConditionList.First(Effects((6, 4)), Flags(), 5));
        Assert.Equal(0, ConditionList.First(null, Flags(), 5));
    }
}
