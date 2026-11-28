using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Time;

namespace DarkSun.Core.Tests;

/// <summary>
/// The game clock, the timed event queue, the queued-effect pool and time passing (part "pclock"). Expectations are worked out by hand
/// from the original's code (the matched group seg_2267/sub_3287d_night_group.c, sub_3267C, sub_80F62 and the SAVE/24 pool functions).
/// </summary>
public sealed class PowerClockTests
{
    private sealed class Services(GameWorld world) : IEffectServices
    {
        public List<string> Calls { get; } = [];

        public int Clock => world.Time.Clock;

        public sbyte ClockDivisor => world.Time.Divisor;

        public void ScheduleExpiry(int due, short owner, byte serial) => world.Time.ScheduleExpiry(due, owner, serial);

        public void CancelExpiry(short owner, byte serial) => world.Time.CancelExpiry(owner, serial);

        public bool Accepts(short actor, short source, sbyte kind) => true;

        public void BeforeRemove(short actor, short kind) => Calls.Add($"before {actor} {kind}");

        public void Recalculate(short actor) => Calls.Add($"recalculate {actor}");

        public void RewriteTimedOwners(short oldHandle, short newHandle) => world.Time.RewriteOwners(oldHandle, newHandle);
    }

    private sealed class Host : ITimeHost
    {
        public List<string> Calls { get; } = [];

        public void BeginDispatch() => Calls.Add("begin");

        public void EndDispatch() => Calls.Add("end");

        public void ActorFade(short owner, int flag) => Calls.Add($"fade {owner} {flag}");

        public void QueuedEffectEvent(short owner) => Calls.Add($"queued {owner}");

        public void QueuedEffectVisual(short owner, byte kind, int flag) => Calls.Add($"visual {owner} {kind} {flag}");
    }

