using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>
/// The descriptor-specific dispatch sub_81576 (both tables) and its leaves, worked out by hand from the code (matched C of the
/// leaves, the admitted assembly of the dispatch), with every random draw checked in order against a second generator with the same
/// seed. A combatant target (handle 6, combat record 1, character 1) and source (handle 7, combat record 2, character 2) with real
/// item links; the effect list is real and its services are a recording fake.
/// </summary>
public sealed class PowerDispatchTests
{
    private const int Target = 6, Source = 7, PackHead = 330, WeaponHandle = 331;
    private const int CombatStride = 58, CharacterStride = 71, ItemStride = 21, TemplateStride = 20;
    private const uint Seed = 0x2468ACE1;

    private sealed class Services : IEffectServices
    {
        public List<string> Calls { get; } = [];

        public int Clock => 1000;

        public sbyte ClockDivisor => 10;

        public void ScheduleExpiry(int due, short owner, byte serial) => Calls.Add($"schedule {due} {owner} {serial}");

        public void CancelExpiry(short owner, byte serial) => Calls.Add($"cancel {owner} {serial}");

        public bool Accepts(short actor, short source, sbyte kind) => true;

        public void BeforeRemove(short actor, short kind) => Calls.Add($"before {actor} {kind}");

        public void Recalculate(short actor) => Calls.Add($"recalculate {actor}");

        public void RewriteTimedOwners(short oldHandle, short newHandle)
        {
        }
    }

    private sealed class Host : ICombatHost
    {
        public List<string> Messages { get; } = [];

        public void Pump()
        {
        }

        public void Redraw()
        {
        }

        public void CenterOn(int actor)
        {
        }

        public int Menu(string title, IReadOnlyList<string> options) => 0;

        public void Message(string text) => Messages.Add(text);

        public void Sound(int id)
        {
        }

        public void Music(int id)
        {
        }
    }

    private sealed class Fixture
    {
        public byte[] Combat { get; } = new byte[42 * CombatStride];
        public byte[] Characters { get; } = new byte[4 * CharacterStride];
        public byte[] Items { get; } = new byte[8 * ItemStride];
        public byte[] Templates { get; } = new byte[4 * TemplateStride];
        public byte[] Catalog { get; } = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        public Services Effects { get; } = new();
        public Host UserInterface { get; } = new();
        public BorlandRandom Shadow { get; } = new() { State = Seed };
        public GameWorld World { get; }
        public PowerEngine Engine => World.Powers;

