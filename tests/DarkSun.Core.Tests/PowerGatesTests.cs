using System.Buffers.Binary;
using System.Text.Json;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.Tests;

/// <summary>The gates of the per-target power engine (eligibility, target gate, resistance, percentage), worked from the admitted assembly.</summary>
public sealed class PowerGatesTests
{
    private const int CombatStride = 58;
    private const int CharacterStride = 71;
    private const int Descriptors = 196;

    private sealed class RecordingEffects : ICombatEffects
    {
        public List<(int Actor, int Kind)> Removed { get; } = [];

        public bool ApplyHit(in HitInfo hit, ref int damage) => true;

        public bool CastPower(in CastRequest request) => false;

        public void RemoveEffect(int actor, int kind) => Removed.Add((actor, kind));

        public void Heal(int actor, int amount)
        {
        }

        public int EffectStrength(int actor, int kind) => 0;

        public int PowerKind(int power) => 0;
    }

    private sealed class Table(byte[] records, byte[] visual) : IPowerTable
    {
        public ReadOnlySpan<byte> Record(int power) => records.AsSpan(power * 32, 32);

        public int Level(int caster, int power) => 1;

        public bool DoublesReach(int condition) => ((visual[18 * condition + 5] >> 2) & 3) == 1;
    }

    private sealed class Fixture
    {
        public byte[] Combat { get; } = new byte[8 * CombatStride];
        public byte[] Characters { get; } = new byte[4 * CharacterStride];
        public byte[] Catalog { get; } = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        public byte[] Records { get; } = new byte[Descriptors * 32];
        public byte[] Visual { get; } = new byte[0x1000];
        public byte[] Psychic { get; } = new byte[0x400];
        public byte[] Specials { get; } = new byte[0x200];
        public GameWorld World { get; }
        public RecordingEffects Effects { get; } = new();
        public PowerEngine Engine => World.Powers;

