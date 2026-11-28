using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Tests;

/// <summary>
/// The spell level the spell screen starts on (overlay 191, sub_89184), from its symbolic assembly, on the small world of <see cref="AiPowerBookTests"/>: a
/// creature (handle 5) of class 2 at level 9 whose spell list holds the powers 10, 11 and 12. The original has no captured case for it.
/// </summary>
public sealed class FirstCastableLevelTests
{
    private const int CombatStride = 58;
    private const int CharacterStride = 71;
    private const int Creature = 5;
    private const int PowerBlockAt = 282512;
    private const int SlotRowsAt = 298948;
    private const int SlotLimitsAt = 298968;

    // the kind of spell class 2 casts (its class mask is 0xA: bit 1 shares the mask 2 with the kind)
    private const int Kind = 2;

    private static GameWorld World(int group11 = 1, int group12 = 2)
    {
        var combat = new byte[42 * CombatStride];
        var characters = new byte[20 * CharacterStride];
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var store = new ObjectStore(new ObjectLayout(Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray(),
            new byte[ObjectLayout.FieldCount], [21, CombatStride, 1, CharacterStride, 20]), catalog, [new byte[210], combat, null, characters, new byte[200]]);
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(8),
            new LoggedScriptWorld(_ => { }))
        {
            Map = new RegionGrid(new byte[RegionGrid.Cells]),
        };
        var image = new byte[300_000];
        // class 2 holds slot rows 3 and 4; row 3 is offset -1, parity 0, limit 9 (0x900), row 4 offset 5, parity 0, limit 3 (0x360)
        image[SlotRowsAt + 2] = 0x43;
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(SlotLimitsAt + 6), 0x900);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(SlotLimitsAt + 8), 0x360);
        // spell list 1: powers 10, 11 and 12; power 10 is level 1 of kind 1, power 11 of kind 2 at group11, power 12 of kind 2 at group12
        for (var slot = 0; slot < 7; slot++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(image.AsSpan(PowerBlockAt + 0x110 + 14 + slot * 2), slot < 3 ? (short)(10 + slot) : (short)-1);
        }
        (image[PowerBlockAt + 0x19C + 7 * 10], image[PowerBlockAt + 0x19D + 7 * 10]) = (1, 1);
        (image[PowerBlockAt + 0x19C + 7 * 11], image[PowerBlockAt + 0x19D + 7 * 11]) = ((byte)group11, 2);
        (image[PowerBlockAt + 0x19C + 7 * 12], image[PowerBlockAt + 0x19D + 7 * 12]) = ((byte)group12, 2);
        world.CombatAi.Tables = AiTables.FromExecutable(image);
        world.SpellLists.LoadTables(image);
        // the creature: class 2 at level 9, spell list 1, base hit points 20 and as many now, wisdom 14
        catalog[Creature * 3] = (byte)ObjectKind.Combatant;
        BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(Creature * 3 + 1), Creature);
        BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(Creature * CombatStride), 20);
        BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(Creature * CombatStride + 4), Creature);
        combat[Creature * CombatStride + 28] = 1;
        combat[Creature * CombatStride + 34 + 4] = 14;
        characters[Creature * CharacterStride + 33] = 2;
        characters[Creature * CharacterStride + 36] = 9;
        characters[Creature * CharacterStride + 62] = 1;
        BinaryPrimitives.WriteInt16LittleEndian(characters.AsSpan(Creature * CharacterStride + 8), 20);
        return world;
    }

    [Fact]
    public void TheFirstLevelAboveTheStartWithCastableSpellsAndSlotsIsFound()
    {
        var world = World();
        world.SpellScreens.CasterLevelOf = (_, _) => 40;

        // power 11 is the only castable spell of kind 2 at level 1; power 12 at level 2 is of kind 2 too
        Assert.Equal(1, world.SpellScreens.FirstCastableLevel(Creature, Kind, 0));
        Assert.Equal(2, world.SpellScreens.FirstCastableLevel(Creature, Kind, 1));
    }

    [Fact]
    public void ALevelWithNoCastableSpellOrNoSlotIsSkippedAndNoneGivesZero()
    {
        var world = World(group11: 3, group12: 3);
        world.SpellScreens.CasterLevelOf = (_, _) => 40;

        // both spells of kind 2 are at level 3
        Assert.Equal(3, world.SpellScreens.FirstCastableLevel(Creature, Kind, 0));
        Assert.Equal(3, world.SpellScreens.FirstCastableLevel(Creature, Kind, 2));
        Assert.Equal(0, world.SpellScreens.FirstCastableLevel(Creature, Kind, 3));
        // kind 1 shares nothing with the creature's class: no slots at any level
        Assert.Equal(0, world.SpellScreens.FirstCastableLevel(Creature, 1, 0));
    }

    [Fact]
    public void AStartAtTheLastLevelTriesNothingAndAByteThatWrapsCountsUpFromBelowZero()
    {
        var world = World();
        world.SpellScreens.CasterLevelOf = (_, _) => 40;

        Assert.Equal(0, world.SpellScreens.FirstCastableLevel(Creature, Kind, 0x16));
        // the level is a byte: 0x7F + 1 wraps to -128 and the count goes up; at -1 (0xFF, the lists' any-group value) every spell is castable and the slots exist
        Assert.Equal(-1, world.SpellScreens.FirstCastableLevel(Creature, Kind, 0x7F));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    [InlineData(40, 2)]
    public void WithoutUnlimitedSlotsTheLevelIsHeldToHalfTheCasterLevelRoundedUp(int casterLevel, int expected)
    {
        var world = World();
        world.SpellScreens.CasterLevelOf = (member, power) =>
        {
            // the kind 2 asks for power 0x45 (and the kind 1 for power 0)
            Assert.Equal((Creature, 0x45), (member, power));
            return casterLevel;
        };

        // the first castable level above 1 is 2 (power 12); the cap is (casterLevel + 1) / 2
        Assert.Equal(expected, world.SpellScreens.FirstCastableLevel(Creature, Kind, 1));
    }

    [Fact]
    public void TheCapIsNotAskedForWhenThePartyHasUnlimitedSlotsOrTheKindIsNeitherOneNorTwo()
    {
        var world = World();
        var asked = 0;
        world.SpellScreens.CasterLevelOf = (_, _) =>
        {
            asked++;
            return 0;
        };

        world.CombatAi.Book.PartyUnlimited = true;
        Assert.Equal(2, world.SpellScreens.FirstCastableLevel(Creature, Kind, 1));
        world.CombatAi.Book.PartyUnlimited = false;
        // the kind 3 shares bit 1 with the creature's class and bit 0 with power 10: its first castable level is 1, and nothing caps it
        Assert.Equal(1, world.SpellScreens.FirstCastableLevel(Creature, 3, 0));
        Assert.Equal(0, asked);
    }

    [Fact]
    public void TheCapUsesTheFirstKindPowerForKindOne()
    {
        var world = World();
        var powers = new List<int>();
        world.SpellScreens.CasterLevelOf = (_, power) =>
        {
            powers.Add(power);
            return 40;
        };

        world.SpellScreens.FirstCastableLevel(Creature, 1, 0);

        Assert.Equal([0], powers);
    }
}
