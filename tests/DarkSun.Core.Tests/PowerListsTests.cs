using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Tests;

/// <summary>
/// Whether a power takes away a condition the target has (sub_7F618), worked out by hand from the disassembly (the matched C has a placeholder for it).
/// The original has no captured case.
/// </summary>
public sealed class PowerListsTests
{
    private static byte[] Mask(params (int Byte, int Bit)[] bits)
    {
        var mask = new byte[ActorConditions.Size];
        foreach (var (at, bit) in bits)
        {
            mask[at] |= (byte)(1 << bit);
        }
        return mask;
    }

    // the rig's power table is a copy of its descriptor bytes: a change to them is loaded again
    private static void Condition(ChampionRig rig, int power, int condition)
    {
        rig.Descriptors[power * 32 + 25] = unchecked((byte)condition);
        rig.World.PowerTable = ExecutablePowerTable.FromRecords(rig.Descriptors);
    }

    [Fact]
    public void ANegativeConditionIsTheKindThePowerRemovesAndCountsWhenTheMaskHasIt()
    {
        var rig = new ChampionRig();
        Condition(rig, 12, -19);
        // kind 19 is byte 2 bit 3
        Assert.True(rig.World.PowerLists.Cures(12, Mask((2, 3))));
        Assert.False(rig.World.PowerLists.Cures(12, Mask((2, 4), (1, 3))));
    }

    [Fact]
    public void APowerWithAPositiveOrNoConditionCuresNothing()
    {
        var rig = new ChampionRig();
        Condition(rig, 12, 9);
        var all = Enumerable.Repeat((byte)0xFF, ActorConditions.Size).ToArray();
        Assert.False(rig.World.PowerLists.Cures(12, all));
        Assert.False(rig.World.PowerLists.Cures(13, all));
        // power -1 has no descriptor and reads as condition 0
        Assert.False(rig.World.PowerLists.Cures(-1, all));
    }

    [Fact]
    public void AConditionBelowMinusSeventyNineNamesAByteBeyondTheMaskAndCountsAsAbsent()
    {
        var rig = new ChampionRig();
        Condition(rig, 12, -100);
        Assert.False(rig.World.PowerLists.Cures(12, Enumerable.Repeat((byte)0xFF, ActorConditions.Size).ToArray()));
        Condition(rig, 12, -80);
        Assert.False(rig.World.PowerLists.Cures(12, Enumerable.Repeat((byte)0xFF, ActorConditions.Size).ToArray()));
        Condition(rig, 12, -79);
        Assert.True(rig.World.PowerLists.Cures(12, Enumerable.Repeat((byte)0xFF, ActorConditions.Size).ToArray()));
    }

    [Theory]
    [InlineData(26)]
    [InlineData(98)]
    public void TheTwoCureAllPowersCountWhenAnyCuredBitIsSet(int power)
    {
        var rig = new ChampionRig();
        Assert.False(rig.World.PowerLists.Cures(power, Mask()));
        // bit 0 of byte 0 is cured; bit 4 of byte 0 is one of the nine that are not
        Assert.True(rig.World.PowerLists.Cures(power, Mask((0, 0))));
        Assert.False(rig.World.PowerLists.Cures(power, Mask((0, 4))));
    }

    [Fact]
    public void TheCureAllPowersIgnoreTheNineBitsAndStopAtBitSeventyThree()
    {
        var rig = new ChampionRig();
        var ignored = Mask((0, 4), (1, 5), (2, 3), (3, 6), (4, 0), (4, 3), (6, 1), (6, 2), (6, 3));
        Assert.False(rig.World.PowerLists.Cures(26, ignored));
        // bit 73 is byte 9 bit 1; bit 74 is byte 9 bit 2 and is not looked at
        Assert.True(rig.World.PowerLists.Cures(26, Mask((9, 1))));
        Assert.False(rig.World.PowerLists.Cures(26, Mask((9, 2), (9, 7))));
        // the caller's mask is not changed
        Assert.True(ignored[0] != 0);
    }

    [Theory]
    [InlineData(4, 2, true)]
    [InlineData(5, 7, true)]
    [InlineData(4, 3, false)]
    [InlineData(5, 6, false)]
    public void PowerOneHundredFiveCountsOnByteFourBitTwoOrByteFiveBitSeven(int at, int bit, bool cures)
    {
        var rig = new ChampionRig();
        Assert.Equal(cures, rig.World.PowerLists.Cures(105, Mask((at, bit))));
    }
}
