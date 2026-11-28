using DarkSun.Core.World;
using DarkSun.Core.World.Time;

namespace DarkSun.Core.Tests;

/// <summary>
/// The visual of a queued effect, an actor's pass over the effect objects around it and an effect object's pass over the creatures in its reach
/// (sub_7E7CD, sub_7E49E, sub_7E21A), worked out by hand from their assembly. The original has no captured case for them.
/// </summary>
public sealed class QueuedEffectVisualsTests
{
    private const int Actor = 1;
    private const int EffectObject = 200;
    private const int Kind = 3;
    private const short Power = 55;

    private static (ChampionRig Rig, QueuedEffectVisuals Visuals, List<string> Applied) Make(int cls = 4, byte strength = 0x62)
    {
        var rig = new ChampionRig();
        var visuals = new QueuedEffectVisuals(rig.World);
        var applied = new List<string>();
        visuals.SelfApplication = (target, power, level, allegiance) => applied.Add($"{target} {power} {level} {allegiance}");
        rig.Row(Kind - 1, Power, cls);
        // the effect object: half sizes 16 x 16, offsets 8, 8, 0 (its centre is its record's position), at (100, 100)
        rig.EffectObject(EffectObject, Kind, 16, 16, strength);
        rig.Actor(EffectObject, 7, (sbyte)8);
        rig.Actor(EffectObject, 8, (sbyte)8);
        rig.Creature(Actor, 100, 100);
        rig.VisibleRecords((100, 100, EffectObject));
        return (rig, visuals, applied);
    }

    [Theory]
    [InlineData(0xFF)]
    [InlineData(-1)]
    [InlineData(-5)]
    [InlineData(300)]
    public void AKindThatIsNoRowDoesNothing(int kind)
    {
        var (_, visuals, applied) = Make();
        visuals.Show(Actor, kind, 6, 4, 0, 0);
        Assert.Empty(applied);
    }

    [Fact]
    public void ARowOfClassZeroDoesNothing()
    {
        var (_, visuals, applied) = Make(cls: 0);
        visuals.Show(Actor, Kind - 1, 6, 4, 0, 0);
        Assert.Empty(applied);
    }

    [Fact]
    public void ModeZeroAppliesTheRowsPowerWhateverItsClass()
    {
        var (_, visuals, applied) = Make(cls: 1);
        visuals.Show(Actor, Kind - 1, 6, 4, 0, 1);
        Assert.Equal(["1 55 6 4"], applied);
    }

    [Theory]
    [InlineData(1, 0, false)]
    [InlineData(1, 1, false)]
    [InlineData(2, 0, true)]
    [InlineData(2, 1, false)]
    [InlineData(3, 0, false)]
    [InlineData(3, 1, true)]
    [InlineData(4, 0, true)]
    [InlineData(4, 1, true)]
    [InlineData(15, 0, true)]
    public void ModeOneAppliesAgainExceptForTheOneTimeClasses(int cls, int flag, bool runs)
    {
        var (_, visuals, applied) = Make(cls);
        visuals.Show(Actor, Kind - 1, 6, 4, 1, flag);
        Assert.Equal(runs ? 1 : 0, applied.Count);
    }

    [Fact]
    public void ModeTwoRemovesTheOwnersEffectsThatCarryThePower()
    {
        var (rig, visuals, applied) = Make();
        rig.World.Effects!.Insert(Actor, 0, Power, 9, -1, 0);
        rig.World.Effects.Insert(Actor, 0, 7, 10, -1, 0);
        rig.World.Effects.Insert(2, 0, Power, 11, -1, 0);
        visuals.Show(Actor, Kind - 1, 6, 4, 2, 0);
        Assert.Empty(applied);
        Assert.Equal(2, rig.Table.Count);
        Assert.Equal([10, 11], Enumerable.Range(0, 2).Select(rig.Table.Kind));
    }

    [Fact]
    public void AnUnknownModeDoesNothing()
    {
        var (_, visuals, applied) = Make();
        visuals.Show(Actor, Kind - 1, 6, 4, 3, 0);
        visuals.Show(Actor, Kind - 1, 6, 4, -1, 0);
        Assert.Empty(applied);
    }

