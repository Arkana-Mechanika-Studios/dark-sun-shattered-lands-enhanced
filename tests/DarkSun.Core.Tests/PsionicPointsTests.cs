using System.Buffers.Binary;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>
/// The psionic points of a party member after a level gain (sub_8E922), on a small world with hand-made creation tables. The expectations are worked
/// out from the matched C and the disassembly; the original has no captured case for it.
/// </summary>
public sealed class PsionicPointsTests
{
    // the creation tables' segment 38D4 is at exe 0x3E140
    private const int Tables = 0x3E140;
    private const int Constitution = 36;
    private const int Intelligence = 37;
    private const int Wisdom = 38;
    private const int Member = 0;

    private static (ChampionRig Rig, CharacterRules Rules, byte[] Exe) Make()
    {
        var rig = new ChampionRig();
        var exe = new byte[0x50000];
        // the tables: constitution 16 gives 3, intelligence 15 gives 2, wisdom 17 gives 4 and in the fourth table 5
        exe[Tables + 0x11C + 16] = 3;
        exe[Tables + 0x124 + 15] = 2;
        exe[Tables + 0x12C + 17] = 4;
        exe[Tables + 0x134 + 17] = 5;
        rig.Creature(Member, 100, 100);
        BinaryPrimitives.WriteInt16LittleEndian(rig.Combat.AsSpan(Member * ChampionRig.CombatStride + 4), (short)Member);
        return (rig, new CharacterRules(rig.World, CreationTables.FromExecutable(exe)), exe);
    }

    private static Span<byte> Combat(ChampionRig rig) => rig.Combat.AsSpan(Member * ChampionRig.CombatStride, ChampionRig.CombatStride);

    private static Span<byte> Character(ChampionRig rig) => rig.Characters.AsSpan(Member * ChampionRig.CharacterStride, ChampionRig.CharacterStride);

    private static short Word(Span<byte> record, int at) => BinaryPrimitives.ReadInt16LittleEndian(record[at..]);

    private static void Scores(ChampionRig rig, sbyte constitution, sbyte intelligence, sbyte wisdom)
    {
        Combat(rig)[Constitution] = (byte)constitution;
        Combat(rig)[Intelligence] = (byte)intelligence;
        Combat(rig)[Wisdom] = (byte)wisdom;
    }

    [Fact]
    public void ThePointsAreTheTablesBytesAndFourTimesTheHighestLevel()
    {
        var (rig, rules, _) = Make();
        Scores(rig, 16, 15, 17);
        Character(rig)[24] = 1;
        Character(rig)[33] = 1;
        Character(rig)[36] = 5;
        BinaryPrimitives.WriteInt16LittleEndian(Character(rig)[12..], 10);
        BinaryPrimitives.WriteInt16LittleEndian(Combat(rig)[2..], 6);
        rules.RaisePsionicPoints(Member, Combat(rig));
        // 3 + 2 + 4 + 4 * 5 = 29: the maximum rises from 10 and the current points by the 19 more
        Assert.Equal(29, Word(Character(rig), 12));
        Assert.Equal(25, Word(Combat(rig), 2));
    }

    [Fact]
    public void AScoreBelowFifteenAddsNothing()
    {
        var (rig, rules, _) = Make();
        Scores(rig, 14, 14, 14);
        Character(rig)[24] = 1;
        Character(rig)[33] = 1;
        Character(rig)[36] = 3;
        rules.RaisePsionicPoints(Member, Combat(rig));
        Assert.Equal(12, Word(Character(rig), 12));
        Assert.Equal(12, Word(Combat(rig), 2));
    }

    [Fact]
    public void AMaximumThatIsAlreadyEnoughIsLeftAlone()
    {
        var (rig, rules, _) = Make();
        Scores(rig, 16, 14, 14);
        Character(rig)[24] = 1;
        Character(rig)[33] = 1;
        Character(rig)[36] = 2;
        BinaryPrimitives.WriteInt16LittleEndian(Character(rig)[12..], 11);
        BinaryPrimitives.WriteInt16LittleEndian(Combat(rig)[2..], 4);
        rules.RaisePsionicPoints(Member, Combat(rig));
        // 3 + 8 = 11 is not above the maximum of 11
        Assert.Equal(11, Word(Character(rig), 12));
        Assert.Equal(4, Word(Combat(rig), 2));
    }

    [Fact]
    public void APsionicistGetsTenAPointPerLevelAboveTheFirstAndTheWisdomBonus()
    {
        var (rig, rules, _) = Make();
        Scores(rig, 14, 14, 17);
        Character(rig)[24] = 2;
        Character(rig)[33] = 12;
        Character(rig)[36] = 4;
        rules.RaisePsionicPoints(Member, Combat(rig));
        // 4 (wisdom 17) + 3 * 10 + 5 * 3 = 49
        Assert.Equal(49, Word(Character(rig), 12));
        Assert.Equal(49, Word(Combat(rig), 2));
    }

    [Fact]
    public void ThirdTableByteIsReadFromTheActiveRecordNotFromTheMember()
    {
        var (rig, rules, _) = Make();
        Scores(rig, 14, 14, 17);
        Character(rig)[24] = 1;
        Character(rig)[33] = 1;
        Character(rig)[36] = 1;
        var active = new byte[ChampionRig.CombatStride];
        active[Wisdom] = 15;
        // the member's wisdom of 17 passes the test of 15 or more, but the byte added is the table's for the active record's 15 (zero here)
        rules.RaisePsionicPoints(Member, active);
        Assert.Equal(4, Word(Character(rig), 12));
        active[Wisdom] = 17;
        BinaryPrimitives.WriteInt16LittleEndian(Character(rig)[12..], 0);
        rules.RaisePsionicPoints(Member, active);
        Assert.Equal(8, Word(Character(rig), 12));
    }
}
