using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>
/// The party's gaining of levels (overlay 197): sub_8EF25, sub_8F066 and sub_8F260, all symbolic assembly. The original has no captured case; the expectations are worked out from the code.
/// </summary>
public sealed class PartyLevelUpTests
{
    private const int CreationTablesAt = 0x3E140;
    private const int RaceTablesAt = 0x3E300;
    private const int CharacterStride = 71;
    private const int CombatStride = 58;

    private sealed class Rig
    {
        public Rig()
        {
            Parts = new PartsWorld();
            var exe = new byte[320_000];
            Exe = exe;
            // the class 3 uses the experience row 1 and the class 4 the row 2: 100 times the word of the level, 200 for level 1 and 400 for level 2
            exe[CreationTablesAt + 0xCA + 2 * 3] = 1;
            exe[CreationTablesAt + 0xCA + 2 * 4] = 2;
            Experience(1, 1, 2);
            Experience(1, 2, 4);
            Experience(2, 1, 6);
            Experience(2, 2, 8);
            for (var level = 3; level < 9; level++)
            {
                Experience(1, level, 60000);
                Experience(2, level, 60000);
            }
            Tables = CreationTables.FromExecutable(exe);
            Rules = new CharacterRules(Parts.World, Tables);
            Level = new PartyLevelUp(Parts.World, Rules, Tables, slot => Picked.Add($"spells {slot}"), slot => Picked.Add($"powers {slot}"));
            var text = new byte[ExecutableRig.DataSegment + 0x3600];
            void Put(int offset, string value) => Encoding.Latin1.GetBytes(value).CopyTo(text, ExecutableRig.DataSegment + offset);
            Put(0x30C2, "%Fs: level %d%s %Fs");
            Put(0x30E1, "%Fs!");
            Put(0x30D8, "th");
            Put(0x30DB, "rd");
            Put(0x30DE, "nd");
            Put(0x3300, "Fighter");
            Put(0x3310, "Priest");
            BinaryPrimitives.WriteUInt16LittleEndian(text.AsSpan(ExecutableRig.DataSegment + 0x11FC + 4 * 3), 0x3300);
            BinaryPrimitives.WriteUInt16LittleEndian(text.AsSpan(ExecutableRig.DataSegment + 0x11FC + 4 * 4), 0x3310);
            Parts.World.InterfaceData = PartsData.FromExecutable(text);
            Parts.World.CombatHost = Host;
            for (var member = 0; member < 4; member++)
            {
                Combat(member)[CombatRecords.Status] = 1;
                BinaryPrimitives.WriteInt16LittleEndian(Character(member)[0x10..], 1);
                Character(member)[0x18] = 2;
                Encoding.Latin1.GetBytes($"Member{member}").CopyTo(Combat(member)[0x28..]);
            }
        }

        public PartsWorld Parts { get; }

        public byte[] Exe { get; }

        public CreationTables Tables { get; }

        public CharacterRules Rules { get; }

        public PartyLevelUp Level { get; }

        public RecordingMenuHost Host { get; } = new();

        public List<string> Picked { get; } = [];

        public Span<byte> Character(int member) => Parts.Characters.AsSpan(member * CharacterStride, CharacterStride);

        public Span<byte> Combat(int member) => Parts.Combat.AsSpan(member * CombatStride, CombatStride);

        // a member with one class at a level and an experience
        public void Class(int member, int cls, int level, int experience, int slot = 0)
        {
            Character(member)[0x21 + slot] = (byte)cls;
            Character(member)[0x24 + slot] = (byte)level;
            Character(member)[0x3F + slot] = (byte)level;
            BinaryPrimitives.WriteInt32LittleEndian(Character(member), experience);
        }

        private void Experience(int row, int level, int value) =>
            BinaryPrimitives.WriteUInt16LittleEndian(Exe.AsSpan(RaceTablesAt + 0x27C + 0x28 * row + 2 * level), (ushort)value);
    }

    // ---- GainLevel (sub_8EF25)

    [Fact]
    public void TheLevelOfTheClassGoesUpAndSoDoesTheHighestLevel()
    {
        var rig = new Rig();
        rig.Class(0, 3, 2, 0);
        rig.Character(0)[0x3F] = 2;

        Assert.True(rig.Level.GainLevel(0, 3));

        Assert.Equal(3, rig.Character(0)[0x24]);
        Assert.Equal(3, rig.Character(0)[0x3F]);
    }