    [Fact]
    public void AnActorNearAnEffectObjectStartsItsVisualOnceAndQueuesIt()
    {
        var (rig, visuals, applied) = Make();
        visuals.Contact(Actor, 0);
        // strength 0x62: level 2, allegiance 3
        Assert.Equal(["1 55 2 3"], applied);
        var pool = rig.World.Time.Pool;
        Assert.Equal(1, pool.Count);
        Assert.Equal(1, pool.Owner(0));
        Assert.Equal(Kind - 1, pool.Kind(0));
    }

    [Fact]
    public void ASecondPassTakesTheHeldBackRecordUpAgainAndRunsTheVisualAgain()
    {
        var (rig, visuals, applied) = Make();
        visuals.Contact(Actor, 0);
        visuals.Contact(Actor, 0);
        Assert.Equal(["1 55 2 3", "1 55 2 3"], applied);
        var pool = rig.World.Time.Pool;
        Assert.Equal(1, pool.Count);
        Assert.Equal(Kind - 1, pool.Kind(0));
    }

    [Fact]
    public void AnActorThatLeftHasItsRecordReleasedAndItsEffectsRemoved()
    {
        var (rig, visuals, applied) = Make();
        visuals.Contact(Actor, 0);
        rig.World.Effects!.Insert(Actor, 0, Power, 9, -1, 0);
        rig.World.Actors.SetCachedPosition(Actor, 600, 600);
        applied.Clear();
        visuals.Contact(Actor, 0);
        Assert.Empty(applied);
        Assert.Equal(0, rig.World.Time.Pool.Count);
        Assert.Equal(0, rig.Table.Count);
    }

    [Fact]
    public void AnObjectWithoutAKindIsNotAContact()
    {
        var (rig, visuals, applied) = Make();
        rig.Actor(EffectObject, 14, (byte)0);
        visuals.Contact(Actor, 0);
        Assert.Empty(applied);
        Assert.Equal(0, rig.World.Time.Pool.Count);
    }

    [Fact]
    public void AnEffectObjectStartsTheVisualOfTheCreaturesInReach()
    {
        var (rig, visuals, applied) = Make();
        rig.Creature(2, 400, 400);
        Assert.True(visuals.ContactPass(0, timed: false));
        Assert.Equal(["1 55 2 3"], applied);
        Assert.Equal(1, rig.World.Time.Pool.Count);
        // the creature already shows it: nothing more, and no result
        Assert.False(visuals.ContactPass(0, timed: false));
        Assert.Single(applied);
    }

    [Fact]
    public void ATimedPassQueuesAnEventForEachCreatureInReachInstead()
    {
        var (rig, visuals, applied) = Make();
        Assert.False(visuals.ContactPass(0, timed: true));
        Assert.Empty(applied);
        var queue = rig.World.Time.Queue;
        Assert.Equal(1, queue.Count(1));
        Assert.Equal(TimedEventQueue.KindQueuedEffect, queue.Kind(1, 0));
        Assert.Equal(Actor, queue.Payload(1, 0)[0]);
        Assert.Equal(1, queue.Due(1, 0));
    }

    [Fact]
    public void AnObjectWithNoOwnerOrKindDoesNothing()
    {
        var (rig, visuals, applied) = Make();
        rig.VisibleRecords((100, 100, -1));
        Assert.False(visuals.ContactPass(0, timed: false));
        rig.VisibleRecords((100, 100, EffectObject));
        rig.Actor(EffectObject, 14, (byte)0);
        Assert.False(visuals.ContactPass(0, timed: false));
        Assert.Empty(applied);
    }

    [Fact]
    public void TheTimeHostRoutesTheQueuedEffectEventAndVisualHere()
    {
        var (rig, visuals, applied) = Make();
        ITimeHost host = new QueuedEffectTimeHost(visuals, NullTimeHost.Instance);
        host.QueuedEffectEvent(Actor);
        Assert.Equal(["1 55 2 3"], applied);
        rig.World.Effects!.Insert(Actor, 0, Power, 9, -1, 0);
        host.QueuedEffectVisual(Actor, Kind - 1, 0);
        Assert.Equal(0, rig.Table.Count);
    }
}
