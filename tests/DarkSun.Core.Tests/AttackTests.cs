using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Tests;

/// <summary>Damage, the death queue bookkeeping, the attack list and the small attack rules, worked out by hand from the code of group B.</summary>
public sealed class AttackTests
{
    private const int CombatStride = 58;
    private const int CharacterStride = 71;
    private const int ItemStride = 21;
    private const int TemplateStride = 20;

    private sealed class Fixture
    {
        public byte[] Combat { get; } = new byte[8 * CombatStride];
        public byte[] Characters { get; } = new byte[4 * CharacterStride];
        public byte[] Items { get; } = new byte[8 * ItemStride];
        public byte[] Templates { get; } = new byte[(AttackResolver.UnarmedTemplateResidue + 1) * TemplateStride];
        public byte[] Catalog { get; } = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        public GameWorld World { get; }

        public Fixture()
        {
            var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
            var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [ItemStride, CombatStride, 25, CharacterStride, TemplateStride]),
                Catalog, [Items, Combat, new byte[25 * 4], Characters, Templates]);
            World = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(),
                new TriggerTable(8), new LoggedScriptWorld(_ => { }));
        }

        public void Combatant(int handle, int index, int hitPoints, int template = 0)
        {
            Catalog[handle * 3] = (byte)ObjectKind.Combatant;
            BinaryPrimitives.WriteInt16LittleEndian(Catalog.AsSpan(handle * 3 + 1), (short)index);
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(index * CombatStride), (short)hitPoints);
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(index * CombatStride + 6), (short)template);
            Combat[index * CombatStride + 28] = 1;
        }
    }

    [Theory]
    [InlineData(10, 4, 6, 1, false)]     // plain damage
    [InlineData(10, 10, 0, 3, false)]    // at least the hit points: unconscious
    [InlineData(10, 19, 0, 3, false)]    // below hit points + 10: still unconscious
    [InlineData(10, 20, 0, 5, true)]     // hit points + 10: dead
    [InlineData(10, 10000, 0, 8, true)]  // 10000: destroyed
    public void DamageMovesHitPointsAndStatus(int hitPoints, int damage, int expectedHitPoints, int expectedStatus, bool died)
    {
        var f = new Fixture();
        f.Combatant(2, 2, hitPoints, -7);
        Assert.Equal(died, f.World.Attacks.ApplyDamage(2, damage));
        Assert.Equal(expectedHitPoints, BinaryPrimitives.ReadInt16LittleEndian(f.Combat.AsSpan(2 * CombatStride)));
        Assert.Equal(expectedStatus, f.Combat[2 * CombatStride + 28]);
        Assert.Equal(1, f.World.CombatState.Acted[2]);
        // the story status of the template (id 7) follows the combat status
        Assert.Equal(expectedStatus, f.World.Statuses.Get(7));
        Assert.Equal(expectedStatus > 2 ? 1 : 0, f.World.CombatState.DeathCount);
    }

    [Fact]
    public void NoDamageNothingHappens()
    {
        var f = new Fixture();
        f.Combatant(2, 2, 10);
        Assert.False(f.World.Attacks.ApplyDamage(2, 0));
        Assert.False(f.World.Attacks.ApplyDamage(2, -5));
        Assert.Equal(10, BinaryPrimitives.ReadInt16LittleEndian(f.Combat.AsSpan(2 * CombatStride)));
        Assert.Equal(0, f.World.CombatState.Acted[2]);
    }

    [Fact]
    public void ADeadCombatantDropsThePlansThatNamedItAndEndsItsTurn()
    {
        var f = new Fixture();
        f.Combatant(2, 2, 5);
        f.Combatant(3, 3, 5);
        f.World.CombatState.Initiative[2] = 10;
        f.World.CombatState.ActionWords[2] = 3;
        f.World.CombatState.PlannedTarget[3] = 2;
        Assert.True(f.World.Attacks.ApplyDamage(2, 50));
        Assert.Equal(-1, f.World.CombatState.PlannedTarget[3]);
        Assert.Equal(CombatState.NoInitiative, f.World.CombatState.Initiative[2]);
        Assert.Equal(0, f.World.CombatState.ActionWords[2]);
        Assert.Equal(-1, f.World.Orders.HeaderKind(2));
    }

    [Fact]
    public void ItemsBreakOnlyWhenTheDamageExceedsTheirTemplate()
    {
        var f = new Fixture();
        f.Catalog[9 * 3] = (byte)ObjectKind.Item;
        BinaryPrimitives.WriteInt16LittleEndian(f.Catalog.AsSpan(9 * 3 + 1), 1);
        BinaryPrimitives.WriteInt16LittleEndian(f.Items.AsSpan(ItemStride + 10), 2);      // item 1 is of template 2
        BinaryPrimitives.WriteInt16LittleEndian(f.Templates.AsSpan(2 * TemplateStride + 6), 15);
        Assert.False(f.World.Attacks.ApplyDamage(9, 15));
        Assert.Equal(0, f.World.CombatState.DeathCount);
        Assert.True(f.World.Attacks.ApplyDamage(9, 16));
        Assert.Equal(9, f.World.CombatState.DeathQueue[0]);
    }

    [Fact]
    public void TheDeathQueueHoldsFortyTwo()
    {
        var f = new Fixture();
        for (var i = 0; i < 50; i++)
        {
            f.World.Attacks.Queue(i);
        }
        Assert.Equal(42, f.World.CombatState.DeathCount);
        Assert.Equal(41, f.World.CombatState.DeathQueue[41]);
    }

    [Theory]
    [InlineData(2, 4, 6)]
    [InlineData(6, 4, 2)]
    [InlineData(7, 1, 0)]
    [InlineData(0, 7, 7)]
    public void DirectionsAddModuloEight(int first, int second, int expected) => Assert.Equal(expected, AttackResolver.AddDirection(first, second));

    [Fact]
    public void TheWeaponSearchFindsHandsByRangeAndTheSlotClimbsToTheCombatant()
    {
        var f = new Fixture();
        // a combatant (entry 0) holding a melee weapon (range 1) and a bow (range 8) in weapon hands
        var list = new AttackList();
        void Entry(int e, int parent, int kind, int index, int property)
        {
            var at = e * 10;
            list.Bytes[at + 1] = (byte)parent;
            BinaryPrimitives.WriteInt16LittleEndian(list.Bytes.AsSpan(at + 2), (short)kind);
            BinaryPrimitives.WriteInt16LittleEndian(list.Bytes.AsSpan(at + 4), (short)index);
            BinaryPrimitives.WriteInt16LittleEndian(list.Bytes.AsSpan(at + 6), (short)property);
        }
        Entry(0, 3, 2, 0, 0);               // the count 3 is the first entry parent byte
        Entry(1, 0, 1, 1, 0x4E);
        Entry(2, 0, 1, 2, 0x4E);
        BinaryPrimitives.WriteInt16LittleEndian(f.Items.AsSpan(1 * ItemStride + 10), 1);
        BinaryPrimitives.WriteInt16LittleEndian(f.Items.AsSpan(2 * ItemStride + 10), 2);
        f.Templates[1 * TemplateStride + 10] = 1;
        f.Templates[2 * TemplateStride + 10] = 8;
        var records = new CombatRecords(f.World.Objects);
        Assert.Equal(0x4E, list.SlotProperty(2));
        Assert.Equal(1, list.NextWeapon(records, -2, 1, out var melee));
        Assert.Equal(1, melee);
        Assert.Equal(-1, list.NextWeapon(records, 1, 1, out _));      // no second melee weapon
        Assert.Equal(2, list.NextWeapon(records, -2, 5, out var ranged));
        Assert.Equal(1, ranged);
        Assert.Equal(-1, list.NextWeapon(records, -1, 1, out var none));
        Assert.Equal(0, none);
    }

    [Fact]
    public void AnUnarmedFirstPassReadsTheStaleTemplateOfAPartyAttack()
    {
        var f = new Fixture();
        var records = new CombatRecords(f.World.Objects);
        var thief = f.Characters.AsSpan(0, CharacterStride);
        BinaryPrimitives.WriteInt16LittleEndian(thief[CombatRecords.ClassFlags..], 0x400);
        BinaryPrimitives.WriteInt16LittleEndian(f.Templates.AsSpan(4), 0x14);                       // template 0: light
        BinaryPrimitives.WriteInt16LittleEndian(f.Templates.AsSpan(AttackResolver.UnarmedTemplateResidue * TemplateStride + 4), 0x29);
        Assert.Equal(0x5C, AttackResolver.UnarmedTemplateResidue);                                  // packet gpl049-residue-r1
        Assert.True(AttackResolver.Backstabs(records, thief, 1, 0));
        Assert.False(AttackResolver.Backstabs(records, thief, 1, AttackResolver.UnarmedTemplateResidue));
        Assert.False(AttackResolver.Backstabs(records, thief, 2, 0));                                // not melee
        BinaryPrimitives.WriteInt16LittleEndian(f.Templates.AsSpan(AttackResolver.UnarmedTemplateResidue * TemplateStride + 4), 0x28);
        Assert.True(AttackResolver.Backstabs(records, thief, 1, AttackResolver.UnarmedTemplateResidue));
        thief[CombatRecords.ClassFlags + 1] = 0;
        Assert.False(AttackResolver.Backstabs(records, thief, 1, 0));                                // not a thief
    }

    [Fact]
    public void AnItemTargetsStatusIsReadFromTheCombatPoolAndPastItIsNotStanding()
    {
        // issue #5: the attack loop reads the status of the combat record numbered by an item target's pool index; an item numbered past the pool
        // (a wheel in region 28, from a save of the original) threw instead of ending the attack
        var f = new Fixture();
        var records = new CombatRecords(f.World.Objects);
        f.Combatant(5, 3, 10);
        Assert.Equal((byte)CombatStatus.Okay, records.StatusAt(3));
        Assert.Equal(0, records.StatusAt(4));
        Assert.Equal(0, records.StatusAt(8));                                    // the fixture's pool holds 8 records
        Assert.Equal(0, records.StatusAt(500));
        Assert.Equal((byte)CombatStatus.Okay, records.StatusAt(3 + 65536 / 2));  // the offset is a 16-bit word: 58 * 32768 wraps to 0
    }

    [Fact]
    public void BrokenItemsAreResetToTheBrokenTemplate()
    {
        var f = new Fixture();
        f.Items[ItemStride + 20] = 3;
        f.World.Attacks.ResetItem(1);
        var item = f.Items.AsSpan(ItemStride, ItemStride);
        Assert.Equal(0x6B, BinaryPrimitives.ReadInt16LittleEndian(item[10..]));
        Assert.Equal(-1210, BinaryPrimitives.ReadInt16LittleEndian(item));
        Assert.Equal(0, item[20]);
        Assert.Equal(1, item[16]);
    }
}