    [Fact]
    public void AHigherHighestLevelIsKept()
    {
        var rig = new Rig();
        rig.Class(0, 3, 2, 0);
        rig.Character(0)[0x3F] = 6;

        rig.Level.GainLevel(0, 3);

        Assert.Equal(3, rig.Character(0)[0x24]);
        Assert.Equal(6, rig.Character(0)[0x3F]);
    }

    [Fact]
    public void AClassTheMemberDoesNotHaveChangesNothing()
    {
        var rig = new Rig();
        rig.Class(0, 3, 2, 0);

        Assert.False(rig.Level.GainLevel(0, 4));

        Assert.Equal(2, rig.Character(0)[0x24]);
        Assert.Empty(rig.Picked);
    }

    [Fact]
    public void OnlyTheFirstSlotOfTheClassIsRaised()
    {
        var rig = new Rig();
        rig.Class(0, 3, 2, 0);
        rig.Class(0, 3, 5, 0, slot: 1);

        rig.Level.GainLevel(0, 3);

        Assert.Equal(3, rig.Character(0)[0x24]);
        Assert.Equal(5, rig.Character(0)[0x25]);
    }

    [Fact]
    public void ThePreserverClassGetsTheSpellPickerAndThePsionicClassThePowerPicker()
    {
        var rig = new Rig();
        rig.Class(2, 0xB, 1, 0);
        rig.Class(3, 0xC, 1, 0);

        rig.Level.GainLevel(2, 0xB);
        rig.Level.GainLevel(3, 0xC);

        Assert.Equal(["spells 2", "powers 3"], rig.Picked);
    }

    [Fact]
    public void TheToHitBaseIsWorkedOutAgainAndStoredInTheCombatRecord()
    {
        var rig = new Rig();
        rig.Class(0, 3, 1, 0);
        rig.Combat(0)[0x1F] = 0x55;

        rig.Level.GainLevel(0, 3);

        Assert.Equal((byte)rig.Rules.ToHitBase(0), rig.Combat(0)[0x1F]);
    }

    // ---- Advance (sub_8F066)

    [Fact]
    public void AMemberWhoseExperienceHasReachedTheNextLevelGainsItAndIsToldSo()
    {
        var rig = new Rig();
        rig.Class(0, 3, 1, 200);                                                  // level 1 -> 2 needs 100 * 2

        rig.Level.Advance(false);

        Assert.Equal(2, rig.Character(0)[0x24]);
        Assert.Equal(["message Member0: level 2nd Fighter"], rig.Host.Calls);
    }

    // orig: sub_8E922 reads the wisdom through DS:11A0, which is 0000:0000 after a load until a member screen opens: the native regeneration stages read the
    // interrupt vector table there, wisdom byte (+38) 0x39, so the bonus is the table's entry for 57 (PartyLevelUp.NullRecord), not the one for 0
    [Fact]
    public void BeforeAnyScreenTheWisdomBonusIsReadThroughTheNullPointer()
    {
        var rig = new Rig();
        rig.Exe[CreationTablesAt + 0x12C] = 50;                                    // the entry for wisdom 0
        rig.Exe[CreationTablesAt + 0x12C + 0x39] = 9;                              // the entry for wisdom 57
        rig.Class(0, 3, 1, 200);
        rig.Combat(0)[38] = 15;                                                    // the member's own wisdom opens the bonus
        Assert.True(rig.Parts.World.Screens.ActiveActor < 0);

        rig.Level.Advance(false);

        Assert.Equal(9 + (2 << 2), BinaryPrimitives.ReadInt16LittleEndian(rig.Character(0)[12..]));   // the bonus, then the highest level times 4
    }

    [Fact]
    public void AMemberWhoseExperienceIsShortGainsNothing()
    {
        var rig = new Rig();
        rig.Class(0, 3, 1, 199);

        rig.Level.Advance(false);

        Assert.Equal(1, rig.Character(0)[0x24]);
        Assert.Empty(rig.Host.Calls);
    }

    [Fact]
    public void WithoutTheForceFlagTheSameClassGainsAsManyLevelsAsTheExperienceAllows()
    {
        var rig = new Rig();
        rig.Class(0, 3, 1, 400);                                                  // 200 for level 2, 400 for level 3

        rig.Level.Advance(false);

        Assert.Equal(3, rig.Character(0)[0x24]);
        Assert.Equal(["message Member0: level 2nd Fighter", "message Member0: level 3rd Fighter"], rig.Host.Calls);
    }

