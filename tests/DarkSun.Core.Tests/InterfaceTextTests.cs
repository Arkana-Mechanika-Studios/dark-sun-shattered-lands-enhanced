using DarkSun.Core.World.Inventory;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>
/// The formatter and the bounded append of the interface routines' texts (sub_2D532's conversions they use, through PrintfFormatter; sub_2D2EB, BoundedText).
/// The original's formatter takes every conversion (%x included, PrintfFormatterTests), so nothing is refused.
/// </summary>
public sealed class GameTextTests
{
    [Fact]
    public void FormatsTheConversionsTheInterfaceUses()
    {
        Assert.Equal("2.5*1D8+3", PrintfFormatter.Format("%d%s*%dD%d%+d", 2, ".5", 1, 8, 3));
        Assert.Equal("+1 Test Blade", PrintfFormatter.Format("%+d %Fs", 1, "Test Blade"));
        Assert.Equal("-2 Dagger", PrintfFormatter.Format("%+d %Fs", -2, "Dagger"));
        Assert.Equal("Club+0", PrintfFormatter.Format("%Fs%+d", "Club", 0));
        Assert.Equal("250$", PrintfFormatter.Format("%u$", 250));
        Assert.Equal("100% sure", PrintfFormatter.Format("100%% sure"));
    }

    [Fact]
    public void IntegersAreSixteenBitInts()
    {
        Assert.Equal("4464", PrintfFormatter.Format("%d", 70000));
        Assert.Equal("-1", PrintfFormatter.Format("%d", 65535));
        Assert.Equal("65535", PrintfFormatter.Format("%u", -1));
    }

    [Fact]
    public void AppendKeepsTheWholeWithinTheLimitMinusOne()
    {
        Assert.Equal("ab", BoundedText.Append("a", "b", 5));
        Assert.Equal("abcd", BoundedText.Append("ab", "cdef", 5));
        Assert.Equal("abcd", BoundedText.Append("abcd", "x", 5));
        Assert.Equal("abcdef", BoundedText.Append("abcdef", "x", 5));
        Assert.Equal("abcd", BoundedText.Append("ab", "cd", 5));
        Assert.Equal("abc", BoundedText.Append(string.Empty, "abc", 4));
        Assert.Equal("abc", BoundedText.Append(string.Empty, "abcde", 4));
    }

    [Fact]
    public void ACStringEndsAtTheFirstZero()
    {
        Assert.Equal("Hi", GameText.CString([(byte)'H', (byte)'i', 0, (byte)'x']));
        Assert.Equal("Hi", GameText.CString([(byte)'H', (byte)'i']));
    }
}

/// <summary>The text of an attack's dice, from sub_7B7A1's formats.</summary>
public sealed class DiceTextTests
{
    private static string Text(int blows, int dice, int sides, int bonus) => DiceText.Format(new PartsWorld().World.InterfaceData!, blows, dice, sides, bonus);

    [Fact]
    public void AnAttackThatStrikesTwiceOrLessIsJustTheDice()
    {
        Assert.Equal("1D8", Text(2, 1, 8, 0));
        Assert.Equal("1D8", Text(0, 1, 8, 0));
        Assert.Equal("2D4+3", Text(1, 2, 4, 3));
        Assert.Equal("2D4-1", Text(2, 2, 4, -1));
    }

    [Fact]
    public void MoreThanTwoHalfBlowsGiveTheBlowsAndHalfTheCount()
    {

        Assert.Equal("1.5*1D8", Text(3, 1, 8, 0));
        Assert.Equal("2*1D8", Text(4, 1, 8, 0));
        Assert.Equal("2.5*1D8+3", Text(5, 1, 8, 3));
        Assert.Equal("3*2D6-2", Text(6, 2, 6, -2));
    }

    [Fact]
    public void TheBonusIsSixteenBitsAndTheBlowsAreSigned()
    {
        Assert.Equal("1D8", Text(2, 1, 8, 65536));
        Assert.Equal("1D8", Text(-5, 1, 8, 0));
    }
}

/// <summary>The class name colours, from sub_7BA19.</summary>
public sealed class ClassColoursTests
{
    [Theory]
    [InlineData(1, 0x27)]
    [InlineData(5, 0x27)]
    [InlineData(13, 0x27)]
    [InlineData(2, 0x40)]
    [InlineData(6, 0x40)]
    [InlineData(14, 0x40)]
    [InlineData(3, 0x4D)]
    [InlineData(7, 0x4D)]
    [InlineData(15, 0x4D)]
    [InlineData(4, 0x38)]
    [InlineData(8, 0x38)]
    [InlineData(16, 0x38)]
    public void TheIdsRepeatInGroupsOfFour(int classId, int color)
    {
        Assert.Equal(color, ClassColours.Of(classId, 0x99));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData(12)]
    [InlineData(17)]
    [InlineData(-1)]
    public void AnyOtherIdTakesTheTextColour(int classId)
    {
        Assert.Equal(0x99, ClassColours.Of(classId, 0x99));
    }

    [Fact]
    public void TheIdIsASignedSixteenBitInt()
    {
        Assert.Equal(0x27, ClassColours.Of(65537, 0x99));
    }
}

/// <summary>The condition display order, from sub_7AC30's switch.</summary>
public sealed class ConditionRankTests
{
    [Fact]
    public void EveryIdHasItsOwnRankFrom0To68()
    {
        var ranks = Enumerable.Range(0, ConditionRank.Count).Select(ConditionRank.Of).OrderBy(r => r).ToArray();
        Assert.Equal(Enumerable.Range(0, ConditionRank.Count), ranks);
    }

    [Fact]
    public void TheSwitchListsTheStrongestFirst()
    {
        Assert.Equal(68, ConditionRank.Of(35));
        Assert.Equal(67, ConditionRank.Of(8));
        Assert.Equal(66, ConditionRank.Of(12));
        Assert.Equal(65, ConditionRank.Of(1));
        Assert.Equal(3, ConditionRank.Of(66));
        Assert.Equal(2, ConditionRank.Of(14));
        Assert.Equal(1, ConditionRank.Of(15));
        Assert.Equal(0, ConditionRank.Of(0));
    }

    [Fact]
    public void AnIdOutsideTheSwitchHasRank0()
    {
        Assert.Equal(0, ConditionRank.Of(69));
        Assert.Equal(0, ConditionRank.Of(-1));
        Assert.Equal(0, ConditionRank.Of(1000));
    }
}
