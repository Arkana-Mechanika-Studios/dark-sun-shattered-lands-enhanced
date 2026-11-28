using System.Buffers.Binary;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Tests;

/// <summary>
/// The spell lists of the spell screens (sub_67D61, sub_67E78, sub_67F02, sub_68546) and the cure filter that sits on them (sub_7F730 with sub_7F618), on a
/// small world whose spell records are made by hand. The expectations are worked out from the matched C and the disassembly; the original has no captured
/// case for them.
/// </summary>
public sealed class SpellListsTests
{
    private const int PowerBlockAt = 282512;
    private const int Records = 0x19C;
    private const int Member = 1;

    // spells 0..29: group 1 for 0..24, 2 for 25..29; kinds 1 for even spells and 2 for odd ones; spell n's name pointer is 0x100 + n
    private static ChampionRig Rig()
    {
        var rig = new ChampionRig();
        var image = new byte[300_000];
        for (var spell = 0; spell < 30; spell++)
        {
            var at = PowerBlockAt + Records + 7 * spell;
            image[at] = (byte)(spell < 25 ? 1 : 2);
            image[at + 1] = (byte)(spell % 2 == 0 ? 1 : 2);
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(at + 5), (ushort)(0x100 + spell));
        }
        rig.World.CombatAi.Tables = AiTables.FromExecutable(image);
        rig.World.SpellLists.LoadTables(image);
        return rig;
    }

    private static void Hold(ChampionRig rig, int member, params int[] spells)
    {
        foreach (var spell in spells)
        {
            rig.World.CombatAi.Book.PartyBytes[member * 0x8A + spell] = 0x11;
        }
    }

    [Fact]
    public void LearnableListsTheSpellsTheMemberDoesNotHoldInSpellOrder()
    {
        var rig = Rig();
        Hold(rig, Member, 1, 2, 4);
        var list = new short[0xAB];
        var count = rig.World.SpellLists.Learnable(Member, list, 3, 0xFF);
        // thirty spells have a kinds byte; three are held
        Assert.Equal(27, count);
        Assert.Equal([0, 3, 5, 6, 7], list[..5]);
        Assert.Equal(29, list[26]);
    }

    [Fact]
    public void LearnableFiltersByTheKindsBitsAndByTheGroup()
    {
        var rig = Rig();
        var list = new short[0xAB];
        // kind 2 is the odd spells; group 2 is spells 25..29
        Assert.Equal(15, rig.World.SpellLists.Learnable(Member, list, 2, 0xFF));
        var inGroup = new short[0x13];
        Assert.Equal(5, rig.World.SpellLists.Learnable(Member, inGroup, 3, 2));
        Assert.Equal([25, 26, 27, 28, 29], inGroup[..5]);
        Assert.Equal(0, rig.World.SpellLists.Learnable(Member, list, 4, 0xFF));
    }

    [Fact]
    public void ALearnableListWithAGroupStopsAtNineteenAndReturnsTheLimit()
    {
        var rig = Rig();
        var list = new short[0x13];
        // group 1 holds 25 spells: the twentieth match finds the buffer full
        Assert.Equal(0x13, rig.World.SpellLists.Learnable(Member, list, 3, 1));
        Assert.Equal(18, list[18]);
        // without a buffer the raw count comes back, not limited
        Assert.Equal(25, rig.World.SpellLists.LearnableCount(Member, 3, 1));
        Assert.Equal(30, rig.World.SpellLists.LearnableCount(Member, 3, 0xFF));
    }

    [Fact]
    public void ABufferShorterThanTheLimitIsRefused()
    {
        var rig = Rig();
        Assert.Throws<ArgumentException>(() => rig.World.SpellLists.Learnable(Member, new short[0x13], 3, 0xFF));
        Assert.Throws<ArgumentException>(() => rig.World.SpellLists.Castable(Member, new short[0x12], 3, 1));
    }

    [Fact]
    public void CastableListsTheSpellsTheMemberHoldsThatKindsAndGroupSelect()
    {
        var rig = Rig();
        Hold(rig, Member, 1, 2, 4, 26);
        var list = new short[0xAB];
        Assert.Equal(4, rig.World.SpellLists.Castable(Member, list, 3, 0xFF));
        Assert.Equal([1, 2, 4, 26], list[..4]);
        var inGroup = new short[0x13];
        Assert.Equal(1, rig.World.SpellLists.Castable(Member, inGroup, 3, 2));
        Assert.Equal(26, inGroup[0]);
        Assert.Equal(3, rig.World.SpellLists.Castable(Member, list, 1, 0xFF));
        Assert.Equal(4, rig.World.SpellLists.CastableCount(Member, 3, 0xFF));
    }

    [Fact]
    public void CastableUsesTheRegionRuleOfPowerFortyNine()
    {
        var rig = Rig();
        var image = new byte[300_000];
        var at = PowerBlockAt + Records + 7 * 0x49;
        image[at] = 1;
        image[at + 1] = 1;
        rig.World.CombatAi.Tables = AiTables.FromExecutable(image);
        Hold(rig, Member, 0x49);
        rig.World.Registers.RegionContext = 5;
        Assert.Equal(1, rig.World.SpellLists.CastableCount(Member, 1, 0xFF));
        rig.World.Registers.RegionContext = 0x2C;
        Assert.Equal(0, rig.World.SpellLists.CastableCount(Member, 1, 0xFF));
    }

    [Fact]
    public void CastingGivesTheUsableListOfAMemberWhoMaySpeak()
    {
        var rig = Rig();
        Hold(rig, Member, 3, 6, 25);
        var list = new short[SpellLists.SpellCount];
        Assert.Equal(3, rig.World.SpellLists.Casting(Member, list, 3, 0xFF));
        Assert.Equal([3, 6, 25], list[..3]);
        Assert.Equal(1, rig.World.SpellLists.Casting(Member, list, 3, 2));
        Assert.Equal(3, rig.World.SpellLists.CastingCount(Member, 3, 0xFF));
    }

    [Fact]
    public void CastingGivesNothingWhileAConditionForbidsSpells()
    {
        var rig = Rig();
        Hold(rig, Member, 3, 6);
        // effect kind 34 is byte 4 bit 2 of the conditions: the member is held and cannot cast
        rig.Table.Open(0);
        rig.Table.Write(0, Member, 0, 0, 34, 0, 0, 0);
        var list = new short[SpellLists.SpellCount];
        Assert.Equal(0, rig.World.SpellLists.Casting(Member, list, 3, 0xFF));
        Assert.Equal(0, rig.World.SpellLists.CastingCount(Member, 3, 0xFF));
    }

    [Fact]
    public void ANamePointerIsTheWordOfTheSpellRecord()
    {
        var rig = Rig();
        Assert.Equal(0x100, rig.World.SpellLists.NamePointer(0));
        Assert.Equal(0x109, rig.World.SpellLists.NamePointer(9));
        // a spell without a name word reads 0; a number outside the table gives the null pointer
        Assert.Equal(0, rig.World.SpellLists.NamePointer(0x30));
        Assert.Equal(0, rig.World.SpellLists.NamePointer(SpellLists.SpellCount));
        Assert.Equal(0, rig.World.SpellLists.NamePointer(-1));
    }

    [Fact]
    public void TheCureFilterKeepsTheSpellsThatTakeAwayAConditionOfTheMask()
    {
        var rig = Rig();
        Hold(rig, Member, 3, 6, 8);
        // powers 3 and 8 remove effect kind 9 (condition -9) and 6 removes kind 40
        rig.Descriptors[3 * 32 + 25] = unchecked((byte)-9);
        rig.Descriptors[6 * 32 + 25] = unchecked((byte)-40);
        rig.Descriptors[8 * 32 + 25] = unchecked((byte)-9);
        rig.World.PowerTable = ExecutablePowerTable.FromRecords(rig.Descriptors);
        var conditions = new byte[ActorConditions.Size];
        conditions[1] |= 1 << 1;
        var output = new short[SpellLists.SpellCount];
        var kept = rig.World.PowerLists.CuringSpells(Member, output, 3, 0xFF, conditions);
        Assert.Equal(2, kept);
        Assert.Equal([3, 8], output[..2]);
        conditions[5] |= 1;
        Assert.Equal(3, rig.World.PowerLists.CuringSpells(Member, output, 3, 0xFF, conditions));
    }
}
