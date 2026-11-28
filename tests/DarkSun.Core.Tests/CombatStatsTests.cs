using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Tests;

/// <summary>Dice and the combat stat tables, worked out by hand from the matched C and the assembly of group B (no captured cases exist).</summary>
public sealed class CombatStatsTests
{
    private const int CombatStride = 58;
    private const int CharacterStride = 71;

    private static ObjectStore Store(out byte[] combat, out byte[] characters, out byte[] catalog)
    {
        combat = new byte[8 * CombatStride];
        characters = new byte[4 * CharacterStride];
        catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        return new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [21, CombatStride, 1, CharacterStride, 20]), catalog,
            [new byte[21 * 4], combat, null, characters, new byte[20 * 4]]);
    }

    [Fact]
    public void DiceSumTheRollsOfRandTimesSidesOverTheRange()
    {
        // rand() values 0, 0x4000, 0x7FFF of 6 sides give 1, 4, 6
        var draws = new Queue<int>([0, 0x4000, 0x7FFF]);
        Assert.Equal(1 + 4 + 6 + 2, Dice.Roll(draws.Dequeue, 3, 6, 2));
        Assert.Empty(draws);
        Assert.Equal(5, Dice.Roll(() => throw new InvalidOperationException(), 0, 6, 5));
        Assert.Equal(0, Dice.Roll(() => throw new InvalidOperationException(), 0, 6));
    }

    [Fact]
    public void SpeedClassAndInitiativeFollowTheConditionBits()
    {
        var c = new byte[10];
        Assert.Equal(CombatStats.Normal, CombatStats.SpeedClass(c));
        c[2] = 0x40;
        Assert.Equal(CombatStats.Hasted, CombatStats.SpeedClass(c));
        Assert.Equal(2, CombatStats.InitiativeModifier(c));
        c[5] = 0x80;
        Assert.Equal(CombatStats.Slowed, CombatStats.SpeedClass(c));
        Assert.Equal(0, CombatStats.InitiativeModifier(c));
        c[6] = 8;
        Assert.Equal(CombatStats.Fast, CombatStats.SpeedClass(c));
        c[4] = 4;
        Assert.Equal(CombatStats.Immobile, CombatStats.SpeedClass(c));
        c = new byte[10];
        c[1] = 1;
        Assert.Equal(-2, CombatStats.InitiativeModifier(c));
    }

    [Fact]
    public void AbilityBonusesReadTheTablesByScore()
    {
        var store = Store(out var combat, out _, out var catalog);
        catalog[0] = (byte)ObjectKind.Combatant;
        combat[34] = 18;     // strength
        combat[35] = 16;     // dexterity
        Assert.Equal(4, CombatStats.StrengthDamage(store, 0));
        Assert.Equal(2, CombatStats.StrengthHit(store, 0));
        Assert.Equal(1, CombatStats.DexterityReaction(store, 0));
        Assert.Equal(-2, CombatStats.DexterityDefence(store, 0));
        Assert.Equal(9, CombatStats.AbilityScore(store, 3, 0));      // a handle with no combatant answers 9
    }

    [Fact]
    public void SkillLevelsFollowTheClassSlots()
    {
        var store = Store(out var combat, out var characters, out var catalog);
        catalog[0] = (byte)ObjectKind.Combatant;
        combat[4] = 1;       // character record 1
        var at = CharacterStride;
        characters[at + 24] = 1;                    // human
        (characters[at + 33], characters[at + 34]) = (3, 7);
        (characters[at + 36], characters[at + 37]) = (5, 9);
        Assert.Equal(5, CombatStats.SkillLevel(store, 0, 3));
        Assert.Equal(0, CombatStats.SkillLevel(store, 0, 7));       // a human's second class counts only above the first level
        characters[at + 36] = 12;
        Assert.Equal(12, CombatStats.HighestLevel(store, 0));
        Assert.Equal(9, CombatStats.ClassLevel(store, 0, 7));
        Assert.Equal(1, CombatStats.ClassLevel(store, 0, 12));
        Assert.Equal(0, CombatStats.ClassLevel(store, 0, 99));
        Assert.Equal(1, CombatStats.PartySize(store));
    }

    [Fact]
    public void WeaponSizeModifiersApplyToUnenchantedLowClassWeapons()
    {
        var store = Store(out _, out _, out _);
        var template = store.Pool(ObjectKind.ItemTemplate)!;
        var items = store.Pool(ObjectKind.Item)!;
        template[8] = 2;                           // type 0: class 2
        Assert.Equal(-2, CombatStats.HitSizeModifier(store, 0, 0));
        Assert.Equal(-1, CombatStats.DamageSizeModifier(store, 0, 0));
        items[20] = 1;                             // an enchanted item gets none
        Assert.Equal(0, CombatStats.HitSizeModifier(store, 0, 0));
        items[20] = 0;
        template[8] = 0x80;                        // a negative class byte gets none
        Assert.Equal(0, CombatStats.HitSizeModifier(store, 0, 0));
        template[8] = 0;
        Assert.Equal(-3, CombatStats.HitSizeModifier(store, 0, 0));
        Assert.Equal(-2, CombatStats.DamageSizeModifier(store, 0, 0));
        Assert.Equal(0, CombatStats.HitSizeModifier(store, 0x270F, 0));
    }
}
