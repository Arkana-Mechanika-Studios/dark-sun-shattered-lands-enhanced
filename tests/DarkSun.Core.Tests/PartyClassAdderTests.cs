using System.Buffers.Binary;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.Tests;

/// <summary>The rule that gives a party member a class (src/DarkSun.Core/World/PartyScreens/PartyClassAdder.cs): sub_8E430 from its assembly. The original has no captured case.</summary>
public sealed class PartyClassAdderTests
{
    private const int PowerBlock = 282512;
    private const int PowerRecordsAt = 0x19C;

    private sealed class Rig
    {
        public Rig()
        {
            World = new PartsWorld();
            World.World.Resolver.FreeLists.Push(401, CatalogList.Reserved);
            World.World.Resolver.FreeLists.Push(400, CatalogList.Reserved);
            foreach (var handle in new[] { 72, 71, 70 })
            {
                World.World.Resolver.FreeLists.Push(handle, CatalogList.Actors);
            }
            Tables = CreationTables.FromExecutable(new byte[320_000]);
            Rules = new CharacterRules(World.World, Tables);
            Memory = new SpellMemory(World.World);
            Exe = new byte[PowerBlock + 1378];
            Memory.LoadTables(Exe);
            Equipment = new StartingEquipment(World.World, Tables, (handle, template, priority) =>
            {
                Made.Add((handle, template, priority));
                return 1;
            });
            Adder = new PartyClassAdder(Rules, Memory, new StartingEquipmentPass(World.World, Equipment));
            var character = Rules.Character(0);
            character[24] = 1;                                                      // a human: one class counts
            character[33] = 2;
            character[34] = 3;
            character[36] = 5;
            character[37] = 4;
            character[63] = 5;
            character[64] = 4;
            BinaryPrimitives.WriteInt16LittleEndian(character[10..], 20);          // the hit points earned
            BinaryPrimitives.WriteInt32LittleEndian(character, 1234);
            BinaryPrimitives.WriteInt32LittleEndian(character[4..], 5678);
        }

        public PartsWorld World { get; }

        public CreationTables Tables { get; }

        public CharacterRules Rules { get; }

        public SpellMemory Memory { get; }

        public byte[] Exe { get; }

        public StartingEquipment Equipment { get; }

        public PartyClassAdder Adder { get; }

        public List<(int Handle, int Template, int Priority)> Made { get; } = [];

        public Span<byte> Character => Rules.Character(0);
    }

    [Fact]
    public void TheClassesLevelsAndHighestLevelsMoveDownOneAndTheNewClassTakesTheFirstPlace()
    {
        var rig = new Rig();
        rig.Adder.AddClass(0, 4);
        var character = rig.Character;
        Assert.Equal([4, 2, 3], character.Slice(33, 3).ToArray());
        Assert.Equal([1, 5, 4], character.Slice(36, 3).ToArray());
        Assert.Equal([1, 5, 4], character.Slice(63, 3).ToArray());
    }

    [Fact]
    public void TheOldThirdClassIsLost()
    {
        var rig = new Rig();
        rig.Character[35] = 9;
        rig.Character[38] = 7;
        rig.Character[65] = 6;
        rig.Adder.AddClass(0, 4);
        Assert.Equal([4, 2, 3], rig.Character.Slice(33, 3).ToArray());
        Assert.Equal([1, 5, 4], rig.Character.Slice(36, 3).ToArray());
        Assert.Equal([1, 5, 4], rig.Character.Slice(63, 3).ToArray());
    }

    [Fact]
    public void TheExperienceIsClearedAndTheRulesAreWorkedOutAgain()
    {
        var rig = new Rig();
        rig.Adder.AddClass(0, 4);
        var character = rig.Character;
        Assert.Equal(0, BinaryPrimitives.ReadInt32LittleEndian(character));
        Assert.Equal(0, BinaryPrimitives.ReadInt32LittleEndian(character[4..]));
        // the earned 20 hit points over the levels 1 + 5 + 4 and the highest levels 1 + 5 + 4, one class counting
        Assert.Equal((short)20, BinaryPrimitives.ReadInt16LittleEndian(character[8..]));
        Assert.Equal(2, character[42]);                                 // the hit dice with no second-group level
        Assert.Equal(2, character[43]);
        Assert.Equal(20, rig.Rules.Combat(0)[0x1F]);                   // the to-hit base with all-zero tables
        Assert.Equal(0, character[55]);                                 // the saving throws were cut down from 99
    }

    [Fact]
    public void ThePsionicClassSetsThreeSphereWordsOfTheMembersRowOnly()
    {
        var rig = new Rig();
        rig.Memory.Spheres[8] = 9;
        rig.Adder.AddClass(0, 12);
        Assert.Equal([1, 0, 1, 0, 1, 0, 0], rig.Memory.Spheres[..7]);
        Assert.Equal(9, rig.Memory.Spheres[8]);
        rig.Memory.Spheres.AsSpan(0, 7).Clear();
        rig.Adder.AddClass(0, 3);
        Assert.Equal(new byte[7], rig.Memory.Spheres[..7]);
    }

    [Fact]
    public void ThePreserverGetsTheFirstLevelArcaneSpellsAndLosesTheOthers()
    {
        var rig = new Rig();
        rig.Memory.SetSpellByte(0, 0x10, 0xFF);
        rig.Memory.SetSpellByte(0, 8, 0x20);
        rig.Memory.SetSpellByte(0, 0x45, 0x33);
        rig.Adder.AddClass(0, 11);
        Assert.Equal(0, rig.Memory.SpellByte(0, 0x10));
        Assert.Equal(1, rig.Memory.SpellByte(0, 7));
        Assert.Equal(1, rig.Memory.SpellByte(0, 8));
        Assert.Equal(0x33, rig.Memory.SpellByte(0, 0x45));              // the priest spells are not touched
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(1, true)]
    [InlineData(8, true)]
    [InlineData(13, true)]
    [InlineData(16, true)]
    [InlineData(9, false)]
    [InlineData(10, false)]
    [InlineData(17, false)]
    public void ThePriestClassesHoldTheSpellsWhoseMaskHasTheirBit(int cls, bool priest)
    {
        var rig = new Rig();
        // the spell 0x50 belongs to the classes with the bit class + 1 of its mask (the dword at 7 * spell + 1 of the power records)
        BinaryPrimitives.WriteUInt32LittleEndian(rig.Exe.AsSpan(PowerBlock + PowerRecordsAt + 1 + 7 * 0x50), 1u << ((cls + 1) & 31));
        rig.Memory.LoadTables(rig.Exe);
        rig.Memory.SetSpellByte(0, 0x50, 0);
        rig.Memory.SetSpellByte(0, 0x51, 0xAA);
        rig.Memory.SetSpellByte(0, 0x10, 0xFF);
        rig.Adder.AddClass(0, cls);
        Assert.Equal(priest ? 1 : 0, rig.Memory.SpellByte(0, 0x50));
        Assert.Equal(priest ? 0 : 0xAA, rig.Memory.SpellByte(0, 0x51));
        Assert.Equal(0xFF, rig.Memory.SpellByte(0, 0x10));              // the arcane spells are not touched
    }

    [Fact]
    public void TheEquipmentPassRunsForTheMember()
    {
        var rig = new Rig();
        rig.Adder.AddClass(0, 4);
        Assert.NotEmpty(rig.Made);
    }
}
