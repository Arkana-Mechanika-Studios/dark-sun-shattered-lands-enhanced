using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>
/// The next group of powers the cast screens page to (sub_7B203), from its matched C; the powers a member holds are those of
/// <see cref="PartyScreenRulesTests"/>' world. No original case captured it.
/// </summary>
public sealed class CastGroupsTests
{
    // power 0 is of level 0, power 4 of level 1, power 9 of level 2 (the low six bits of the group byte)
    private static CastGroups Groups(int member, params int[] known)
    {
        var world = PartyScreenRulesTests.PartyWorld(PartyScreenRulesTests.Table((0, 0), (4, 1), (9, 2)));
        PartyScreenRulesTests.Know(world, member, known);
        world.Inventory.State.SelectedActor = (short)member;
        return new CastGroups(world);
    }

    [Fact]
    public void TheFirstGroupAfterTheStartThatHoldsAPowerIsAnswered()
    {
        var groups = Groups(1, 4, 9);
        Assert.Equal(1, groups.NextWithPowers(-1));
        Assert.Equal(2, groups.NextWithPowers(1));
        Assert.Equal(CastGroups.NoGroup, groups.NextWithPowers(2));
        Assert.Equal(1, groups.NextWithPowers(0));
    }

    [Fact]
    public void AMemberWithAPowerOfTheFirstGroupAnswersZeroFromTheStart()
    {
        var groups = Groups(2, 0, 9);
        Assert.Equal(0, groups.NextWithPowers(-1));
        Assert.Equal(2, groups.NextWithPowers(0));
    }

    [Fact]
    public void AMemberWithNoPowerHasNoGroup()
    {
        Assert.Equal(CastGroups.NoGroup, Groups(1).NextWithPowers(-1));
    }

    [Fact]
    public void TheSelectedMemberIsTheOneAsked()
    {
        var world = PartyScreenRulesTests.PartyWorld(PartyScreenRulesTests.Table((4, 1)));
        PartyScreenRulesTests.Know(world, 3, 4);
        var groups = new CastGroups(world);
        world.Inventory.State.SelectedActor = 2;
        Assert.Equal(CastGroups.NoGroup, groups.NextWithPowers(-1));
        world.Inventory.State.SelectedActor = 3;
        Assert.Equal(1, groups.NextWithPowers(-1));
    }

    [Fact]
    public void AStartBelowMinusOneReachesTheByteThatMeansEveryLevel()
    {
        // -2 + 1 = -1 = 0xFF: the list counts every known power, so the answer is that byte (the same as no group)
        Assert.Equal(CastGroups.NoGroup, Groups(1, 4).NextWithPowers(-2));
        Assert.Equal(CastGroups.NoGroup, Groups(1).NextWithPowers(-2));
    }

    [Fact]
    public void TheCounterWrapsAtTheSignedByte()
    {
        // 127 + 1 wraps to -128; counting up reaches the groups 0..2 after 128 empty levels (the bytes 0x80..0xFF; 0xFF is every level)
        Assert.Equal(CastGroups.NoGroup, Groups(1, 4).NextWithPowers(127));              // 0xFF is reached first and holds the member's power
        Assert.Equal(CastGroups.NoGroup, Groups(1).NextWithPowers(127));                 // no power at all: through to 3
    }

    [Fact]
    public void AStartAtTwoOrMoreHasNoGroup()
    {
        Assert.Equal(CastGroups.NoGroup, Groups(1, 0, 4, 9).NextWithPowers(2));
        Assert.Equal(CastGroups.NoGroup, Groups(1, 0, 4, 9).NextWithPowers(50));
    }
}