    private static (GameWorld World, Services Services, Host Host) Make()
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [21, 58, 25, 71, 18]), new byte[8], [new byte[21], new byte[58], new byte[25], new byte[71], new byte[18]]);
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(),
            new TriggerTable(8), new LoggedScriptWorld(_ => { }))
        {
            Effects = new ActorEffects(new EffectTable(), UnportedEffectServices.Instance),
        };
        var services = new Services(world);
        world.Effects!.Services = services;
        var host = new Host();
        world.Time.Host = host;
        return (world, services, host);
    }

    private static byte[] Payload(short owner, byte serial) => [(byte)owner, (byte)(owner >> 8), serial];

    [Fact]
    public void TheClocksAndDivisorsAreTheStartUpValues()
    {
        var (world, _, _) = Make();
        world.Registers.Time = 120;
        world.Engine.Animations.Clock = 64;
        Assert.Equal(120, world.Time.Clock);
        Assert.Equal(1, world.Time.Divisor);
        Assert.Equal(120, world.Time.DividedClock(0));
        Assert.Equal(16, world.Time.DividedClock(1));
    }

    [Fact]
    public void InsertKeepsAscendingDueOrderAndPutsAnEventAfterThoseDueAtTheSameTime()
    {
        var (world, _, _) = Make();
        var queue = world.Time.Queue;
        queue.Insert(0, 50, 7, Payload(1, 0));
        queue.Insert(0, 20, 7, Payload(2, 0));
        queue.Insert(0, 50, 7, Payload(3, 0));
        queue.Insert(0, 35, 6, Payload(4, 0));
        Assert.Equal(4, queue.Count(0));
        Assert.Equal([20, 35, 50, 50], Enumerable.Range(0, 4).Select(i => queue.Due(0, i)));
        Assert.Equal([2, 4, 1, 3], Enumerable.Range(0, 4).Select(i => (int)BitConverter.ToInt16(queue.Payload(0, i))));
        Assert.Equal(7, queue.Kind(0, 0));
        Assert.Equal(6, queue.Kind(0, 1));
    }

    [Fact]
    public void InsertRefusesAKindAboveNineAQueueAboveOneAndAFullQueue()
    {
        var (world, _, _) = Make();
        var queue = world.Time.Queue;
        queue.Insert(0, 1, 10, Payload(1, 0));
        queue.Insert(2, 1, 7, Payload(1, 0));
        Assert.Equal(0, queue.Count(0));
        Assert.Equal(0, queue.Count(1));
        for (var i = 0; i < 120; i++)
        {
            queue.Insert(0, i, 7, Payload((short)i, 0));
        }
        Assert.Equal(100, queue.Count(0));
        queue.Insert(1, 5, 9, Payload(1, 0));
        Assert.Equal(1, queue.Count(1));
        Assert.Equal(9, queue.Kind(1, 0));
    }

    [Fact]
    public void AnEffectsExpiryIsQueuedAtTheClockPlusTheDurationAndRemovesItWhenDue()
    {
        var (world, services, _) = Make();
        world.Registers.Time = 100;
        world.Effects!.Insert(7, 1, 2, 10, 30, 0);
        var queue = world.Time.Queue;
        Assert.Equal(1, queue.Count(0));
        Assert.Equal(130, queue.Due(0, 0));
        Assert.Equal(7, queue.Kind(0, 0));
        Assert.Equal(1, world.Effects.Table.Count);
        world.Time.Advance(29);
        world.Time.Dispatch();
        Assert.Equal(1, world.Effects.Table.Count);
        world.Time.Advance(1);
        world.Time.Dispatch();
        Assert.Equal(0, world.Effects.Table.Count);
        Assert.Equal(0, queue.Count(0));
        Assert.Equal(["before 7 10", "recalculate 7"], services.Calls);
    }

    [Fact]
    public void RemovingAnEffectCancelsItsQueuedExpiryAndLeavesTheOthers()
    {
        var (world, _, _) = Make();
        world.Effects!.Insert(7, 1, 2, 10, 30, 0);
        world.Effects.Insert(7, 1, 2, 11, 40, 0);
        world.Effects.Insert(8, 1, 2, 12, 50, 0);
        var queue = world.Time.Queue;
        Assert.Equal(3, queue.Count(0));
        // the first effect of actor 7 has serial 0 and the second serial 1 (the second goes in front of it)
        Assert.True(world.Effects.RemoveSerial(7, 1));
        Assert.Equal(2, queue.Count(0));
        Assert.Equal([30, 50], Enumerable.Range(0, 2).Select(i => queue.Due(0, i)));
        world.Effects.RemoveKind(8, 12);
        Assert.Equal(1, queue.Count(0));
        Assert.Equal(30, queue.Due(0, 0));
    }

    [Fact]
    public void CancelWithoutAPayloadTakesEveryEventOfTheOwnerAndDispatchesEach()
    {
        var (world, _, host) = Make();
        var queue = world.Time.Queue;
        queue.Insert(0, 10, 3, Payload(5, 0));
        queue.Insert(0, 11, 5, Payload(6, 0));
        queue.Insert(0, 12, 3, Payload(5, 0));
        queue.Insert(1, 13, 3, Payload(5, 0));
        queue.Cancel(5, TimedEventQueue.AnyKind, [], hasPayload: false, flag: 1);
        Assert.Equal(1, queue.Count(0));
        Assert.Equal(0, queue.Count(1));
        Assert.Equal(["fade 5 1", "fade 5 1", "fade 5 1"], host.Calls);
        Assert.Equal(6, BitConverter.ToInt16(queue.Payload(0, 0)));
    }

    [Fact]
    public void CancelWithAPayloadTakesOnlyTheFirstMatchOfAKindSixOrSevenEvent()
    {
        var (world, _, _) = Make();
        var queue = world.Time.Queue;
        queue.Insert(0, 10, 7, Payload(5, 2));
        queue.Insert(0, 11, 7, Payload(5, 2));
        queue.Insert(0, 12, 7, Payload(5, 3));
        world.Time.CancelExpiry(5, 2);
        Assert.Equal(2, queue.Count(0));
        Assert.Equal([11, 12], Enumerable.Range(0, 2).Select(i => queue.Due(0, i)));
        world.Time.CancelExpiry(5, 9);
        Assert.Equal(2, queue.Count(0));
    }

    [Fact]
    public void CancelDoesNothingWhenTheQueueIsDisabled()
    {
        var (world, _, _) = Make();
        var queue = world.Time.Queue;
        queue.Insert(0, 10, 7, Payload(5, 2));
        queue.Enabled = false;
        world.Time.CancelExpiry(5, 2);
        Assert.Equal(1, queue.Count(0));
    }

    [Fact]
    public void DispatchRunsDueEventsOfBothQueuesInsideTheHostBracketAndLeavesLaterOnes()
    {
        var (world, _, host) = Make();
        world.Registers.Time = 50;
        world.Engine.Animations.Clock = 8;
        var queue = world.Time.Queue;
        queue.Insert(0, 50, 3, Payload(1, 0));
        queue.Insert(0, 51, 3, Payload(2, 0));
        queue.Insert(1, 8, 5, Payload(3, 0));
        queue.Insert(1, 9, 5, Payload(4, 0));
        world.Time.Dispatch();
        Assert.Equal(["begin", "fade 1 0", "queued 3", "end"], host.Calls);
        Assert.Equal(1, queue.Count(0));
        Assert.Equal(1, queue.Count(1));
    }

    [Fact]
    public void ADispatchedKindThreeOrFiveEventIsRefusedWithoutAHost()
    {
        var (world, _, _) = Make();
        world.Time.Host = NullTimeHost.Instance;
        world.Time.Queue.Insert(0, 0, 3, Payload(1, 0));
        Assert.Throws<ScriptUnsupportedException>(() => world.Time.Dispatch());
    }

    [Fact]
    public void RewritingOwnersChangesQueueZeroOnly()
    {
        var (world, _, _) = Make();
        var queue = world.Time.Queue;
        queue.Insert(0, 1, 7, Payload(5, 0));
        queue.Insert(0, 2, 3, Payload(6, 0));
        queue.Insert(1, 3, 3, Payload(5, 0));
        world.Effects!.Rewrite(5, 9);
        Assert.Equal(9, BitConverter.ToInt16(queue.Payload(0, 0)));
        Assert.Equal(6, BitConverter.ToInt16(queue.Payload(0, 1)));
        Assert.Equal(5, BitConverter.ToInt16(queue.Payload(1, 0)));
    }

    [Fact]
    public void PassingHoursAddsTheSixteenBitProductOfSixtyToTheClockWithoutDispatching()
    {
        var (world, _, host) = Make();
        world.Registers.Time = 99;
        world.Time.Queue.Insert(0, 100, 3, Payload(1, 0));
        world.Time.PassHours(2);
        Assert.Equal(219, world.Time.Clock);
        Assert.Empty(host.Calls);
        // 600 * 60 wraps in 16 bits: 36000 is -29536
        world.Time.PassHours(600);
        Assert.Equal(219 - 29536, world.Time.Clock);
        world.Time.Advance(-5);
        Assert.Equal(219 - 29536 - 5, world.Time.Clock);
    }

    [Fact]
    public void ThePoolQueuesAUniqueOwnerAndKindUpToItsCapacity()
    {
        var pool = new QueuedEffectPool();
        pool.Add(4, 9);
        pool.Add(4, 9);
        pool.Add(4, 8);
        Assert.Equal(2, pool.Count);
        for (short owner = 10; owner < 200; owner++)
        {
            pool.Add(owner, 1);
        }
        Assert.Equal(QueuedEffectPool.Capacity, pool.Count);
        Assert.Equal(1, pool.Find(4, 8));
        Assert.Equal(-1, pool.Find(4, 7));
    }

    [Fact]
    public void ThePoolRemovesByCompactionAndFindsAHeldBackRecordByItsOriginalKind()
    {
        var pool = new QueuedEffectPool();
        pool.Add(1, 5);
        pool.Add(2, 6);
        pool.Add(3, 7);
        pool.HoldBack(2);
        Assert.Equal(-8, pool.Kind(1));
        Assert.Equal(1, pool.Find(2, 6));
        pool.Remove(2, 6);
        Assert.Equal(2, pool.Count);
        Assert.Equal(3, pool.Owner(1));
        Assert.Equal(7, pool.Kind(1));
        pool.Remove(1, 99);
        Assert.Equal(2, pool.Count);
    }

    [Fact]
    public void ThePoolReleasesOnlyTheHeldBackRecordsOfAnOwnerAndStartsTheirVisuals()
    {
        var host = new Host();
        var pool = new QueuedEffectPool();
        pool.Add(1, 5);
        pool.Add(1, 6);
        pool.Add(2, 7);
        pool.HoldBack(1);
        pool.Add(1, 12);
        pool.Release(1, 3, host);
        Assert.Equal(["visual 1 5 3", "visual 1 6 3"], host.Calls);
        Assert.Equal(2, pool.Count);
        Assert.Equal([2, 1], [pool.Owner(0), pool.Owner(1)]);
        Assert.Equal([7, 12], [pool.Kind(0), pool.Kind(1)]);
    }
}