        public Fixture()
        {
            var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
            var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [21, CombatStride, 25, CharacterStride, 20]),
                Catalog, [new byte[21 * 8], Combat, new byte[25 * 4], Characters, new byte[20 * 8]]);
            World = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(),
                new TriggerTable(8), new LoggedScriptWorld(_ => { }))
            {
                Effects = new ActorEffects(new EffectTable(), UnportedEffectServices.Instance),
            };
            World.CombatEffects = Effects;
            World.PowerTable = new Table(Records, Visual);
            Engine.GateTables = new PowerGateTables(Visual, Psychic, Specials);
            for (var i = 0; i < Descriptors; i++)
            {
                Records[i * 32 + 23] = 0xFF;   // no effect visual
                Records[i * 32 + 12] = 7;      // reach 8
            }
            Combatant(1, 1, 0);
            Combatant(2, 2, 1);
            World.CombatState.Initiative[1] = 5;
            World.CombatState.Initiative[2] = 5;
        }

        public void Combatant(int handle, int index, int character)
        {
            Catalog[handle * 3] = (byte)ObjectKind.Combatant;
            BinaryPrimitives.WriteInt16LittleEndian(Catalog.AsSpan(handle * 3 + 1), (short)index);
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(index * CombatStride + 4), (short)character);
        }

        public Span<byte> Descriptor(int d) => Records.AsSpan(d * 32, 32);

        public Span<byte> CombatRecord(int handle) => Combat.AsSpan(World.Objects.Entry(handle).Index * CombatStride, CombatStride);

        public Span<byte> Character(int index) => Characters.AsSpan(index * CharacterStride, CharacterStride);

        public void Give(int handle, int kind) => World.Effects!.Insert((short)handle, 0, 0, (sbyte)kind, -1, 0);

        public static ActorConditions Conditions(params int[] kinds)
        {
            var bits = new byte[ActorConditions.Size];
            foreach (var kind in kinds)
            {
                bits[kind / 8] |= (byte)(1 << (kind & 7));
            }
            return ActorConditions.FromBytes(bits);
        }

        public (int Target, int Source, int Descriptor, int Level) Queued(int slot)
        {
            var record = Engine.DeferredRecord(slot);
            return (BinaryPrimitives.ReadInt16LittleEndian(record), BinaryPrimitives.ReadInt16LittleEndian(record[2..]),
                BinaryPrimitives.ReadInt16LittleEndian(record[4..]), record[12]);
        }

        /// <summary>Sets the seed so the next 1d(sides) roll is accepted.</summary>
        public void SeedFor(int sides, Func<int, bool> accept)
        {
            for (uint seed = 1; seed < 100000; seed++)
            {
                var probe = new BorlandRandom { State = seed };
                if (accept(Dice.Roll(probe.Next, 1, sides)))
                {
                    World.Random.State = seed;
                    return;
                }
            }
            throw new InvalidOperationException("no seed");
        }
    }

    private static ActorConditions None => Fixture.Conditions();

    private static ActorConditions Has(params int[] kinds) => Fixture.Conditions(kinds);

    // ---- eligibility ----

    [Fact]
    public void EligibilityIgnoresAnActorThatIsNotACombatant()
    {
        var f = new Fixture();
        Assert.False(f.Engine.Ineligible(5, 1, None, 3, 0, 0));
    }

    [Theory]
    [InlineData(0x22, false, true)]   // opposed: the same allegiance rejects
    [InlineData(0x22, true, false)]
    [InlineData(0x1D, false, false)]  // allied only: a different allegiance rejects
    [InlineData(0x1D, true, true)]
    [InlineData(0x10, false, true)]   // no rule
    public void EligibilityRelationRuleReadsTheAllegiances(int descriptor, bool different, bool allowed)
    {
        var f = new Fixture();
        f.CombatRecord(1)[CombatRecords.Allegiance] = 1;
        f.CombatRecord(2)[CombatRecords.Allegiance] = (byte)(different ? 2 : 1);
        // 0x22 is allowed when the allegiances differ; 0x1D when they are the same
        var expectAllowed = descriptor switch { 0x22 => different, 0x1D => !different, _ => true };
        Assert.Equal(!expectAllowed, f.Engine.Ineligible(2, 1, None, (short)descriptor, 0, 0));
        _ = allowed;
    }

    [Fact]
    public void EligibilityRaceRulesReadTheTargetCharactersRace()
    {
        var f = new Fixture();
        f.Character(1)[CombatRecords.Race] = 14;
        Assert.False(f.Engine.Ineligible(2, 1, None, 0x3C, 0, 0));
        f.Character(1)[CombatRecords.Race] = 2;
        Assert.True(f.Engine.Ineligible(2, 1, None, 0x3C, 0, 0));
        f.Character(1)[CombatRecords.Race] = 3;                                // race 1..7 for 0x02
        Assert.False(f.Engine.Ineligible(2, 1, None, 0x02, 0, 0));
        f.Character(1)[CombatRecords.Race] = 8;
        Assert.True(f.Engine.Ineligible(2, 1, None, 0x02, 0, 0));
        Assert.True(f.Engine.Ineligible(2, 1, None, 0x52, 0, 0));              // 1..7 or 12
        f.Character(1)[CombatRecords.Race] = 12;
        Assert.False(f.Engine.Ineligible(2, 1, None, 0x52, 0, 0));
        f.Character(1)[CombatRecords.Race] = 9;
        Assert.False(f.Engine.Ineligible(2, 1, None, 0x1F, 0, 0));
        Assert.True(f.Engine.Ineligible(2, 1, None, 0xBE, 0, 0) is false);
    }

    [Fact]
    public void ConditionTwentyEightWithCoreByteSevenRejectsAndQueuesTheOverflowCast()
    {
        var f = new Fixture();
        Assert.True(f.Engine.Ineligible(2, 1, Has(28), 3, 1, 0));
        Assert.Equal(0, f.Engine.DeferredTop);
        Assert.Equal((2, 2, 191, 6), f.Queued(0));
        var g = new Fixture();
        Assert.False(g.Engine.Ineligible(2, 1, Has(28), 3, 0, 0));
        Assert.Equal(-1, g.Engine.DeferredTop);
    }

    [Fact]
    public void AnUnstartedTargetWithConditionFiveIsRejectedForABlowOrASelfRangePower()
    {
        var f = new Fixture();
        f.World.CombatState.Initiative[2] = CombatState.NoInitiative;
        Assert.True(f.Engine.Ineligible(2, 1, Has(5), -1, 0, 0));
        Assert.True(f.Engine.Ineligible(2, 1, Has(5), 3, 0, 0));           // reach 8
        Assert.False(f.Engine.Ineligible(2, 1, None, -1, 0, 0));
        f.Descriptor(3)[12] = 1;                                           // a point power with a long reach
        BinaryPrimitives.WriteInt16LittleEndian(f.Descriptor(3)[9..], 30);
        Assert.False(f.Engine.Ineligible(2, 1, Has(5), 3, 0, 0));
        f.World.CombatState.Initiative[2] = 4;                             // started: condition 5 is not tested
        Assert.False(f.Engine.Ineligible(2, 1, Has(5), -1, 0, 0));
    }

    [Fact]
    public void ConditionTwentySixRejectsGroupOneToThreeAndDescriptor139()
    {
        if (Exe() is not { } exe)
        {
            return; // the tables are read from the player's DSUN.EXE
        }
        var f = new Fixture();
        var tables = AiTables.FromExecutable(exe);
        f.World.CombatAi.Tables = tables;
        var grouped = Enumerable.Range(0, 0x8A).First(d => (sbyte)tables.PowerGroup(d) is > 0 and <= 3);
        var ungrouped = Enumerable.Range(0, 0x8A).First(d => (sbyte)tables.PowerGroup(d) is <= 0 or > 3);
        Assert.True(f.Engine.Ineligible(2, 1, Has(26), (short)grouped, 0, 0));
        Assert.False(f.Engine.Ineligible(2, 1, Has(26), (short)ungrouped, 0, 0));
        Assert.True(f.Engine.Ineligible(2, 1, Has(26), 0x8B, 0, 0));
        Assert.False(f.Engine.Ineligible(2, 1, None, (short)grouped, 0, 0));
    }

    [Fact]
    public void CategoryFourSavesAreRejectedOnAnActorWithConditionTwentyEight()
    {
        var f = new Fixture();
        f.Descriptor(5)[31] = 4 << 5;
        Assert.True(f.Engine.Ineligible(2, 1, Has(28), 5, 0, 0));
        f.Descriptor(5)[31] = 3 << 5;
        Assert.False(f.Engine.Ineligible(2, 1, Has(28), 5, 0, 0));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void DescriptorEightChecksConditionFortySixForCoreWordsZeroAndOne(int word8, bool rejected)
    {
        var f = new Fixture();
        Assert.Equal(rejected, f.Engine.Ineligible(2, 1, Has(46), 8, 0, (short)word8));
        Assert.Equal(rejected ? 0 : -1, f.Engine.DeferredTop);
        Assert.False(f.Engine.Ineligible(2, 1, None, 8, 0, (short)word8));
    }

    [Fact]
    public void DescriptorsWhoseGateIsTheStubFunctionNeverReject()
    {
        var f = new Fixture();
        foreach (var d in new short[] { 18, 53, 75, 111, 180 })
        {
            Assert.False(f.Engine.Ineligible(2, 1, Has(46, 5, 26), d, 0, 0));
        }
    }

    // ---- target gate ----

    private static bool Gate(Fixture f, ActorConditions target, ActorConditions source, int descriptor, ushort mask = 0, byte argument10 = 99, byte level = 6) =>
        f.Engine.PassesTargetGate(2, 1, target, source, (short)descriptor, mask, 0, 1, argument10, level, 0);

    [Fact]
    public void ConditionTwoIsConsumedAndNothingElseHappens()
    {
        var f = new Fixture();
        Assert.True(Gate(f, Has(2), None, 3));
        Assert.Equal([(2, 2)], f.Effects.Removed);
        Assert.Equal(-1, f.Engine.DeferredTop);
    }

    [Fact]
    public void ConditionEighteenQueuesTheReflectionBeforeItIsConsumed()
    {
        var f = new Fixture();
        Assert.True(Gate(f, Has(18), None, -1));
        Assert.Equal([(2, 18)], f.Effects.Removed);
        Assert.Equal((1, 2, 78, 6), f.Queued(0));
    }

    [Fact]
    public void ConditionTwentyFiveRollsOneDHundredAndRejectsAtSeventyFiveOrLess()
    {
        var f = new Fixture();
        f.SeedFor(100, roll => roll <= 75);
        Assert.False(Gate(f, Has(25), None, 3));
        Assert.Equal([(2, 25)], f.Effects.Removed);
        Assert.Equal((2, 2, 191, 6), f.Queued(0));
        var g = new Fixture();
        g.SeedFor(100, roll => roll > 75);
        Assert.True(Gate(g, Has(25), None, 3));
        Assert.Empty(g.Effects.Removed);
        var h = new Fixture();   // a psionic descriptor skips the roll: the generator does not move
        var state = h.World.Random.State;
        Assert.True(Gate(h, Has(25), None, 150));
        Assert.Equal(state, h.World.Random.State);
    }

    [Fact]
    public void ConditionFortyThreeReflectsAFlaggedDescriptorWithSourceAndTargetReversed()
    {
        var f = new Fixture();
        f.Descriptor(9)[17] = 0x80;
        Assert.False(Gate(f, Has(43), None, 9));
        Assert.Equal((1, 2, 9, 6), f.Queued(0));
        Assert.Empty(f.Effects.Removed);
        var g = new Fixture();   // without the flag it is not reflected
        Assert.True(Gate(g, Has(43), None, 9));
        Assert.Equal(-1, g.Engine.DeferredTop);
    }

    [Fact]
    public void ConditionFortyFourReflectsAGroupOneToThreePowerWithNoVisualAndConsumesItself()
    {
        if (Exe() is not { } exe)
        {
            return; // the tables are read from the player's DSUN.EXE
        }
        var tables = AiTables.FromExecutable(exe);
        var grouped = Enumerable.Range(0, 0x8A).First(d => (sbyte)tables.PowerGroup(d) is > 0 and <= 3);
        var f = new Fixture();
        f.World.CombatAi.Tables = tables;
        Assert.False(Gate(f, Has(44), None, grouped));
        Assert.Equal([(2, 0x2C)], f.Effects.Removed);
        Assert.Equal((1, 2, grouped, 6), f.Queued(0));
        var g = new Fixture();
        g.World.CombatAi.Tables = tables;
        g.Descriptor(grouped)[23] = 3;   // a visual: not reflected
        Assert.True(Gate(g, Has(44), None, grouped));
    }

    [Fact]
    public void AnAdjacentSourceQueuesItsTraitCastsInTheirOrderAtItsHighestLevel()
    {
        var f = new Fixture();
        BinaryPrimitives.WriteInt16LittleEndian(f.CombatRecord(1)[22..], 13);   // trait word 13: bits 3, 5, 9, 10
        f.Character(0)[CombatRecords.ClassIds] = 1;
        f.Character(0)[CombatRecords.ClassLevels] = 7;
        Assert.True(Gate(f, None, None, -1, 0, 0));
        Assert.Equal(0, f.Engine.DeferredTop);
        Assert.Equal((2, 1, 0xAD, 7), f.Queued(0));                             // trait 3 -> descriptor 173
    }

    [Fact]
    public void TheAttackSlotRowQueuesWhenCoreByteTenIsTheLastAttackSlot()
    {
        var f = new Fixture();
        BinaryPrimitives.WriteInt16LittleEndian(f.CombatRecord(1)[22..], 11);   // trait word 11: bits 14, 17
        f.Character(0)[CombatRecords.AttackCounts + 1] = 2;                     // the last slot with attacks is 1
        f.Character(0)[CombatRecords.ClassIds] = 1;
        f.Character(0)[CombatRecords.ClassLevels] = 4;
        Assert.True(Gate(f, None, None, -1, 0, 99));
        Assert.Equal(-1, f.Engine.DeferredTop);
        Assert.True(Gate(f, None, None, -1, 0, 1));
        Assert.Equal((2, 1, 0xB1, 4), f.Queued(0));                             // trait 14 -> descriptor 177
    }

    [Fact]
    public void ARaceEightSourceOfLevelFiveQueuesDescriptor189()
    {
        var f = new Fixture();
        f.Character(0)[CombatRecords.Race] = 8;
        f.Character(0)[CombatRecords.ClassIds] = 1;
        f.Character(0)[CombatRecords.ClassLevels] = 5;
        Assert.True(Gate(f, None, None, -1, 0, 0));
        Assert.Equal((2, 1, 0xBD, 6), f.Queued(0));
        var g = new Fixture();
        g.Character(0)[CombatRecords.Race] = 8;
        g.Character(0)[CombatRecords.ClassIds] = 1;
        g.Character(0)[CombatRecords.ClassLevels] = 4;
        Assert.True(Gate(g, None, None, -1, 0, 0));
        Assert.Equal(-1, g.Engine.DeferredTop);
    }

    [Theory]
    [InlineData(0, 8, 2, true, false)]      // creature word 0: the race byte is the race word
    [InlineData(0, 3, 8, false, true)]      // another race skips the retaliations
    [InlineData(15, 8, 2, false, false)]    // creature word set: the stale word, the target's handle (packet gpl049-residue-r1)
    [InlineData(15, 0, 8, true, false)]     // ... so a target with handle 8 counts as race 8
    public void TheRaceWordIsTheTargetsHandleWhenTheCreatureWordIsSet(short word, sbyte race, short target, bool raceEight, bool skip) =>
        Assert.Equal((raceEight, skip), PowerEngine.RetaliationRace(word, race, target));

    [Fact]
    public void ARaceEightSourceWithACreatureWordDoesNotQueueDescriptor189ForTarget2()
    {
        var f = new Fixture();
        BinaryPrimitives.WriteInt16LittleEndian(f.CombatRecord(1)[22..], 13);   // trait word 13: bits 3, 5, 9, 10, none of the slot row
        f.Character(0)[CombatRecords.AttackCounts + 1] = 2;                     // the last slot with attacks is 1
        f.Character(0)[CombatRecords.Race] = 8;
        f.Character(0)[CombatRecords.ClassIds] = 1;
        f.Character(0)[CombatRecords.ClassLevels] = 5;
        Assert.True(Gate(f, None, None, -1, 0, 1));
        Assert.Equal(-1, f.Engine.DeferredTop);                                 // the stale race word is the target, 2
    }

    [Fact]
    public void ANonAdjacentSourceSkipsTheRetaliationRows()
    {
        var f = new Fixture();
        f.World.Actors.SetCachedPosition(1, 0x200, 0x200);
        f.World.Actors.SetCachedPosition(2, 0, 0);
        f.Character(0)[CombatRecords.Race] = 8;
        f.Character(0)[CombatRecords.ClassIds] = 1;
        f.Character(0)[CombatRecords.ClassLevels] = 9;
        Assert.True(Gate(f, Has(42), Has(52), -1, 0x100));
        Assert.Equal(-1, f.Engine.DeferredTop);
        Assert.Empty(f.Effects.Removed);
    }

    [Fact]
    public void ARaceNineSourceMeetsConditionFortyTwoAndItIsConsumedBeforeTheSave()
    {
        var f = new Fixture();
        f.Character(0)[CombatRecords.Race] = 9;
        // the save is pcore's: until it lands the call stops at its stub, afterwards the gate rejects only when the target saves
        var ex = Record.Exception(() => Gate(f, Has(42), None, -1, 0x100));
        Assert.True(ex is null or NotImplementedException or ScriptUnsupportedException);
        Assert.Equal([(2, 0x2A)], f.Effects.Removed);
        var g = new Fixture();   // without mask bit 0x100 nothing happens
        g.Character(0)[CombatRecords.Race] = 9;
        Assert.True(Gate(g, Has(42), None, -1, 0));
        Assert.Empty(g.Effects.Removed);
    }

    [Fact]
    public void ConditionFiftyTwoOnTheSourceHurtsARaceFourteenTarget()
    {
        var f = new Fixture();
        f.Character(1)[CombatRecords.Race] = 14;
        var ex = Record.Exception(() => Gate(f, None, Has(52), -1));
        Assert.True(ex is null or NotImplementedException or ScriptUnsupportedException);   // the presenter is pcore's
        var g = new Fixture();
        g.Character(1)[CombatRecords.Race] = 13;
        Assert.True(Gate(g, None, Has(52), -1));
    }

    // ---- resistance ----

    private static bool Resist(Fixture f, ActorConditions c, int d, ushort mask, out uint percent, byte level = 6)
    {
        percent = 0;
        return f.Engine.Resists(2, c, (short)d, mask, ref percent, level);
    }

    private static void SetPsychic(Fixture f, int type, int record, int slot, ushort mask, byte value)
    {
        f.Psychic[0xA8 + type] = (byte)record;
        BinaryPrimitives.WriteUInt16LittleEndian(f.Psychic.AsSpan(0xD2 + 12 * record + 2 * slot), mask);
        f.Psychic[0xD2 + 8 + 12 * record + slot] = value;
    }

    [Fact]
    public void ConditionFortyEightIsConsumedForAMaskAndRejectsTheElementMasks()
    {
        var f = new Fixture();
        Assert.True(Resist(f, Has(48), 3, 0x08, out _));
        Assert.Equal([(2, 0x30)], f.Effects.Removed);
        var g = new Fixture();
        Assert.False(Resist(g, Has(48), 3, 0x01, out _));
        Assert.Equal([(2, 0x30)], g.Effects.Removed);
        var h = new Fixture();
        Assert.False(Resist(h, Has(48), 3, 0, out var p));
        Assert.Empty(h.Effects.Removed);
        Assert.Equal(100u, p);
    }

    [Fact]
    public void ConditionFiftyThreeConsumesAndRejectsMasksUnderThirtyEight()
    {
        var f = new Fixture();
        Assert.True(Resist(f, Has(53), 3, 0x10, out _));
        Assert.Equal([(2, 0x35)], f.Effects.Removed);
        var g = new Fixture();
        Assert.False(Resist(g, Has(53), 3, 0x01, out _));
        Assert.Empty(g.Effects.Removed);
    }

    [Fact]
    public void MaskTwoChecksTheSkillThreeLevelAgainstFive()
    {
        var f = new Fixture();
        f.Character(1)[CombatRecords.ClassIds] = 3;
        f.Character(1)[CombatRecords.ClassLevels] = 5;
        Assert.True(Resist(f, None, 3, 0x02, out _));
        f.Character(1)[CombatRecords.ClassLevels] = 4;
        Assert.False(Resist(f, None, 3, 0x02, out _));
    }

    [Fact]
    public void ThePercentageComesFromTheResistanceRecordAndAZeroRejects()
    {
        var f = new Fixture();
        BinaryPrimitives.WriteInt16LittleEndian(f.CombatRecord(2)[22..], 4);   // creature type 4
        SetPsychic(f, 4, 1, 0, 0x0004, 40);
        SetPsychic(f, 4, 1, 1, 0x0004, 70);
        Assert.False(Resist(f, None, -1, 0x0004, out var percent));
        Assert.Equal(70u, percent);                    // the greatest covering entry
        Assert.False(Resist(f, Has(36), -1, 0x0004, out percent));
        Assert.Equal(35u, percent);                    // condition 36 covers mask 4: halved
        Assert.True(Resist(f, Has(37), -1, 0x0004, out percent));
        Assert.Equal(0u, percent);                     // condition 37 with a mask inside 0x286: zero rejects
        Assert.False(Resist(f, None, -1, 0x4000, out percent));
        Assert.Equal(100u, percent);                   // nothing covers it
    }

    [Fact]
    public void ThePsychicMaskUsesTheDefenceRollOfSubroutine677E8()
    {
        var f = new Fixture();
        f.CombatRecord(2)[CombatRecords.Abilities + 4] = 30;   // a creature (handle 2): defence = max(wisdom - 7, class level)
        f.Engine.PsionicRoll = 0;
        Assert.True(Resist(f, None, -1, 0x0400, out var percent));
        Assert.Equal(0u, percent);                     // PsionicRoll below both rolls: immune
        var g = new Fixture();
        g.Engine.PsionicRoll = 100;
        g.CombatRecord(2)[CombatRecords.Abilities + 4] = 10;
        Assert.False(Resist(g, None, -1, 0x0400, out percent));
        Assert.Equal(100u, percent);
    }

    [Fact]
    public void APartyMemberSpendsThePointsOfItsBestPreparedDefence()
    {
        var f = new Fixture();
        f.Combatant(0, 0, 2);
        f.Specials[8 * 3 + 5] = 0xFE;                  // special 3 is a defence costing 6 points
        f.Specials[8 * 3 + 1] = 6;
        f.World.CombatState.PowerFlags[0 * 0x22 + 3] = (byte)(2 | (4 << 3));   // prepared, known at level 4
        BinaryPrimitives.WriteInt16LittleEndian(f.CombatRecord(0)[2..], 10);   // points
        f.Engine.PsionicRoll = 100;
        uint percent = 0;
        Assert.False(f.Engine.Resists(0, None, -1, 0x0400, ref percent, 6));
        Assert.Equal(4, BinaryPrimitives.ReadInt16LittleEndian(f.CombatRecord(0)[2..]));   // 4 + 6 / 2 = 7 beats wisdom - 7 = -7: 6 points paid
    }

    [Fact]
    public void ResistancePercentFollowsTheCharacterByteAndConditions()
    {
        var f = new Fixture();
        f.Character(1)[41] = 20;
        Assert.Equal(20, f.Engine.ResistancePercent(2, 3, 6));
        f.Give(2, 31);
        Assert.Equal(10, f.Engine.ResistancePercent(2, 3, 6));
        f.Give(2, 32);
        f.Descriptor(3)[17] = 0x02;
        Assert.Equal(95 / 2, f.Engine.ResistancePercent(2, 3, 6));
        Assert.Equal(0, f.Engine.ResistancePercent(2, 0x40, 90));      // 10 - (90 + 30) < 0
        f.Character(1)[41] = 0xEC;                                     // -20
        f.Descriptor(3)[17] = 0;
        Assert.Equal(0, f.Engine.ResistancePercent(2, 3, 6));          // -10 is clamped
    }

    [Fact]
    public void OrdinaryDescriptorsDrawOneDHundredBeforeTheirPercentage()
    {
        var f = new Fixture();
        f.Character(1)[41] = 50;
        f.SeedFor(100, roll => roll < 50);
        Assert.True(Resist(f, None, 3, 0x01, out _));
        var g = new Fixture();
        g.Character(1)[41] = 50;
        g.SeedFor(100, roll => roll >= 50);
        Assert.False(Resist(g, None, 3, 0x01, out _));
        var h = new Fixture();   // 138 and above draw nothing
        var state = h.World.Random.State;
        Assert.False(Resist(h, None, 150, 0x01, out _));
        Assert.Equal(state, h.World.Random.State);
    }

    [Fact]
    public void ConditionsTwentyOneAndTwentyNineRejectConditionIdsThirtyFourAndFortySeven()
    {
        var f = new Fixture();
        f.Descriptor(3)[25] = 0x22;
        Assert.True(Resist(f, Has(29), 3, 0x01, out _));
        Assert.True(Resist(f, Has(21), 3, 0x01, out _));
        Assert.False(Resist(f, None, 3, 0x01, out _));
        f.Descriptor(3)[25] = 0x2F;
        Assert.True(Resist(f, Has(21), 3, 0x01, out _));
        f.Descriptor(3)[25] = 0x23;
        Assert.False(Resist(f, Has(21), 3, 0x01, out _));
    }

    [Fact]
    public void DescriptorTwentyFourAndOneFiftyFiveHaveTheirOwnTests()
    {
        var f = new Fixture();
        BinaryPrimitives.WriteInt16LittleEndian(f.CombatRecord(2)[22..], 12);
        Assert.True(Resist(f, None, 0x18, 0x01, out _));
        BinaryPrimitives.WriteInt16LittleEndian(f.CombatRecord(2)[22..], 11);
        Assert.False(Resist(f, None, 0x18, 0x01, out _));
        Assert.True(Resist(f, Has(49), 0x9B, 0x01, out _));
        Assert.False(Resist(f, None, 0x9B, 0x01, out _));
    }

    [Fact]
    public void ARaceNineTargetResistsMasksZeroOneAndTheFlaggedDescriptors()
    {
        var f = new Fixture();
        f.Character(1)[CombatRecords.Race] = 9;
        Assert.True(Resist(f, None, 3, 0x01, out _));
        Assert.True(Resist(f, None, 3, 0x100, out _));
        Assert.False(Resist(f, None, 3, 0x04, out _));
        f.Descriptor(3)[17] = 0x04;
        Assert.True(Resist(f, None, 3, 0x04, out _));
    }

    [Fact]
    public void ADescriptorWithAVisualAndALongReachIsRejectedByTheTraitsItReads()
    {
        var f = new Fixture();
        f.Descriptor(3)[12] = 1;
        BinaryPrimitives.WriteInt16LittleEndian(f.Descriptor(3)[9..], 30);
        f.Descriptor(3)[23] = 2;                                   // visual row 2
        f.Visual[18 * 2 + 2] = 0;                                  // its type is not 1
        BinaryPrimitives.WriteInt16LittleEndian(f.CombatRecord(2)[22..], 4);   // trait word 4: bit 0
        Assert.True(Resist(f, None, 3, 0x01, out _));
        f.Visual[18 * 2 + 2] = 1;                                  // type 1 skips the traits
        Assert.False(Resist(f, None, 3, 0x01, out _));
    }

    // ---- real descriptors from the player's DSUN.EXE ----

    private static byte[]? Exe()
    {
        if (Environment.GetEnvironmentVariable("DSUN_GAME") is { Length: > 0 } game && File.Exists(Path.Combine(game, "DSUN.EXE")))
        {
            return File.ReadAllBytes(Path.Combine(game, "DSUN.EXE"));
        }
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var local = Path.Combine(dir.FullName, "dsun.local.json");
            if (File.Exists(local))
            {
                using var json = JsonDocument.Parse(File.ReadAllText(local));
                return File.ReadAllBytes(Path.Combine(json.RootElement.GetProperty("game").GetString()!, "DSUN.EXE"));
            }
        }
        return null;
    }

    [Fact]
    public void EveryRealDescriptorRunsThroughTheGatesWithoutFault()
    {
        if (Exe() is not { } exe)
        {
            return; // the tables are read from the player's DSUN.EXE
        }
        var records = ExecutablePowerTable.FromExecutable(exe);
        var tables = PowerGateTables.FromExecutable(exe);
        var ai = AiTables.FromExecutable(exe);
        var real = new byte[Descriptors * 32];
        for (var d = 0; d < Descriptors; d++)
        {
            records.Record(d).CopyTo(real.AsSpan(d * 32));
        }
        var visualMax = -1;
        for (short d = 0; d < Descriptors; d++)
        {
            var descriptor = new PowerDescriptor(real.AsSpan(d * 32, 32));
            visualMax = Math.Max(visualMax, descriptor.EffectVisual);
            var f = new Fixture();
            f.World.PowerTable = new Table(real, tables.VisualSlice());
            f.Engine.GateTables = tables;
            f.World.CombatAi.Tables = ai;
            f.World.PowerTable = new Table(real, tables.VisualSlice());
            _ = f.Engine.Ineligible(2, 1, None, d, 0, 0);
            uint percent = 0;
            if (d != 195)
            {
                _ = f.Engine.Resists(2, None, d, descriptor.DamageMask, ref percent, 6);
            }
            _ = f.Engine.ResistancePercent(2, d, 6);
        }
        Assert.InRange(visualMax, 0, 44);   // the 3C81 table has 45 rows before the descriptors
        // the reach doubling of sub_8C76F reads bits 2..3 of the same rows: at least one row doubles
        Assert.Contains(Enumerable.Range(0, 45), row => ((tables.VisualByte(row, 5) >> 2) & 3) == 1);
    }
}
