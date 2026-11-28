using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>
/// Which list a member's spell and psionic screen shows (sub_7B052, symbolic assembly), over the world of <see cref="FirstCastableLevelTests"/> with the
/// creature as party slot 1 in a party that casts without limit: the spells are power 10 (kind 1), power 11 and power 12 (kind 2), each of the level its group
/// byte says, so the first castable level above 0 is 1 for both kinds and the one above 1 is 2 for kind 2. The original has no captured case for it.
/// </summary>
public sealed class SpellScreenTabsTests
{
    private const int Slot = 1;
    private const int CombatStride = 58;
    private const int CharacterStride = 71;
    private const int PowerBlockAt = 282512;
    private const int SlotRowsAt = 298948;
    private const int SlotLimitsAt = 298968;
    private const byte None = SpellScreenState.NoList;
    private const byte Priest = SpellScreenState.PriestSpells;
    private const byte Wizard = SpellScreenState.WizardSpells;
    private const byte Psionic = SpellScreenState.PsionicPowers;

    private static GameWorld World(bool present = true, int group10 = 1, int group11 = 1, int group12 = 2)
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
        image[SlotRowsAt + 2] = 0x43;
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(SlotLimitsAt + 6), 0x900);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(SlotLimitsAt + 8), 0x360);
        for (var slot = 0; slot < 7; slot++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(image.AsSpan(PowerBlockAt + 0x110 + 14 + slot * 2), slot < 3 ? (short)(10 + slot) : (short)-1);
        }
        (image[PowerBlockAt + 0x19C + 7 * 10], image[PowerBlockAt + 0x19D + 7 * 10]) = ((byte)group10, 1);
        (image[PowerBlockAt + 0x19C + 7 * 11], image[PowerBlockAt + 0x19D + 7 * 11]) = ((byte)group11, 2);
        (image[PowerBlockAt + 0x19C + 7 * 12], image[PowerBlockAt + 0x19D + 7 * 12]) = ((byte)group12, 2);
        world.CombatAi.Tables = AiTables.FromExecutable(image);
        world.SpellLists.LoadTables(image);
        catalog[Slot * 3] = (byte)ObjectKind.Combatant;
        BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(Slot * 3 + 1), Slot);
        BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(Slot * CombatStride), 20);
        BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(Slot * CombatStride + 4), Slot);
        combat[Slot * CombatStride + 28] = 1;
        combat[Slot * CombatStride + 34 + 4] = 14;
        characters[Slot * CharacterStride + 33] = 2;
        characters[Slot * CharacterStride + 36] = 9;
        characters[Slot * CharacterStride + 62] = 1;
        BinaryPrimitives.WriteInt16LittleEndian(characters.AsSpan(Slot * CharacterStride + 8), 20);
        BinaryPrimitives.WriteInt16LittleEndian(characters.AsSpan(Slot * CharacterStride + 16), (short)(present ? 1 : 0));
        world.CombatAi.Book.PartyUnlimited = true;
        world.Inventory.State.SelectedActor = Slot;
        return world;
    }

    private static void SphereWord(GameWorld world, int group, int value) =>
        BinaryPrimitives.WriteInt16LittleEndian(world.Spells.Spheres.AsSpan(Slot * 7 + group * 2), (short)value);

    private static SpellScreenState Validate(GameWorld world, byte kind, int priest, int wizard, byte group)
    {
        var state = world.SpellScreenState;
        state.Kind[Slot] = kind;
        state.PriestLevel[Slot] = (byte)priest;
        state.WizardLevel[Slot] = (byte)wizard;
        state.PowerGroup[Slot] = group;
        new SpellScreenTabs(world).Validate(Slot);
        return state;
    }

    private static (byte Kind, byte Priest, byte Wizard, byte Group) Shown(SpellScreenState state) =>
        (state.Kind[Slot], state.PriestLevel[Slot], state.WizardLevel[Slot], state.PowerGroup[Slot]);

    private const byte NoGroup = CastGroups.NoGroup;

    [Fact]
    public void AMemberWithACharacterAndNoListTakesTheFirstLevelsAndTheFirstListWithSomething()
    {
        var state = Validate(World(), None, 5, 5, 0x22);

        Assert.Equal((Priest, 1, 1, NoGroup), Shown(state));       // the first castable levels; the member knows no power; the priest list comes first
    }

    [Fact]
    public void AWizardListIsTakenWhenThePriestLevelIsZero()
    {
        Assert.Equal((Wizard, 0, 1, NoGroup), Shown(Validate(World(group10: 0), None, 5, 5, 0x22)));
    }

    [Fact]
    public void APsionicListIsTakenWhenNoSpellLevelIsLeft()
    {
        var world = World(group10: 0, group11: 0, group12: 0);
        PartyScreenRulesTests.Know(world, Slot, 3);                // power 3 has a zero group byte: group 0 (no power table: every power is of group 0)

        Assert.Equal((Psionic, 0, 0, 0), Shown(Validate(world, None, 5, 5, 0x22)));
    }

    [Fact]
    public void NoListStaysNoListWhenNothingIsLeft()
    {
        Assert.Equal((None, 0, 0, NoGroup), Shown(Validate(World(group10: 0, group11: 0, group12: 0), None, 5, 5, 0x22)));
    }

    [Fact]
    public void TheGroupOfTheListIsAskedOfTheSelectedMemberNotOfTheSlot()
    {
        var world = World(group10: 0, group11: 0, group12: 0);
        PartyScreenRulesTests.Know(world, 2, 3);
        world.Inventory.State.SelectedActor = 2;

        Assert.Equal((Psionic, 0, 0, 0), Shown(Validate(world, None, 0, 0, NoGroup)));
        world.Inventory.State.SelectedActor = 3;
        Assert.Equal((None, 0, 0, NoGroup), Shown(Validate(world, None, 0, 0, NoGroup)));
    }

    [Fact]
    public void AMemberWithNoCharacterAndNoListIsZeroedAndReset()
    {
        Assert.Equal((None, 0, 0, NoGroup), Shown(Validate(World(present: false), None, 3, 4, 1)));
    }

    [Fact]
    public void AMemberWithNoCharacterLosesItsListButKeepsItsLevels()
    {
        Assert.Equal((None, 3, 4, NoGroup), Shown(Validate(World(present: false), Wizard, 3, 4, 1)));
    }

    [Theory]
    [InlineData(1, 1)]       // the first castable level above 0 is 1
    [InlineData(2, 2)]       // the first castable level above 1 is 2
    [InlineData(3, 1)]       // nothing above 2: the level found is 0, so the level is the first one, 1
    [InlineData(0, 1)]       // the level before is the byte 0xFF, which starts at level 0: the level found is 1
    [InlineData(0xFF, 0xFF)] // -1 is the lists' every-level value: every spell is castable at it, and the level found below it is -1
    public void AWizardLevelIsKeptWhenItIsTheOneFoundBelowItAndElseTheFirstLevel(int level, int expected)
    {
        var state = Validate(World(), Wizard, 0, level, NoGroup);

        Assert.Equal(expected, state.WizardLevel[Slot]);
        Assert.Equal(Wizard, state.Kind[Slot]);
    }

    [Fact]
    public void APriestLevelThatIsNotTheOneFoundBecomesTheFirstLevel()
    {
        var state = Validate(World(), Priest, 4, 1, NoGroup);

        Assert.Equal((Priest, 1, 1, NoGroup), Shown(state));
    }

    [Fact]
    public void AnEmptyPriestListMovesOnToTheWizardList()
    {
        // no priest spell: the level found for 0 is 0, which is kept, and the priest list has nothing to show
        Assert.Equal((Wizard, 0, 1, NoGroup), Shown(Validate(World(group10: 0), Priest, 0, 1, NoGroup)));
    }

    [Fact]
    public void APowerGroupWithASphereWordIsKept()
    {
        var world = World();
        SphereWord(world, 1, 1);
        SphereWord(world, 2, 1);

        Assert.Equal((Psionic, 1, 1, 1), Shown(Validate(world, Psionic, 1, 1, 1)));
    }

    [Fact]
    public void APowerGroupWithoutASphereWordBecomesTheLastGroupThatHasOne()
    {
        var world = World();
        SphereWord(world, 0, 1);
        SphereWord(world, 1, 1);

        Assert.Equal((Psionic, 1, 1, 1), Shown(Validate(world, Psionic, 1, 1, 2)));       // the loop keeps the last group with a word
    }

    [Fact]
    public void NoGroupBecomesTheLastGroupThatHasASphereWord()
    {
        var world = World();
        SphereWord(world, 0, 1);

        Assert.Equal((Psionic, 1, 1, 0), Shown(Validate(world, Psionic, 1, 1, NoGroup)));
    }

    [Fact]
    public void AMemberWithNoSphereWordHasNoGroupAndAPsionicListFallsBackToTheSpellLists()
    {
        Assert.Equal((Priest, 1, 1, NoGroup), Shown(Validate(World(), Psionic, 1, 1, 0)));
        Assert.Equal((Wizard, 0, 1, NoGroup), Shown(Validate(World(group10: 0), Psionic, 0, 1, 0)));
    }

    [Fact]
    public void WhenNothingIsLeftTheListIsNoneAndTheGroupNone()
    {
        var world = World(group10: 0, group11: 0, group12: 0);

        Assert.Equal((None, 0, 0, NoGroup), Shown(Validate(world, Wizard, 0, 1, NoGroup)));
    }

    [Fact]
    public void AListOfAnotherKindThanOneToThreeIsLeftAlone()
    {
        Assert.Equal((4, 0, 0, NoGroup), Shown(Validate(World(group10: 0, group11: 0, group12: 0), 4, 0, 0, NoGroup)));
    }
}
