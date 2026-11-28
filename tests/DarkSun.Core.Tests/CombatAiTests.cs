using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Tests;

/// <summary>
/// The combat AI's helpers on a small synthetic world: the weapon score and choice (sub_61630, sub_61532), the power helpers
/// (sub_64718, sub_64787, sub_647BF, sub_64A6D, sub_647D9, sub_64AB3, sub_64C4F, sub_64CDE) and the target cycling (sub_64D88). The
/// expectations are worked out by hand from the matched C; the original has no captured case for them.
/// </summary>
public sealed class CombatAiTests
{
    private const int CombatStride = 58;
    private const int CharacterStride = 71;
    private const int ItemStride = 21;
    private const int TemplateStride = 20;

    private sealed class FakeLinks : IAiLinks
    {
        public int Ammo { get; set; } = 999;
        public int Bonus { get; set; }
        public int Size { get; set; }
        public Dictionary<int, int> Uses { get; } = [];
        public int Range { get; set; } = 160;
        public List<int> Area { get; } = [];
        public List<string> Casts { get; } = [];
        public List<string> Events { get; } = [];
        public bool Innate { get; set; }

        public int AiMode(int actor) => 0;

        public int Resolve(int attacker, int target, byte[] list, int distance) => 0;

        public int AmmoLeft(byte[] list, int item, int itemType, bool use) => Ammo;

        public int DamageBonus(int actor) => Bonus;

        public int SizeModifier(int item, int itemType) => Size;

        public int SkillLevel(int actor, int skill) => 7;

        public int CasterLevel(int actor) => 5;

        public void EndTurn(int actor) => Events.Add($"end {actor}");

        public void Hold(int actor, int mode) => Events.Add($"hold {actor}");

        public void BeginTurn(int actor) => Events.Add($"begin {actor}");

        public void CastPower(int caster, int target, int power, int level, int pixelX, int pixelY, int tileX, int tileY) =>
            Casts.Add($"{caster}:{target}:{power}:{level}:{pixelX}:{pixelY}");

        public int UsablePowers(int actor, Span<short> into, int kinds, int group) => 0;

        public int PowerUses(int actor, int power) => Uses.GetValueOrDefault(power);

        public void SpendPowerUse(int actor, int power) => Events.Add($"spend {power}");

        public int PowerRange(int actor, int power) => Range;

        public IReadOnlyList<int> AreaTargets(int actor, int power, int pixelX, int pixelY, int mask) => Area;

        public bool InnateAvailable(int actor, int power) => Innate;
    }

    private sealed class Rig
    {
        public byte[] Combat { get; } = new byte[42 * CombatStride];
        public byte[] Characters { get; } = new byte[20 * CharacterStride];
        public byte[] Items { get; } = new byte[10 * ItemStride];
        public byte[] Templates { get; } = new byte[10 * TemplateStride];
        public byte[] Catalog { get; } = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        public byte[] Records { get; } = new byte[ActorTable.Capacity * ActorTable.RecordSize];
        public ObjectStore Store { get; }
        public GameWorld World { get; }
        public FakeLinks Links { get; } = new();

        public Rig()
        {
            Store = new ObjectStore(new ObjectLayout(Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray(),
                new byte[ObjectLayout.FieldCount], [ItemStride, CombatStride, 1, CharacterStride, TemplateStride]), Catalog,
                [Items, Combat, null, Characters, Templates]);
            World = new GameWorld(Store, new ActorTable(Records), new WorldRegisters(), new TriggerTable(8), new LoggedScriptWorld(_ => { }))
            {
                Map = new RegionGrid(new byte[RegionGrid.Cells]),
            };
            World.CombatAi.Links = Links;
        }

