using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>The actors' effect list, its conditions and the order of its service calls. Expectations are worked out by hand from
/// the original's code (the captured cases are replayed by DarkSun.Replay.Tests.EffectReplayTests).</summary>
public sealed class EffectTests
{
    private sealed class Services : IEffectServices
    {
        public List<string> Calls { get; } = [];

        public int Clock { get; set; } = 1000;

        public sbyte ClockDivisor { get; set; } = 10;

        public bool Accept { get; set; } = true;

        public void ScheduleExpiry(int due, short owner, byte serial) => Calls.Add($"schedule {due} {owner} {serial}");

        public void CancelExpiry(short owner, byte serial) => Calls.Add($"cancel {owner} {serial}");

        public bool Accepts(short actor, short source, sbyte kind)
        {
            Calls.Add($"accepts {actor} {source} {kind}");
            return Accept;
        }

        public void BeforeRemove(short actor, short kind) => Calls.Add($"before {actor} {kind}");

        public void Recalculate(short actor) => Calls.Add($"recalculate {actor}");

        public void RewriteTimedOwners(short oldHandle, short newHandle) => Calls.Add($"events {oldHandle} {newHandle}");
    }

    private static (ActorEffects Effects, Services Services) World()
    {
        var services = new Services();
        return (new ActorEffects(new EffectTable(), services), services);
    }

    private static short[] Owners(EffectTable table) => [.. Enumerable.Range(0, table.Count).Select(table.Owner)];

    [Fact]
    public void InsertKeepsTheListSortedByOwnerAndNumbersEachOwnersEffectsFromZero()
    {
        var (effects, _) = World();
        effects.Insert(7, 1, 2, 10, -3, 5);
        effects.Insert(3, 0, 0, 11, -1, 0);
        effects.Insert(7, 0, 0, 12, -1, 0);
        var table = effects.Table;
        Assert.Equal([3, 7, 7], Owners(table));
        // a new effect goes in front of its owner's others
        Assert.Equal([11, 12, 10], Enumerable.Range(0, 3).Select(table.Kind));
        Assert.Equal([0, 1, 0], Enumerable.Range(0, 3).Select(table.Serial));
        Assert.Equal(1, table.Source(2));
        Assert.Equal(2, table.Parameter(2));
        Assert.Equal(3, table.Countdown(2));
        Assert.Equal(5, table.Auxiliary(2));
    }

    [Fact]
    public void InsertWithAPositiveDurationQueuesTheExpiryAtTheClockOverTheDivisorPlusTheDuration()
    {
        var (effects, services) = World();
        effects.Insert(4, 0, 0, 35, 120, 0);
        Assert.Equal(["schedule 220 4 0"], services.Calls);
        Assert.Equal(0, effects.Table.Countdown(0));
    }

    [Fact]
    public void ANegativeDurationCountsChargesAndQueuesNothing()
    {
        var (effects, services) = World();
        effects.Insert(4, 0, 0, 1, -300, 0);
        effects.Insert(4, 0, 0, 2, -9999, 0);
        Assert.Empty(services.Calls);
        Assert.Equal((byte)(300 & 255), effects.Table.Countdown(effects.Table.FindKind(4, 1)));
        Assert.Equal((byte)(9999 & 255), effects.Table.Countdown(effects.Table.FindKind(4, 2)));
    }

    [Fact]
    public void AZeroClockDivisorFaults()
    {
        var (effects, services) = World();
        services.ClockDivisor = 0;
        Assert.Throws<ScriptFatalException>(() => effects.Insert(4, 0, 0, 1, 5, 0));
    }

    [Fact]
    public void InsertRefusesAFullListAndAnInsertOfANegativeKindRemovesInstead()
    {
        var (effects, _) = World();
        for (var i = 0; i < EffectTable.Capacity; i++)
        {
            effects.Insert((short)(i / 4), 0, 0, (sbyte)(i % 4 + 1), -1, 0);
        }
        effects.Insert(99, 0, 0, 5, -1, 0);
        Assert.Equal(EffectTable.Capacity, effects.Table.Count);
        effects.Insert(0, 0, 0, -1, -1, 0);
        Assert.Equal(EffectTable.Capacity - 1, effects.Table.Count);
    }

    [Fact]
    public void TheSerialIsTheFirstUnusedOne()
    {
        var (effects, _) = World();
        for (var i = 0; i < 3; i++)
        {
            effects.Insert(9, 0, 0, 1, -1, 0);
        }
        effects.RemoveSerial(9, 1);
        effects.Insert(9, 0, 0, 2, -1, 0);
        Assert.Equal(1, effects.Table.Serial(effects.Table.FindKind(9, 2)));
    }