    // orig: sub_8F066 exe 0x87AF6: a class short of its next level jumps to L_01CD (the next slot), it does not end the walk; the native recorded-session stage cr14-stage02-bout2
    // (event 226) shows a dwarf fighter/cleric whose fighter is short gaining its cleric level
    [Fact]
    public void AClassShortOfItsNextLevelDoesNotStopALaterClassFromGainingOne()
    {
        var rig = new Rig();
        rig.Class(0, 4, 1, 300);                                                  // 600 for level 2: short
        rig.Class(0, 3, 1, 300, slot: 1);                                         // 200 for level 2, 400 for level 3

        rig.Level.Advance(false);

        Assert.Equal(1, rig.Character(0)[0x24]);
        Assert.Equal(2, rig.Character(0)[0x25]);
        Assert.Equal(["message Member0: level 2nd Fighter"], rig.Host.Calls);
    }

    [Fact]
    public void TheForceFlagGivesOneLevelInEveryClassWhateverTheExperience()
    {
        var rig = new Rig();
        rig.Class(0, 3, 1, 0);
        rig.Class(0, 4, 2, 0, slot: 1);

        rig.Level.Advance(true);

        Assert.Equal(2, rig.Character(0)[0x24]);
        Assert.Equal(3, rig.Character(0)[0x25]);
        Assert.Equal(["message Member0: level 2nd Fighter", "message Member0: level 3rd Priest"], rig.Host.Calls);
    }

    [Fact]
    public void ALevelAboveTheThirdUsesTheHigherEnding()
    {
        var rig = new Rig();
        rig.Class(0, 3, 3, 0);

        rig.Level.Advance(true);

        Assert.Equal(["message Member0: level 4th Fighter"], rig.Host.Calls);
    }

    [Fact]
    public void ALevelNineClassGainsNoMore()
    {
        var rig = new Rig();
        rig.Class(0, 3, 9, 0);

        rig.Level.Advance(true);

        Assert.Equal(9, rig.Character(0)[0x24]);
        Assert.Empty(rig.Host.Calls);
    }

    [Fact]
    public void AHumanOnlyHasItsFirstClassLookedAt()
    {
        var rig = new Rig();
        rig.Class(0, 3, 1, 0);
        rig.Class(0, 4, 1, 0, slot: 1);
        rig.Character(0)[0x18] = 1;

        rig.Level.Advance(true);

        Assert.Equal(2, rig.Character(0)[0x24]);
        Assert.Equal(1, rig.Character(0)[0x25]);
    }

    [Fact]
    public void AMemberNotInConditionOrWithoutACharacterIsSkipped()
    {
        var rig = new Rig();
        rig.Class(0, 3, 1, 0);
        rig.Class(1, 3, 1, 0);
        rig.Combat(0)[28] = 3;
        BinaryPrimitives.WriteInt16LittleEndian(rig.Character(1)[0x10..], 0);

        rig.Level.Advance(true);

        Assert.Equal(1, rig.Character(0)[0x24]);
        Assert.Equal(1, rig.Character(1)[0x24]);
    }

    [Fact]
    public void AMessageLongerThanTwentyNineCharactersIsTheShortOne()
    {
        var rig = new Rig();
        rig.Class(0, 3, 1, 0);
        Encoding.Latin1.GetBytes("Abcdefghijklmnopq").CopyTo(rig.Combat(0)[0x28..]);

        rig.Level.Advance(true);

        Assert.Equal(["message Abcdefghijklmnopq!"], rig.Host.Calls);
    }

    [Fact]
    public void ThePreserverPickerRunsFromTheWalk()
    {
        var rig = new Rig();
        rig.Class(1, 0xB, 1, 0);

        rig.Level.Advance(true);

        Assert.Equal(["spells 1"], rig.Picked);
    }

    // ---- ForceLevels (sub_8F260)

    [Fact]
    public void ForcingEndsTheOpenDialogsAndGivesEveryMemberALevel()
    {
        var rig = new Rig();
        rig.Class(0, 3, 1, 0);
        rig.Class(2, 3, 4, 0);
        rig.Parts.World.TextWait = true;

        rig.Level.ForceLevels();

        Assert.False(rig.Parts.World.TextWait);
        Assert.Equal(2, rig.Character(0)[0x24]);
        Assert.Equal(5, rig.Character(2)[0x24]);
    }
}
