using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Tests;

/// <summary>The lists of psionic powers a member can start now (sub_66980) and those that cure a condition (sub_7F7A5), worked out from their code; the original has no captured case for them.</summary>
public sealed class PsionicListsTests
{
    private const int Member = 1;

    // power 0: level 1, kind 2; power 3: level 1, kind 4; power 5: level 2, kind 3; power 7: level 1, kinds 5
    private static GameWorld World(params int[] known)
    {
        var world = PartyScreenRulesTests.PartyWorld(PartyScreenRulesTests.Table((0, 1), (3, 0x41), (5, 0x82), (7, 0xC1)));
        PartyScreenRulesTests.Know(world, Member, known);
        world.CombatRecords.Character(Member)[16] = 1;
        world.CombatRecords.Combatant(Member)[CombatRecords.Status] = 1;
        return world;
    }

    [Fact]
    public void AMemberListsThePowersItCanStartOfALevelAndKind()
    {
        var world = World(0, 3, 5, 7, 9);
        var lists = new PsionicLists(world);
        var list = new short[PsionicLists.FullLimit];

        Assert.Equal(1, lists.Startable(Member, 1, 2, list));
        Assert.Equal(0, list[0]);
        Assert.Equal(2, lists.Startable(Member, 1, 4, list));
        Assert.Equal([3, 7], list[..2]);
        Assert.Equal(1, lists.Startable(Member, 2, 1, list));
        Assert.Equal(5, list[0]);
        Assert.Equal(0, lists.Startable(Member, 3, 0xFF, list));
    }

    [Fact]
    public void ALevelOfFFListsEveryLevel()
    {
        var world = World(0, 3, 5, 7, 9);
        var list = new short[PsionicLists.FullLimit];

        // the power 9 has no group byte: level 0, kind 2
        Assert.Equal(5, new PsionicLists(world).Startable(Member, 0xFF, 0xFF, list));
        Assert.Equal([0, 3, 5, 7, 9], list[..5]);
    }

    [Fact]
    public void ThePowersAreOnlyCountedWithoutABuffer()
    {
        var world = World(0, 3, 5, 7);

        Assert.Equal(4, new PsionicLists(world).Startable(Member, 0xFF, 0xFF, default, hasOutput: false));
    }

    [Fact]
    public void ABufferThatIsFullReturnsTheLimitAtTheNextMatchingPower()
    {
        // the limit for one level is 14, and there are only 34 powers: fill the level with powers that match
        var table = PartyScreenRulesTests.Table(Enumerable.Range(0, 20).Select(power => (power, (byte)1)).ToArray());
        var world = PartyScreenRulesTests.PartyWorld(table);
        PartyScreenRulesTests.Know(world, Member, Enumerable.Range(0, 20).ToArray());
        world.CombatRecords.Character(Member)[16] = 1;
        world.CombatRecords.Combatant(Member)[CombatRecords.Status] = 1;
        var list = new short[PsionicLists.FullLimit];
        var lists = new PsionicLists(world);

        Assert.Equal(PsionicLists.LevelLimit, lists.Startable(Member, 1, 2, list));
        Assert.Equal(Enumerable.Range(0, 14).Select(power => (short)power), list[..14]);
        // counted without a buffer the list is not limited
        Assert.Equal(20, lists.Startable(Member, 1, 2, default, hasOutput: false));
    }

    [Fact]
    public void APowerAMemberCannotStartIsLeftOut()
    {
        var world = World(0, 3);
        world.CombatState.PowerFlags[Member * 0x22 + 3] |= 0x02;                  // prepared already
        var list = new short[PsionicLists.FullLimit];

        Assert.Equal(1, new PsionicLists(world).Startable(Member, 0xFF, 0xFF, list));
        Assert.Equal(0, list[0]);
        world.CombatRecords.Combatant(Member)[CombatRecords.Status] = 0;
        Assert.Equal(0, new PsionicLists(world).Startable(Member, 0xFF, 0xFF, list));
    }

    [Fact]
    public void TheLevelAndKindsAreTheLowBytesOfTheCallersWords()
    {
        var world = World(0, 3);
        var list = new short[PsionicLists.FullLimit];

        Assert.Equal(1, new PsionicLists(world).Startable(Member, 0x0201, 0x0202, list));
        Assert.Equal(0, list[0]);
    }

    [Fact]
    public void TheCuringPowersAreThoseOfTheListWhoseNumberPlus8AIsAPowerThatCures()
    {
        var world = World(0, 3, 5);
        var lists = new PsionicLists(world);
        var list = new short[PsionicLists.FullLimit];
        // the powers 0x8A + 3 = 141 and 0x8A + 5 = 143 are not cures in a world with no descriptors of their own, and 0x8A + 0 = 138 neither
        Assert.Equal(0, lists.CuringPowers(Member, 0xFF, 0xFF, list, new byte[10]));
    }

    [Fact]
    public void AConditionABitOfTheMaskNamesMakesThePowerThatCuresItCount()
    {
        var world = World(0, 3, 5);
        // the power 0x8A + 3 takes away the effect kind 20 (the condition byte +25 of its descriptor is -20)
        var records = new byte[196 * 32];
        records[(0x8A + 3) * 32 + 25] = unchecked((byte)-20);
        var psionic = new byte[1378];
        psionic[0 * 8 + 3] = 1;
        psionic[3 * 8 + 3] = 0x41;
        psionic[5 * 8 + 3] = 0x82;
        world.PowerTable = ExecutablePowerTable.FromRecords(records).WithBlocks(null, psionic);
        var mask = new byte[10];
        mask[20 / 8] = 1 << (20 & 7);
        var list = new short[PsionicLists.FullLimit];

        Assert.Equal(1, new PsionicLists(world).CuringPowers(Member, 0xFF, 0xFF, list, mask));
        Assert.Equal(3, list[0]);
    }
}