    [Fact]
    public void LowerBoundIsTheFirstOwnerNotBelowTheHandle()
    {
        var (effects, _) = World();
        foreach (var owner in new short[] { -5, 0, 0, 4, 9, 9, 9, 200 })
        {
            effects.Insert(owner, 0, 0, 1, -1, 0);
        }
        var table = effects.Table;
        Assert.Equal(0, table.LowerBound(-100));
        Assert.Equal(0, table.LowerBound(-5));
        Assert.Equal(1, table.LowerBound(0));
        Assert.Equal(3, table.LowerBound(1));
        Assert.Equal(4, table.LowerBound(9));
        Assert.Equal(7, table.LowerBound(10));
        Assert.Equal(8, table.LowerBound(201));
        Assert.Equal(0, new EffectTable().LowerBound(5));
    }

    [Fact]
    public void ConditionsAreOneBitPerEffectKind()
    {
        var (effects, _) = World();
        effects.Insert(2, 0, 0, 10, -1, 0);
        effects.Insert(2, 0, 0, 10, -1, 0);
        effects.Insert(2, 0, 0, 35, -1, 0);
        effects.Insert(3, 0, 0, 79, -1, 0);
        var conditions = effects.Conditions(2);
        Assert.Equal(0x04, conditions[1]);
        Assert.Equal(0x08, conditions[4]);
        Assert.True(conditions.Has(10) && conditions.Has(35) && !conditions.Has(79));
        Assert.True(effects.Conditions(3).Has(79));
        Assert.Equal(0x80, effects.Conditions(3)[9]);
        Assert.Equal(new byte[ActorConditions.Size], effects.Conditions(1).Bytes.ToArray());
    }

    [Fact]
    public void RemoveSerialCallsTheHookBeforeCompactingThenCancelsTheExpiryAndRecalculates()
    {
        var (effects, services) = World();
        effects.Insert(5, 0, 0, 1, -1, 0);
        effects.Insert(5, 0, 0, 23, -1, 0);
        Assert.True(effects.RemoveSerial(5, 0));
        Assert.Equal(["before 5 1", "cancel 5 0", "recalculate 5"], services.Calls);
        Assert.Equal(1, effects.Table.Count);
        Assert.Equal(23, effects.Table.Kind(0));
        services.Calls.Clear();
        Assert.False(effects.RemoveSerial(5, 0));
        Assert.Empty(services.Calls);
    }

    [Fact]
    public void RemoveKindRemovesEveryInstanceAndRecalculatesOnce()
    {
        var (effects, services) = World();
        effects.Insert(5, 0, 0, 7, -1, 0);
        effects.Insert(5, 0, 0, 8, -1, 0);
        effects.Insert(5, 0, 0, 7, -1, 0);
        effects.Insert(6, 0, 0, 7, -1, 0);
        effects.RemoveKind(5, 7);
        Assert.Equal(["before 5 7", "cancel 5 2", "before 5 7", "cancel 5 0", "recalculate 5"], services.Calls);
        Assert.Equal([5, 6], Owners(effects.Table));
        Assert.Equal(8, effects.Table.Kind(0));
        services.Calls.Clear();
        effects.RemoveKind(5, 9);
        Assert.Empty(services.Calls);
    }

    [Fact]
    public void ApplyCheckedFiltersKindZeroRemovesForANegativeKindAndAsksTheRulesFirst()
    {
        var (effects, services) = World();
        effects.ApplyChecked(1, 0, 0, 0, -1, 0);
        Assert.Empty(services.Calls);
        services.Accept = false;
        effects.ApplyChecked(1, 2, 0, 5, -1, 0);
        Assert.Equal(["accepts 1 2 5"], services.Calls);
        Assert.Equal(0, effects.Table.Count);
        services.Accept = true;
        effects.ApplyChecked(1, 2, 0, 5, -1, 0);
        Assert.Equal(1, effects.Table.Count);
        services.Calls.Clear();
        effects.ApplyChecked(1, 2, 0, -5, -1, 0);
        Assert.Equal(["before 1 5", "cancel 1 0", "recalculate 1"], services.Calls);
        Assert.Equal(0, effects.Table.Count);
    }