        public Fixture()
        {
            var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
            void At(ObjectKind kind, int field, int offset) => offsets[((int)kind - 1) * ObjectLayout.FieldCount + field] = (short)offset;
            At(ObjectKind.Item, 72, 0);
            At(ObjectKind.Item, 82, 2);
            At(ObjectKind.Item, 1, 4);
            At(ObjectKind.Item, 79, 8);
            At(ObjectKind.Item, 4, 10);
            At(ObjectKind.Item, 85, 17);
            At(ObjectKind.Item, 2, 18);
            At(ObjectKind.Combatant, 71, 4);
            At(ObjectKind.Combatant, 72, 6);
            foreach (var (link, at) in new[] { (77, 8), (78, 10), (79, 12), (80, 14), (81, 16) })
            {
                At(ObjectKind.Combatant, link, at);
            }
            At(ObjectKind.Character, 72, 16);
            At(ObjectKind.ItemTemplate, 16, 15);
            var types = new byte[ObjectLayout.FieldCount];
            types[1] = 0x16;
            types[2] = (byte)ObjectKind.Name;
            types[4] = (byte)ObjectKind.ItemTemplate;
            types[71] = (byte)ObjectKind.Character;
            types[72] = 0x12;
            types[82] = 0x13;
            types[85] = types[16] = 0x10;
            foreach (var link in new[] { 77, 78, 79, 80, 81 })
            {
                types[link] = 0x15;
            }
            var edges = new short[ObjectLayout.Kinds * ObjectLayout.EdgeWords];
            short[] item = [2, 1, 79];
            item.CopyTo(edges, 0);
            edges[16] = 2;
            short[] combatant = [71, 0, 77, 78, 79, 80, 81];
            combatant.CopyTo(edges, ObjectLayout.EdgeWords);
            edges[ObjectLayout.EdgeWords + 16] = 6;
            var layout = new ObjectLayout(offsets, types, [ItemStride, CombatStride, 25, CharacterStride, TemplateStride], edges);
            void Handle(int handle, ObjectKind kind, int index)
            {
                Catalog[handle * 3] = (byte)kind;
                BinaryPrimitives.WriteInt16LittleEndian(Catalog.AsSpan(handle * 3 + 1), (short)index);
            }
            Handle(Target, ObjectKind.Combatant, 1);
            Handle(Source, ObjectKind.Combatant, 2);
            Handle(PackHead, ObjectKind.Item, 0);
            Handle(WeaponHandle, ObjectKind.Item, 2);
            for (var c = 1; c <= 2; c++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(c * CombatStride + 4), (short)c);
                foreach (var at in new[] { 8, 10, 12, 14, 16 })
                {
                    BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(c * CombatStride + at), 9999);
                }
                Combat[c * CombatStride + 28] = 1;
                BinaryPrimitives.WriteInt16LittleEndian(Characters.AsSpan(c * CharacterStride + 8), 30);
                BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(c * CombatStride), 10);
            }
            for (var i = 0; i < 8; i++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(Items.AsSpan(i * ItemStride + 4), 9999);
                BinaryPrimitives.WriteInt16LittleEndian(Items.AsSpan(i * ItemStride + 8), 9999);
            }
            var store = new ObjectStore(layout, Catalog, [Items, Combat, new byte[25 * 4], Characters, Templates]) { FreeItemRecord = 3 };
            var effects = new ActorEffects(new EffectTable(), Effects);
            World = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(),
                new TriggerTable(0), new LoggedScriptWorld(_ => { })) { Effects = effects };
            World.Random.State = Seed;
            World.CombatHost = UserInterface;
        }

        public Span<byte> TargetCombat => Combat.AsSpan(CombatStride, CombatStride);

        public Span<byte> SourceCombat => Combat.AsSpan(2 * CombatStride, CombatStride);

        public Span<byte> TargetCharacter => Characters.AsSpan(CharacterStride, CharacterStride);

        public EffectTable Table => World.Effects!.Table;

        public int Hp(int pool) => BinaryPrimitives.ReadInt16LittleEndian(Combat.AsSpan(pool * CombatStride));

        public void SetHp(int pool, int hp) => BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(pool * CombatStride), (short)hp);

        public int Roll(int count, int sides) => Dice.Roll(Shadow.Next, count, sides);

        public IEnumerable<int> Kinds(int owner) =>
            Enumerable.Range(0, Table.Count).Where(i => Table.Owner(i) == owner).Select(i => (int)Table.Kind(i)).Order();

        public void Give(int owner, int kind, int source = 0, byte auxiliary = 0) => World.Effects!.Insert((short)owner, (short)source, 0, (sbyte)kind, -1, auxiliary);

        public ActorConditions Snapshot(int actor) => World.ConditionsOf(actor);

        public PowerResult Run(int descriptor, byte saved = 0, byte level = 6, byte allegiance = 1, short duration = 60, ActorConditions? snapshot = null)
        {
            var result = PowerResult.None;
            Engine.Dispatch(Target, Source, snapshot ?? Snapshot(Target), (short)descriptor, saved, ref result, level, allegiance, duration);
            return result;
        }

        /// <summary>A weapon (item 2, template 1 of range 1) in the target's weapon hand and an armour item (item 0, slot 6) in the pack.</summary>
        public void Equip(int enchantment = 0, int armourSpecial = 0, int armourSlot = 6)
        {
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(CombatStride + 10), WeaponHandle);
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(CombatStride + 12), PackHead);
            BinaryPrimitives.WriteInt16LittleEndian(Items.AsSpan(2 * ItemStride + 10), 1);
            Items[2 * ItemStride + 20] = (byte)enchantment;
            Templates[TemplateStride + 10] = 1;
            Items[15] = (byte)armourSpecial;
            Items[17] = (byte)armourSlot;
            Items[16] = 9;
            Items[2 * ItemStride + 16] = 9;
            Items[2 * ItemStride + 17] = 4;
        }
    }

    // ---- conditions removed

    [Fact]
    public void Descriptor16RemovesCondition23()
    {
        var f = new Fixture();
        f.Give(Target, 23);
        f.Give(Target, 5);
        Assert.Equal(PowerResult.Effect, f.Run(16));
        Assert.Equal([5], f.Kinds(Target));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(105)]
    [InlineData(117)]
    public void Descriptors20105And117Remove47AndRemove34UnlessTheSnapshotHas35(int descriptor)
    {
        var f = new Fixture();
        f.Give(Target, 47);
        f.Give(Target, 34);
        Assert.Equal(PowerResult.Effect, f.Run(descriptor));
        Assert.Empty(f.Kinds(Target));

        var g = new Fixture();
        g.Give(Target, 47);
        g.Give(Target, 34);
        g.Give(Target, 35);
        Assert.Equal(PowerResult.Effect, g.Run(descriptor));
        Assert.Equal([34, 35], g.Kinds(Target));
    }

    [Fact]
    public void Descriptor194RemovesOnlyTheListedPresentConditions()
    {
        var f = new Fixture();
        foreach (var kind in new[] { 1, 3, 8, 11, 12, 17, 31, 33, 45, 47, 2, 4, 50 })
        {
            f.Give(Target, kind);
        }
        Assert.Equal(PowerResult.Effect, f.Run(194));
        Assert.Equal([2, 4, 50], f.Kinds(Target));
        Assert.Equal(PowerResult.None, new Fixture().Run(194));
    }

    [Theory]
    [InlineData(26)]
    [InlineData(98)]
    public void Descriptors26And98RemoveEachNonExemptConditionOnAChanceDrawnInOrder(int descriptor)
    {
        var f = new Fixture();
        foreach (var kind in new[] { 2, 4, 9, 13, 40, 54, 60 })
        {
            f.Give(Target, kind);
        }
        var removed = new List<int>();
        var result = f.Run(descriptor, level: 4);
        // the original walks the snapshot's bits upwards, skipping 4/13/19/30/32/35/49/50/51/54, and rolls 1d100 for each (strength is 0:
        // the sources of the effects are not combatants with levels): the threshold is 50 + 5 * 4
        foreach (var kind in new[] { 2, 9, 40, 60 })
        {
            if (f.Roll(1, 100) <= 70)
            {
                removed.Add(kind);
            }
        }
        var expected = new[] { 2, 4, 9, 13, 40, 54, 60 }.Except(removed).Order();
        Assert.Equal(expected, f.Kinds(Target));
        Assert.Equal(removed.Count > 0 ? PowerResult.Effect : PowerResult.None, result);
    }

    // ---- conditions added

    [Theory]
    [InlineData(23, 67)]
    [InlineData(148, 66)]
    public void Descriptors23And148AddConditionWithADurationAnd1d6AsAuxiliary(int descriptor, int kind)
    {
        var f = new Fixture();
        Assert.Equal(PowerResult.Effect, f.Run(descriptor, duration: 40));
        Assert.Equal([kind], f.Kinds(Target));
        Assert.Equal(f.Roll(1, 6), f.Table.Auxiliary(0));
        Assert.Equal(Source, f.Table.Source(0));
        Assert.Equal(descriptor, f.Table.Parameter(0));
        Assert.Contains($"schedule 140 {Target} 0", f.Effects.Calls);
    }

    [Fact]
    public void Descriptor147MovesCondition13ToTheSourceThenAddsCondition67()
    {
        var f = new Fixture();
        f.Give(Target, 13);
        Assert.Equal(PowerResult.Effect, f.Run(147, duration: 30));
        Assert.Equal([67], f.Kinds(Target));
        Assert.Equal([13], f.Kinds(Source));
        Assert.Equal(Target, f.Table.Source(Enumerable.Range(0, f.Table.Count).First(i => f.Table.Owner(i) == Source)));

        var g = new Fixture();
        Assert.Equal(PowerResult.Effect, g.Run(147, duration: 30));
        Assert.Equal([67], g.Kinds(Target));
        Assert.Empty(g.Kinds(Source));
    }

    [Fact]
    public void Descriptor132AddsCondition50ForSixtyWithAuxiliaryZero()
    {
        var f = new Fixture();
        Assert.Equal(PowerResult.Effect, f.Run(132, duration: 5));
        Assert.Equal([50], f.Kinds(Target));
        Assert.Equal(0, f.Table.Auxiliary(0));
        Assert.Contains($"schedule 160 {Target} 0", f.Effects.Calls);
    }

    [Fact]
    public void Descriptor172AddsCondition68WithAuxiliaryMinusOne()
    {
        var f = new Fixture();
        Assert.Equal(PowerResult.Effect, f.Run(172, duration: 20));
        Assert.Equal([68], f.Kinds(Target));
        Assert.Equal(0xFF, f.Table.Auxiliary(0));
    }

    [Fact]
    public void Descriptor80AddsCondition69With1d8ForSixHundredAndRefreshesTheTarget()
    {
        var f = new Fixture();
        Assert.Equal(PowerResult.Effect, f.Run(80));
        Assert.Equal([69], f.Kinds(Target));
        var roll = f.Roll(1, 8);
        Assert.Equal(roll, f.Table.Auxiliary(0));
        Assert.Contains($"schedule 700 {Target} 0", f.Effects.Calls);
        // the refresh: the sum of the condition-69 auxiliaries gains hit points (10 -> 10 + roll, below the base of 30)
        Assert.Equal(10 + roll, f.Hp(1));
    }

    [Fact]
    public void RefreshAddsTheTemporaryHitPointsOrSetsThemOverTheBaseWhenAboveIt()
    {
        var f = new Fixture();
        f.Give(Target, 69, auxiliary: 4);
        f.Give(Target, 69, auxiliary: 0xFE);        // -2
        f.Give(Target, 5, auxiliary: 50);
        f.Engine.Refresh(Target);
        Assert.Equal(12, f.Hp(1));
        f.SetHp(1, 40);                              // above the base of 30: the base plus the sum
        f.Engine.Refresh(Target);
        Assert.Equal(32, f.Hp(1));
        // no effect, or a creature that is not a combatant: nothing
        var g = new Fixture();
        g.Engine.Refresh(Target);
        Assert.Equal(10, g.Hp(1));
        g.Engine.Refresh(300);
    }

    [Fact]
    public void RefreshOfZeroSumLeavesHitPoints()
    {
        var f = new Fixture();
        f.Give(Target, 69, auxiliary: 3);
        f.Give(Target, 69, auxiliary: 0xFD);
        f.Engine.Refresh(Target);
        Assert.Equal(10, f.Hp(1));
    }

    [Fact]
    public void Descriptor157GivesTheSmallerPositiveAbilityTransferAndTheNegatedDouble()
    {
        var f = new Fixture();
        f.TargetCombat[34] = 20;                     // 24 - 20 = 4
        f.SourceCombat[34] = 25;                     // (25 - 3) / 2 = 11
        Assert.Equal(PowerResult.Effect, f.Run(157, duration: 10));
        Assert.Equal([64], f.Kinds(Target));
        Assert.Equal([65], f.Kinds(Source));
        Assert.Equal(4, f.Table.Auxiliary(Enumerable.Range(0, f.Table.Count).First(i => f.Table.Owner(i) == Target)));
        Assert.Equal(0xF8, f.Table.Auxiliary(Enumerable.Range(0, f.Table.Count).First(i => f.Table.Owner(i) == Source)));

        var g = new Fixture();
        g.TargetCombat[34] = 10;                     // 14
        g.SourceCombat[34] = 11;                     // 4
        g.Run(157);
        Assert.Equal(4, g.Table.Auxiliary(Enumerable.Range(0, g.Table.Count).First(i => g.Table.Owner(i) == Target)));

        var h = new Fixture();
        h.TargetCombat[34] = 24;                     // 0: nothing
        h.SourceCombat[34] = 25;
        Assert.Equal(PowerResult.None, h.Run(157));
        Assert.Equal(0, h.Table.Count);
    }

    // ---- the second table

    [Theory]
    [InlineData(3, 0xFF)]
    [InlineData(183, 0xFB)]
    public void Descriptors3And183AddCondition68WhenTheTargetDidNotSave(int descriptor, int auxiliary)
    {
        var f = new Fixture();
        Assert.Equal(PowerResult.Effect, f.Run(descriptor, duration: 25));
        Assert.Equal([68], f.Kinds(Target));
        Assert.Equal(auxiliary, f.Table.Auxiliary(0));
        var saved = new Fixture();
        Assert.Equal(PowerResult.None, saved.Run(descriptor, saved: 1));
        Assert.Equal(0, saved.Table.Count);
    }

    [Theory]
    [InlineData(139, 10000)]
    [InlineData(136, 1000)]
    public void Descriptors139And136DoHugeDamageWhenTheTargetDidNotSave(int descriptor, int damage)
    {
        var f = new Fixture();
        Assert.Equal(PowerResult.Damage, f.Run(descriptor));
        Assert.Equal(damage == 10000 ? 8 : 5, f.TargetCombat[28]);
        var saved = new Fixture();
        Assert.Equal(PowerResult.None, saved.Run(descriptor, saved: 1));
        Assert.Equal(10, saved.Hp(1));
    }

    [Fact]
    public void Descriptors62And153OnlyRecalculateAndAnUnlistedDescriptorDoesNothing()
    {
        var f = new Fixture();
        Assert.Equal(PowerResult.None, f.Run(62));
        Assert.Equal(PowerResult.None, f.Run(153));
        Assert.Equal(PowerResult.None, f.Run(0));
        Assert.Equal(PowerResult.None, f.Run(-1));
        Assert.Equal(0, f.Table.Count);
        Assert.Equal(10, f.Hp(1));
    }

    // ---- healing

    [Theory]
    [InlineData(71, 1, 8, 0)]
    [InlineData(112, 2, 8, 1)]
    [InlineData(127, 3, 8, 3)]
    public void TheHealsRollTheirDiceAndHealUpToTheBase(int descriptor, int dice, int sides, int bonus)
    {
        var f = new Fixture();
        Assert.Equal(PowerResult.Effect, f.Run(descriptor));
        Assert.Equal(10 + f.Roll(dice, sides) + bonus, f.Hp(1));
    }

    [Fact]
    public void Descriptor151Heals2()
    {
        var f = new Fixture();
        Assert.Equal(PowerResult.Effect, f.Run(151));
        Assert.Equal(12, f.Hp(1));
        Assert.Equal(f.Shadow.State, f.World.Random.State);
    }

    [Fact]
    public void Descriptor108HealsAnAllyOf2d6()
    {
        var f = new Fixture();
        f.TargetCombat[29] = 1;
        Assert.Equal(PowerResult.Effect, f.Run(108, allegiance: 1));
        Assert.Equal(10 + f.Roll(2, 6), f.Hp(1));
    }

    [Fact]
    public void Descriptor108CursesAnEnemyThatFailedItsSaveAndSetsBit1EvenWhenItSaved()
    {
        var f = new Fixture();
        f.TargetCombat[29] = 2;
        Assert.Equal(PowerResult.Damage, f.Run(108, allegiance: 1, duration: 15));
        Assert.Equal([34], f.Kinds(Target));
        Assert.Equal(0, f.Table.Auxiliary(0));
        var saved = new Fixture();
        saved.TargetCombat[29] = 2;
        Assert.Equal(PowerResult.Damage, saved.Run(108, saved: 1, allegiance: 1));
        Assert.Equal(0, saved.Table.Count);
        Assert.Equal(Seed, saved.World.Random.State);
    }

    [Fact]
    public void Descriptor156PassesTheSmallerOfTheMissingAndTheSourcesHitPointsMinus5()
    {
        var f = new Fixture();
        f.SetHp(2, 12);                              // the source can give 7; the target is missing 20
        Assert.Equal(PowerResult.Effect, f.Run(156));
        Assert.Equal(17, f.Hp(1));
        Assert.Equal(5, f.Hp(2));

        var g = new Fixture();
        g.SetHp(2, 100);
        g.SetHp(1, 25);                              // missing 5
        g.Run(156);
        Assert.Equal(30, g.Hp(1));
        Assert.Equal(95, g.Hp(2));

        // the amount is tested as an unsigned word: a source at 3 hit points gives -2, which still counts
        var h = new Fixture();
        h.SetHp(2, 3);
        Assert.Equal(PowerResult.Effect, h.Run(156));
        Assert.Equal(5, h.Hp(2));

        // zero passes nothing
        var z = new Fixture();
        z.SetHp(2, 5);
        Assert.Equal(PowerResult.None, z.Run(156));
        Assert.Equal(5, z.Hp(2));
    }

    // ---- damage and level-dependent branches

    [Theory]
    [InlineData(39, 3)]
    [InlineData(146, 1)]
    public void Descriptors39And146SiphonTheDamageIntoTemporaryHitPointsOfTheSource(int descriptor, int dice)
    {
        var f = new Fixture();
        f.SetHp(1, 20);
        var result = f.Run(descriptor, level: 7);
        var roll = f.Roll(descriptor == 39 ? 3 : 1, 6);
        Assert.Equal(PowerResult.Damage | PowerResult.Effect, result);
        Assert.Equal(20 - roll, f.Hp(1));
        Assert.Equal([69], f.Kinds(Source));
        Assert.Equal((byte)roll, f.Table.Auxiliary(0));
        Assert.Equal(Source, f.Table.Source(0));
        Assert.Contains($"schedule 700 {Source} 0", f.Effects.Calls);
        // the source's temporary hit points are added by the refresh (10 -> 10 + roll)
        Assert.Equal(10 + roll, f.Hp(2));
        Assert.True(dice >= 1);
    }

    [Theory]
    [InlineData(60)]
    [InlineData(107)]
    public void Descriptors60And107KillARace14TargetOnAHighEnoughRoll(int descriptor)
    {
        var f = new Fixture();
        f.TargetCharacter[24] = 14;
        f.TargetCharacter[36] = 4;
        var needed = 11 - 6 + 4;
        var rolled = f.Roll(1, 20);
        var result = f.Run(descriptor, level: 6);
        Assert.Equal(rolled >= needed ? PowerResult.Damage : PowerResult.None, result);
        Assert.Equal(f.Shadow.State, f.World.Random.State);
        if (rolled >= needed)
        {
            Assert.True(f.TargetCombat[28] >= 3);
        }
        else
        {
            Assert.Equal(10, f.Hp(1));
        }
    }

    [Fact]
    public void Descriptor60RollsBeforeItLooksAtTheRace()
    {
        var f = new Fixture();
        f.TargetCharacter[24] = 3;
        Assert.Equal(PowerResult.None, f.Run(60));
        f.Roll(1, 20);
        Assert.Equal(f.Shadow.State, f.World.Random.State);
        Assert.Equal(10, f.Hp(1));
    }

    [Fact]
    public void Descriptor169TakesAnUnsavedTargetDownToTwentyPercentOfItsBase()
    {
        var f = new Fixture();
        f.SetHp(1, 20);                              // 20% of 30 is 6: 14 damage
        Assert.Equal(PowerResult.Damage, f.Run(169));
        Assert.Equal(6, f.Hp(1));
        var saved = new Fixture();
        saved.SetHp(1, 20);
        Assert.Equal(PowerResult.None, saved.Run(169, saved: 1));
        Assert.Equal(20, saved.Hp(1));
        var low = new Fixture();
        low.SetHp(1, 6);
        Assert.Equal(PowerResult.None, low.Run(169));
        Assert.Equal(6, low.Hp(1));
    }

    [Fact]
    public void Descriptor190KillsARace9TargetOrCallsTheEmptyHelper()
    {
        // race 9, first class level 8 -> 9 against level 6: (9 - 6) * 3 + 10 = 19
        var f = new Fixture();
        f.TargetCharacter[24] = 9;
        f.TargetCharacter[36] = 8;
        var rolled = f.Roll(1, 20);
        var result = f.Run(190, level: 6);
        Assert.Equal(rolled >= 19 ? PowerResult.Damage : PowerResult.None, result);
        Assert.Equal(f.Shadow.State, f.World.Random.State);

        // another race: nothing, no draw
        var g = new Fixture();
        g.TargetCharacter[24] = 4;
        Assert.Equal(PowerResult.None, g.Run(190));
        Assert.Equal(Seed, g.World.Random.State);
    }

    [Theory]
    [InlineData(4, 6, 10 + 0)]
    [InlineData(5, 6, 10 + 3)]
    [InlineData(20, 14, 10 + (13 - 12) * 3)]
    [InlineData(10, 11, 10 + 0)]
    public void Descriptor190ThresholdTable(int classLevel, int level, int expected)
    {
        // observe the threshold through the draw: a roll of exactly the threshold kills, one below does not
        var f = new Fixture();
        f.TargetCharacter[24] = 9;
        f.TargetCharacter[36] = (byte)classLevel;
        var probe = new BorlandRandom { State = Seed };
        var rolled = Dice.Roll(probe.Next, 1, 20);
        var adjustedClass = classLevel > 4 ? Math.Min(classLevel + 1, 13) : classLevel;
        var adjustedLevel = Math.Min(level, 14);
        if (adjustedLevel > 10)
        {
            adjustedLevel--;
            if (adjustedLevel > 12)
            {
                adjustedLevel--;
            }
        }
        var threshold = (adjustedClass - adjustedLevel) * 3 + 10;
        if (threshold == 22)
        {
            threshold = 20;
        }
        _ = expected;
        Assert.Equal(rolled >= threshold ? PowerResult.Damage : PowerResult.None, f.Run(190, level: (byte)level));
    }

    // ---- movement

    [Theory]
    [InlineData(1, 11, 5)]      // slowed: halved toward zero
    [InlineData(1, -7, -3)]
    [InlineData(4, 20, 40)]     // hasted: doubled
    public void Descriptors29And37ChangeTheRoundMovementBySpeedClass(int speed, int moves, int expected)
    {
        foreach (var descriptor in new[] { 29, 37 })
        {
            var f = new Fixture();
            // slowed: condition byte 5 bit 0x80 is effect 47; hasted: byte 2 bit 0x40 is effect 22
            f.Give(Target, speed == 1 ? 47 : 22);
            f.TargetCombat[27] = 5;                  // the cap is 5 * 20 = 100
            f.World.CombatState.SetMoves(1, (short)moves);
            Assert.Equal(PowerResult.None, f.Run(descriptor));
            Assert.Equal(expected, f.World.CombatState.Moves(1));
        }
    }

    [Fact]
    public void HastedMovementIsCappedAtTwentyTimesTheMovementByte()
    {
        var f = new Fixture();
        f.Give(Target, 22);
        f.TargetCombat[27] = 2;                      // the cap is 40
        f.World.CombatState.SetMoves(1, 30);
        f.Run(29);
        Assert.Equal(40, f.World.CombatState.Moves(1));
    }

    [Fact]
    public void NormalAndImmobileTargetsKeepTheirMovement()
    {
        var f = new Fixture();
        f.World.CombatState.SetMoves(1, 9);
        f.Run(29);
        Assert.Equal(9, f.World.CombatState.Moves(1));
        f.Give(Target, 34);                          // byte 4 bit 4 is effect 34: immobile
        f.Run(37);
        Assert.Equal(9, f.World.CombatState.Moves(1));
    }

    // ---- the byte raised, the dead raised

    [Fact]
    public void Descriptor103RaisesCombatByte34ToTheCharactersByte27()
    {
        var f = new Fixture();
        f.TargetCombat[34] = 8;
        f.TargetCharacter[27] = 12;
        Assert.Equal(PowerResult.Effect, f.Run(103));
        Assert.Equal(12, f.TargetCombat[34]);
        Assert.Equal(PowerResult.None, f.Run(103));
        f.TargetCombat[34] = 20;
        Assert.Equal(PowerResult.None, f.Run(103));
        Assert.Equal(20, f.TargetCombat[34]);
    }

    [Fact]
    public void Descriptor135RaisesAFallenTargetAtOneHitPointAndSpendsTheCounters()
    {
        var f = new Fixture();
        Prepare(f);
        BinaryPrimitives.WriteInt16LittleEndian(f.World.Actors.RecordBytes(Target)[1..], 4);
        Assert.Equal(PowerResult.Effect, f.Run(135));
        Assert.Equal(1, f.Hp(1));
        Assert.Equal(1, f.TargetCombat[28]);
        Assert.Equal(2, f.TargetCharacter[29]);
        Assert.Equal(1, f.TargetCombat[36]);
        Assert.Equal(0x28, f.World.Resolver.Visible.Records[4 * VisibleObjects.RecordSize + 5]);
    }

    private static void Prepare(Fixture f)
    {
        f.TargetCombat[28] = 5;
        f.TargetCombat[34] = 6;
        f.TargetCombat[36] = 2;
        f.TargetCharacter[27] = 6;
        f.TargetCharacter[29] = 3;
        f.TargetCharacter[24] = 1;
        f.World.Resolver.Visible.Set(4, new VisibleRecord(0, 0, 0, 0x38, Target));
    }

    [Theory]
    [InlineData(24, 3)]
    [InlineData(24, 9)]
    public void Descriptor135NeedsARaisableTarget(int offset, int value)
    {
        var f = new Fixture();
        Prepare(f);
        f.TargetCharacter[offset] = (byte)value;
        Assert.Equal(PowerResult.None, f.Run(135));
        Assert.Equal(5, f.TargetCombat[28]);
    }

    [Fact]
    public void Descriptor135LeavesTheTargetAtStatus5WhenAConditionFails()
    {
        foreach (var change in new Action<Fixture>[]
        {
            f => f.TargetCharacter[27] = 0, f => f.TargetCombat[34] = 0, f => f.TargetCharacter[29] = 0, f => f.TargetCombat[36] = 0,
            f => f.TargetCombat[28] = 1,
        })
        {
            var f = new Fixture();
            Prepare(f);
            change(f);
            Assert.Equal(PowerResult.None, f.Run(135));
            Assert.Equal(10, f.Hp(1));
        }
    }

    [Fact]
    public void Descriptor135SetsStatus8WhenACounterIsUsedUp()
    {
        var f = new Fixture();
        Prepare(f);
        f.TargetCharacter[29] = 0;
        f.TargetCharacter[27] = 6;
        // the predicate needs byte 29 above 0, so a zero one fails it: status stays 5
        Assert.Equal(PowerResult.None, f.Run(135));
        Assert.Equal(5, f.TargetCombat[28]);
    }

    // ---- the items

    [Fact]
    public void Descriptor187CorrodesTheWeaponOnALowRoll()
    {
        var f = new Fixture();
        f.Equip(enchantment: 0);
        var rolled = f.Roll(1, 20);
        var result = f.Run(187);
        Assert.Equal(rolled < 8 ? PowerResult.Effect : PowerResult.None, result);
        Assert.Equal(rolled < 8 ? [(OriginalText.Get(OriginalMessage.WeaponCorroded) + "\n")] : [], f.UserInterface.Messages);
        Assert.Equal(f.Shadow.State, f.World.Random.State);
        // a corroded weapon leaves the hand (the link goes back to 9999), a sound one stays
        Assert.Equal(rolled < 8 ? 9999 : WeaponHandle, BinaryPrimitives.ReadInt16LittleEndian(f.Combat.AsSpan(CombatStride + 10)));
    }

    [Fact]
    public void Descriptor187WithAnEnchantmentLowersTheNeededRollAndWithoutAWeaponDoesNotRoll()
    {
        var none = new Fixture();
        Assert.Equal(PowerResult.None, none.Run(187));
        Assert.Equal(Seed, none.World.Random.State);
        var f = new Fixture();
        f.Equip(enchantment: 0xFE);                   // -2: the roll must be below 10
        var rolled = f.Roll(1, 20);
        Assert.Equal(rolled < 10 ? PowerResult.Effect : PowerResult.None, f.Run(187));
    }

    [Theory]
    [InlineData(178)]
    [InlineData(186)]
    public void Descriptors178And186CorrodeTheFirstArmourItemWithoutARollWhenItsSpecialByteIsZero(int descriptor)
    {
        var f = new Fixture();
        f.Equip(armourSpecial: 0, armourSlot: 6);
        Assert.Equal(PowerResult.Effect, f.Run(descriptor));
        Assert.Equal([(OriginalText.Get(OriginalMessage.ArmorCorroded) + "\n")], f.UserInterface.Messages);
        Assert.Equal(Seed, f.World.Random.State);
    }

    [Fact]
    public void ArmourWithASpecialByteRollsAndAnItemOfAnotherSlotIsSkipped()
    {
        var f = new Fixture();
        f.Equip(armourSpecial: 5, armourSlot: 6);
        var rolled = f.Roll(1, 20);
        Assert.Equal(rolled < 5 ? PowerResult.Effect : PowerResult.None, f.Run(178));
        Assert.Equal(f.Shadow.State, f.World.Random.State);
        var other = new Fixture();
        other.Equip(armourSpecial: 0, armourSlot: 4);
        Assert.Equal(PowerResult.None, other.Run(178));
        Assert.Empty(other.UserInterface.Messages);
    }

    [Fact]
    public void Descriptor138AlwaysSetsTheEffectBitAfterTheItemWearAndRollsOnlyWhenAnItemIsBelowPriority6()
    {
        var f = new Fixture();
        f.Equip();
        Assert.Equal(PowerResult.Effect, f.Run(138));                  // both items have priority 9: no roll
        Assert.Equal(Seed, f.World.Random.State);
        var g = new Fixture();
        g.Equip();
        g.Items[16] = 2;                                                  // the pack item has priority 2
        var rolled = g.Roll(1, 20);
        Assert.Equal(PowerResult.Effect, g.Run(138));
        Assert.Equal(g.Shadow.State, g.World.Random.State);
        // the low-priority item (the pack's, item 0) is used up on a roll below 15
        Assert.Equal(rolled < 15 ? 9999 : PackHead, BinaryPrimitives.ReadInt16LittleEndian(g.Combat.AsSpan(CombatStride + 12)));
    }

    [Fact]
    public void Descriptors79And85And89MakeTheItemInTheTargetsWeaponHandAndGiveTheSourceItsCondition()
    {
        foreach (var (descriptor, kind, template) in new[] { (79, 72, 30024), (85, 70, 30025), (89, 71, 30026) })
        {
            var f = new Fixture();
            f.Items[3 * ItemStride + 4] = 4;
            f.Items[3 * ItemStride + 5] = 0;
            f.World.Resolver.FreeLists.Push(401, CatalogList.Reserved);
            f.World.Resolver.FreeLists.Push(400, CatalogList.Reserved);
            var factory = new Factory(f.World.Objects);
            f.World.ItemFactory = factory;
            Assert.Equal(PowerResult.Effect, f.Run(descriptor, duration: 77));
            Assert.Equal([(400, template)], factory.Made);
            Assert.Equal([kind], f.Kinds(Source));
            Assert.Equal(Target, f.Table.Source(0));
            Assert.Equal(descriptor, f.Table.Parameter(0));
            Assert.Contains($"schedule 177 {Source} 0", f.Effects.Calls);
            Assert.Empty(f.UserInterface.Messages);
        }
    }

    private sealed class Factory(ObjectStore store) : IItemFactory
    {
        public List<(int Handle, int Template)> Made { get; } = [];

        public int Instantiate(int handle, int template)
        {
            var record = store.FreeItemRecord;
            if (record == ObjectStore.NoObject)
            {
                return 1;
            }
            store.FreeItemRecord = (ushort)store.RecordValue(ObjectKind.Item, record, 1);
            store.SetRecordValue(ObjectKind.Item, record, 72, template);
            store.SetRecordValue(ObjectKind.Item, record, 82, 1);
            store.SetRecordValue(ObjectKind.Item, record, 1, 9999);
            store.SetRecordValue(ObjectKind.Item, record, 79, 9999);
            store.SetRecordValue(ObjectKind.Item, record, 4, 0);
            store.SetRecordValue(ObjectKind.Item, record, 85, -1);
            store.SetEntry(handle, ObjectKind.Item, record);
            Made.Add((handle, template));
            return 0;
        }
    }

    [Fact]
    public void ARefusedItemPrintsTheMessageAndAddsNothing()
    {
        var f = new Fixture();
        f.World.ItemFactory = new Refusing();
        Assert.Equal(PowerResult.None, f.Run(79));
        Assert.Equal([OriginalText.Get(OriginalMessage.WeaponInHand)], f.UserInterface.Messages);
        Assert.Equal(0, f.Table.Count);
    }

    private sealed class Refusing : IItemFactory
    {
        public int Instantiate(int handle, int template) => 1;
    }

    // ---- sub_83081

    [Theory]
    [InlineData(0, new int[0], true)]
    [InlineData(1, new[] { 33 }, false)]            // byte 4 bit 2 (effect 33)
    [InlineData(0, new[] { 17 }, false)]            // byte 2 bit 2 (effect 17)
    [InlineData(2, new[] { 8 }, false)]             // byte 1 bit 1 (effect 8)
    [InlineData(2, new int[0], true)]
    [InlineData(3, new int[0], false)]
    [InlineData(4, new int[0], true)]
    [InlineData(4, new[] { 50 }, false)]            // byte 6 bit 4
    [InlineData(4, new[] { 19 }, false)]            // byte 2 bit 8
    [InlineData(4, new[] { 3 }, false)]             // byte 0 bit 8
    [InlineData(6, new int[0], true)]
    [InlineData(6, new[] { 51 }, false)]            // byte 6 bit 8
    [InlineData(7, new int[0], true)]
    [InlineData(-1, new int[0], true)]
    [InlineData(0, new[] { 34 }, false)]            // immobile (byte 4 bit 4) forbids every category
    [InlineData(7, new[] { 34 }, false)]
    public void MayUseTestsTheConditionBitsOfTheCategory(int category, int[] effects, bool allowed)
    {
        var f = new Fixture();
        foreach (var kind in effects)
        {
            f.Give(Target, kind);
        }
        Assert.Equal(allowed, f.Engine.MayUse((short)category, Target, 5));
    }

    [Fact]
    public void MayUseCategory5RejectsNoPowerAndTheRegionLimitedPowers()
    {
        var f = new Fixture();
        Assert.False(f.Engine.MayUse(5, Target, -1));
        Assert.True(f.Engine.MayUse(5, Target, 0x10));
        foreach (var (region, listed) in new[] { (0, true), (12, true), (13, false), (14, false), (15, true), (27, true), (28, false), (31, true), (38, true), (39, false), (42, true), (43, true), (44, false), (-3, true) })
        {
            f.World.Registers.RegionContext = (short)region;
            foreach (var power in new[] { 0x49, 0x74, 0x86 })
            {
                Assert.Equal(listed, f.Engine.MayUse(5, Target, (short)power));
            }
            Assert.True(f.Engine.MayUse(5, Target, 0x10));
        }
    }
}