        /// <summary>A combatant: handle = pool index, character = pool index.</summary>
        public void Combatant(int handle, int allegiance, int status, int hitPoints, int tileX, int tileY)
        {
            Catalog[handle * 3] = (byte)ObjectKind.Combatant;
            BinaryPrimitives.WriteInt16LittleEndian(Catalog.AsSpan(handle * 3 + 1), (short)handle);
            Combat[handle * CombatStride + 29] = (byte)allegiance;
            Combat[handle * CombatStride + 28] = (byte)status;
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(handle * CombatStride), (short)hitPoints);
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(handle * CombatStride + 4), (short)handle);
            World.Actors.SetCachedPosition(handle, (ushort)(tileX * 16 + 8), (ushort)(tileY * 16 + 8));
        }

        public byte[] List(params int[] items)
        {
            var list = new byte[ObjectGraphs.BufferSize];
            for (var entry = 0; entry < items.Length; entry++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(list.AsSpan(entry * 10 + 2), 1);
                BinaryPrimitives.WriteInt16LittleEndian(list.AsSpan(entry * 10 + 4), (short)items[entry]);
            }
            return list;
        }

        public void Item(int item, int type, int bonus = 0, int flags = 0, int itemClass = 3)
        {
            BinaryPrimitives.WriteInt16LittleEndian(Items.AsSpan(item * ItemStride + 10), (short)type);
            Items[item * ItemStride + 20] = (byte)(sbyte)bonus;
            Items[item * ItemStride + 15] = (byte)flags;
            Items[item * ItemStride + 17] = (byte)itemClass;
        }

        public void Type(int type, int usable, int sides, int count, int bonus, int range, int attacks, int flags8 = 0)
        {
            BinaryPrimitives.WriteInt16LittleEndian(Templates.AsSpan(type * TemplateStride), (short)usable);
            Templates[type * TemplateStride + 8] = (byte)flags8;
            Templates[type * TemplateStride + 10] = (byte)range;
            Templates[type * TemplateStride + 11] = (byte)attacks;
            Templates[type * TemplateStride + 12] = (byte)sides;
            Templates[type * TemplateStride + 13] = (byte)count;
            Templates[type * TemplateStride + 14] = (byte)(sbyte)bonus;
        }
    }

    [Fact]
    public void AMeleeOptionScoresDiceBonusAndTheCombatantsMultiplier()
    {
        var rig = new Rig();
        rig.Combatant(0, 2, 1, 10, 5, 5);
        rig.Characters[0 * CharacterStride + 42] = 3;
        rig.Type(1, 1, sides: 4, count: 2, bonus: 1, range: 1, attacks: 1);
        rig.Item(0, 1, bonus: 1);
        rig.Links.Bonus = 2;
        rig.Links.Size = 1;
        // dice 2 * 4 + (1 << 1) = 10; item bonus 1 << 2 = 4 gives 14; the item has a bonus, so + 10 gives 24;
        // range 1 is melee: (24 + 2 + 1 * 3) * 3 = 87
        Assert.Equal(87, rig.World.CombatAi.AttackScore(0, rig.List(0), 0));
    }

    [Fact]
    public void ARangedOptionMultipliesByItsAttacksAndAnEmptyQuiverScoresZero()
    {
        var rig = new Rig();
        rig.Combatant(0, 2, 1, 10, 5, 5);
        rig.Characters[0 * CharacterStride + 42] = 3;
        rig.Type(1, 1, sides: 4, count: 2, bonus: 1, range: 4, attacks: 2);
        rig.Item(0, 1, bonus: 1);
        Assert.Equal(48, rig.World.CombatAi.AttackScore(0, rig.List(0), 0));
        rig.Links.Ammo = 0;
        Assert.Equal(0, rig.World.CombatAi.AttackScore(0, rig.List(0), 0));
    }

    [Fact]
    public void ChooseAttackTakesTheBestScoreAndAPreviousChoiceBoundsIt()
    {
        var rig = new Rig();
        rig.Combatant(0, 2, 1, 10, 5, 5);
        rig.Characters[0 * CharacterStride + 42] = 1;
        rig.Type(1, 1, sides: 4, count: 1, bonus: 0, range: 1, attacks: 1);
        rig.Type(2, 1, sides: 8, count: 1, bonus: 0, range: 1, attacks: 1);
        rig.Type(3, 0, sides: 20, count: 1, bonus: 0, range: 1, attacks: 1);
        rig.Item(0, 1);
        rig.Item(1, 2);
        rig.Item(2, 3);
        var list = rig.List(0, 1, 2);
        // scores 4, 8 and (type 3 cannot attack) none
        Assert.Equal(1, rig.World.CombatAi.ChooseAttack(0, list, 3, -1, false));
        // with entry 1 (score 8) as the previous choice, only a lower score wins: entry 0
        Assert.Equal(0, rig.World.CombatAi.ChooseAttack(0, list, 3, 1, false));
        // a restricted pick takes only item classes 2, 3 and 10
        rig.Item(1, 2, itemClass: 5);
        Assert.Equal(0, rig.World.CombatAi.ChooseAttack(0, list, 3, -1, true));
    }

    [Fact]
    public void AnAttackScoreWrapsLikeAWord()
    {
        var rig = new Rig();
        rig.Combatant(0, 2, 1, 10, 5, 5);
        rig.Characters[0 * CharacterStride + 42] = 127;
        rig.Type(1, 1, sides: 100, count: 100, bonus: 0, range: 1, attacks: 1);
        rig.Item(0, 1);
        // 100 * 100 = 10000; (10000 + 0 + 0) * 127 = 1,270,000, taken as a 16-bit word
        Assert.Equal(24816, rig.World.CombatAi.AttackScore(0, rig.List(0), 0));
    }

    private static AiTables Tables(Action<byte[]> fill)
    {
        var image = new byte[300_000];
        fill(image);
        return AiTables.FromExecutable(image);
    }

    [Fact]
    public void ThePowerWeightDrawsRandTimesTheTableByteOver32768()
    {
        var rig = new Rig();
        rig.World.CombatAi.Tables = Tables(image =>
        {
            image[250448 + 5] = 100;
            image[250448 + 6] = 0xF0;     // -16
        });
        var draws = new Queue<int>([16384, 32767]);
        rig.World.CombatAi.Random = () => draws.Dequeue();
        Assert.Equal(50, rig.World.CombatAi.PowerWeight(5));
        Assert.Equal(-15, rig.World.CombatAi.PowerWeight(6));       // -16 * 32767 / 32768 truncates toward zero
        Assert.Equal(16, rig.World.CombatAi.PowerMagnitude(6));
    }

    [Fact]
    public void TheBestPowerIsTheOneWithTheHighestDrawAmongThoseWithUsesLeft()
    {
        var rig = new Rig();
        rig.Combatant(0, 2, 1, 10, 5, 5);
        rig.World.CombatAi.Tables = Tables(image =>
        {
            image[250448 + 1] = 10;
            image[250448 + 2] = 100;
            image[250448 + 3] = 50;
        });
        rig.Links.Uses[1] = 2;
        rig.Links.Uses[3] = 1;                // power 2 has no uses and is not drawn for
        var draws = new Queue<int>([16384, 16384]);
        rig.World.CombatAi.Random = () => draws.Dequeue();
        short[] powers = [1, 2, 3];
        // power 1 draws 5, power 3 draws 25
        Assert.Equal(3, rig.World.CombatAi.ChoosePower(0, 3, powers));
        Assert.Empty(draws);
        Assert.Equal(-1, rig.World.CombatAi.ChoosePower(0, 0, powers));
    }

    [Fact]
    public void ASidesHitPointsAreTheLivingCombatantsOfThatAllegiance()
    {
        var rig = new Rig();
        rig.Combatant(0, 1, 1, 12, 5, 5);
        rig.Combatant(1, 1, 1, 8, 6, 5);
        rig.Combatant(2, 1, 3, 30, 7, 5);       // not alive
        rig.Combatant(3, 2, 1, 40, 8, 5);
        Assert.Equal(20, rig.World.CombatAi.SideHitPoints(1));
        Assert.Equal(40, rig.World.CombatAi.SideHitPoints(2));
    }

    [Fact]
    public void AMonsterCastsAnAreaPowerWhereItHurtsThePartyMost()
    {
        var rig = new Rig();
        rig.Combatant(5, 2, 1, 20, 10, 10);
        rig.Combatant(6, 1, 1, 30, 13, 10);     // the planned target, a party-side creature
        rig.World.CombatState.PlannedTarget[5] = 6;
        rig.Links.Area.Add(6);
        rig.Links.Range = 16 * 20;
        rig.World.CombatAi.Tables = Tables(image => image[250448 + 7] = 100);
        Assert.True(rig.World.CombatAi.TargetTile(5, 7, out var x, out var y));
        // every tile of the 5 x 5 square around (13, 10) that is in range scores 30 - 0; the first (x ascending, y ascending) is kept
        Assert.Equal((11, 8), (x, y));
        // with nobody in the area no tile scores
        rig.Links.Area.Clear();
        Assert.False(rig.World.CombatAi.TargetTile(5, 7, out _, out _));
    }

    [Fact]
    public void ASpecialCostsPointsAndNeedsSightAndRange()
    {
        var rig = new Rig();
        rig.Combatant(5, 2, 1, 20, 10, 10);
        rig.Combatant(6, 1, 1, 30, 13, 10);
        BinaryPrimitives.WriteInt16LittleEndian(rig.Combat.AsSpan(5 * CombatStride + 2), 9);
        rig.Characters[5 * CharacterStride + 70] = 2;
        rig.World.CombatAi.Tables = Tables(image =>
        {
            for (var roll = 0; roll < 10; roll++)
            {
                image[250652 + 10 + roll] = 4;                // special 2 draws power 4
            }
            image[282512 + 1 + 8 * 4] = 3;                    // power 4 costs 3
        });
        rig.World.CombatAi.Random = () => 5;
        rig.Links.Range = 5;
        Assert.True(rig.World.CombatAi.SpecialAttack(5, 6));
        Assert.Equal(["5:6:" + (4 + 0x8A) + ":7:0:0"], rig.Links.Casts);
        Assert.Equal(6, BinaryPrimitives.ReadInt16LittleEndian(rig.Combat.AsSpan(5 * CombatStride + 2)));
        // out of range: no cast
        rig.Links.Range = 2;
        Assert.False(rig.World.CombatAi.SpecialAttack(5, 6));
        // a party member has none
        Assert.False(rig.World.CombatAi.SpecialAttack(2, 6));
    }

    [Fact]
    public void AnInnatePowerNeedsItsFlagAndAOneInFourDraw()
    {
        var rig = new Rig();
        rig.Combatant(5, 2, 1, 20, 10, 10);
        rig.World.CombatAi.Tables = Tables(image =>
        {
            image[298800] = 9;
            image[298811] = 77;
        });
        rig.Links.Innate = true;
        rig.World.CombatAi.Random = () => 0;
        Assert.Equal(-1, rig.World.CombatAi.InnateChoice(5));          // no flag in combat+0x16
        BinaryPrimitives.WriteInt16LittleEndian(rig.Combat.AsSpan(5 * CombatStride + 22), 1);
        Assert.Equal(77, rig.World.CombatAi.InnateChoice(5));         // the first id available is index 0; its power is 77
        rig.World.CombatAi.Random = () => 20000;
        Assert.Equal(-1, rig.World.CombatAi.InnateChoice(5));          // a draw of 2 is not 0
    }

    [Fact]
    public void CyclingTargetsWalksTheHostilesAndWraps()
    {
        var rig = new Rig();
        rig.World.Registers.SelectedActor = 0;
        rig.Combatant(0, 1, 1, 10, 10, 10);
        rig.Combatant(6, 2, 1, 10, 12, 10);
        rig.Combatant(7, 2, 1, 10, 14, 10);
        rig.Combatant(8, 2, 1, 10, 16, 10);
        var state = rig.World.CombatState;
        rig.World.CombatAi.CycleTarget(true);
        Assert.Equal(6, state.CycleCursor);
        rig.World.CombatAi.CycleTarget(true);
        Assert.Equal(7, state.CycleCursor);
        rig.World.CombatAi.CycleTarget(true);
        Assert.Equal(8, state.CycleCursor);
        rig.World.CombatAi.CycleTarget(true);
        Assert.Equal(6, state.CycleCursor);
        rig.World.CombatAi.CycleTarget(false);
        Assert.Equal(8, state.CycleCursor);
        rig.World.CombatAi.CycleTarget(false);
        Assert.Equal(7, state.CycleCursor);
    }
}