    [Fact]
    public void RewriteMovesTheRecordsOfAHandleAndEverythingAboveItToTheNewHandle()
    {
        var (effects, services) = World();
        effects.Insert(2, 0, 0, 1, -1, 0);
        effects.Insert(60, 0, 0, 2, -1, 0);
        effects.Insert(60, 0, 0, 3, -1, 0);
        effects.Rewrite(60, 4);
        Assert.Equal([2, 4, 4], Owners(effects.Table));
        Assert.Equal([1, 2, 3], Enumerable.Range(0, 3).Select(effects.Table.Kind));
        Assert.Equal(["events 60 4"], services.Calls);
        // BUG reproduced: an owner above the old handle is renamed as well
        effects.Insert(90, 0, 0, 9, -1, 0);
        effects.Rewrite(70, 5);
        Assert.Equal([2, 4, 4, 5], Owners(effects.Table));
    }

    [Fact]
    public void ARelocationFollowsTheEffectsOfTheMovedActor()
    {
        var (effects, _) = World();
        IEffectReferences references = effects;
        effects.Insert(300, 0, 0, 1, -1, 0);
        references.Rewrite(300, 12);
        Assert.Equal(12, effects.Table.Owner(0));
    }

    [Fact]
    public void ABlockOfSavedEffectsKeepsItsRecords()
    {
        var block = new byte[EffectTable.BlockSize];
        block[0] = 3;
        block[6] = 35;
        var table = new EffectTable(block, 1);
        Assert.Equal(3, table.Owner(0));
        Assert.Equal(35, table.Kind(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new EffectTable(block, EffectTable.Capacity + 1));
        Assert.Throws<ArgumentException>(() => new EffectTable(new byte[10], 0));
    }

    /// <summary>Combatants at handles 0..7 (8-byte records: allegiance at +0, external id at +6); external ids -10 for 0 and 1, -30
    /// for 2 and 5, -20 for 4, 6 and 7, and 3 has -40.</summary>
    private static (GameWorld World, byte[] Combat) Combatants()
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 72] = 6;
        offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 74] = 0;
        var types = new byte[ObjectLayout.FieldCount];
        types[72] = 0x12;
        types[74] = 0x10;
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var combat = new byte[8 * 8];
        short[] ids = [-10, -10, -30, -40, -20, -30, -20, -20];
        for (var h = 0; h < 8; h++)
        {
            catalog[h * 3] = (byte)ObjectKind.Combatant;
            BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(h * 3 + 1), (short)h);
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(h * 8 + 6), ids[h]);
            combat[h * 8] = 1;
        }
        var store = new ObjectStore(new ObjectLayout(offsets, types, [1, 8, 1, 1, 1]), catalog, [new byte[1], combat, null, null, null]);
        var effects = new ActorEffects(new EffectTable(), new Services());
        effects.Insert(6, 0, 0, 10, -1, 0);
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(),
            new TriggerTable(0), new LoggedScriptWorld(_ => { })) { Effects = effects };
        return (world, combat);
    }

    private static byte[] Allegiances(byte[] combat) => [.. Enumerable.Range(0, 8).Select(h => combat[h * 8])];

    [Fact]
    public void RequestSetAllegianceChangesACombatantFromHandleFourWithoutEffectTen()
    {
        var (world, combat) = Combatants();
        Assert.Equal(0, world.Request(18, 5, 3, 0));
        Assert.Equal(0, world.Request(18, 3, 3, 0));       // below 4
        Assert.Equal(0, world.Request(18, 6, 3, 0));       // effect 10 (condition byte 1 bit 04)
        Assert.Equal([1, 1, 1, 1, 1, 3, 1, 1], Allegiances(combat));
    }

    [Fact]
    public void RequestSetAllegianceBySelectorSkipsTheFailingOnesAndStopsAtAnActorBelowFour()
    {
        var (world, combat) = Combatants();
        world.Request(18, -20, 2, 0);                      // handles 4, 6, 7: 6 has the effect
        Assert.Equal([1, 1, 1, 1, 2, 1, 1, 2], Allegiances(combat));
        world.Request(18, -30, 4, 0);                      // handle 2 comes first and ends the search
        Assert.Equal([1, 1, 1, 1, 2, 1, 1, 2], Allegiances(combat));
        world.Request(18, 0, 4, 0);                        // a selector of 0 is handle 0
        Assert.Equal([1, 1, 1, 1, 2, 1, 1, 2], Allegiances(combat));
    }

    [Fact]
    public void RequestSetAllegianceNeedsTheEffects()
    {
        var (world, _) = Combatants();
        var without = new GameWorld(world.Objects, world.Actors, world.Registers, world.Triggers, new LoggedScriptWorld(_ => { }));
        Assert.Throws<ScriptUnsupportedException>(() => without.Request(18, 5, 3, 0));
    }
}
