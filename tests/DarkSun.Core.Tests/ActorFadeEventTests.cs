using DarkSun.Core.World;
using DarkSun.Core.World.Time;

namespace DarkSun.Core.Tests;

/// <summary>
/// The actor fade, the timed event of kind 3 (sub_32B8C exe 0x27F8C), and the forwarder that dispatches it (sub_32B31 exe 0x27F31), worked out by hand from the matched C and
/// the disassembly. The original has no captured case for them.
/// </summary>
public sealed class ActorFadeEventTests
{
    private const int Actor = 50;
    private const int Other = 51;
    private const int Creature = 1;
    private const int Type = 3;
    private const byte OwnPosition = 0x20;

    private sealed class Services : IRemovalServices
    {
        public List<string> Calls { get; } = [];

        public void FlushBackBuffer() => Calls.Add("flush");

        public void Repaint(int viewX, int viewY, int mode, int left, int top, int right, int bottom) =>
            Calls.Add($"repaint {viewX} {viewY} {mode} {left} {top} {right} {bottom}");

        public void CancelTimedEvents(int owner) => Calls.Add($"cancel {owner}");

        public void ClearPartyMark(int source, int parameter) => Calls.Add($"mark {source} {parameter}");

        // the effect type 3 marks the map's flags 80 and 40
        public byte EffectTypeFlags(int type) => type == Type ? (byte)0x30 : (byte)0;
    }

    private sealed class Host : ITimeHost
    {
        public List<string> Calls { get; } = [];

        public void BeginDispatch() => Calls.Add("begin");

        public void EndDispatch() => Calls.Add("end");

        public void ActorFade(short owner, int flag) => Calls.Add($"fade {owner} {flag}");

        public void QueuedEffectEvent(short owner) => Calls.Add($"effect {owner}");

        public void QueuedEffectVisual(short owner, byte kind, int flag) => Calls.Add($"visual {owner} {kind} {flag}");
    }

    // an actor with effect type 3, anchor (8, 12), size 16 x 24 at (100, 60), a view at (20, 10) and a tick clock of 64 (its divisor is 4)
    private static (ChampionRig Rig, ActorFadeEvent Fade, Services Services) Make()
    {
        var rig = new ChampionRig();
        var services = new Services();
        rig.World.RemovalServices = services;
        rig.World.Engine.Animations.Clock = 64;
        rig.World.Engine.View.X = 20;
        rig.World.Engine.View.Y = 10;
        rig.Actor(Actor, 14, (byte)(Type + 1));
        rig.Actor(Actor, 7, (sbyte)8);
        rig.Actor(Actor, 8, (sbyte)12);
        rig.Actor(Actor, 18, (sbyte)16);
        rig.Actor(Actor, 19, (sbyte)24);
        rig.World.Actors.SetCachedPosition(Actor, 100, 60);
        return (rig, new ActorFadeEvent(rig.World, new QueuedEffectVisuals(rig.World)), services);
    }

    private static void Records(ChampionRig rig, params (ushort X, ushort Y, sbyte Z, byte Flags, int Owner)[] records)
    {
        var visible = rig.World.Resolver.Visible;
        for (var i = 0; i < records.Length; i++)
        {
            var (x, y, z, flags, owner) = records[i];
            visible.Set(i, new VisibleRecord(x, y, z, flags, (short)owner));
        }
        visible.Count = records.Length;
    }

    private static (ushort, ushort, sbyte, byte, int) Fading(ushort x, ushort y, sbyte z = 0) => (x, y, z, (byte)(VisibleObjects.InUse | OwnPosition), Actor);

    private static (ushort, ushort, sbyte, byte, int) Own(ushort x = 100, ushort y = 60) => (x, y, 0, VisibleObjects.InUse, Actor);

    [Fact]
    public void ThePositionedRecordsGoAndTheirBoxIsRepaintedBeforeTheFadeIsQueuedAgain()
    {
        var (rig, fade, services) = Make();
        Records(rig, Fading(100, 60, 2), (110, 61, 0, VisibleObjects.InUse, Other), Fading(130, 90));
        rig.World.Actors.SetVisibleIndex(Other, 1);
        foreach (var (x, y) in new[] { (6, 3), (8, 5) })
        {
            RegionGrid.SetFlag(rig.World.Map, x, y, RegionGrid.Flag80 | RegionGrid.Flag40 | RegionGrid.Flag20);
        }

        fade.Run(Actor, 0);

        var visible = rig.World.Resolver.Visible;
        Assert.Equal(1, visible.Count);
        Assert.Equal(Other, visible.Owner(0));
        Assert.Equal(0, visible.Get(1).Flags);                                  // the new end of the list is cleared
        Assert.Equal(0, rig.World.Actors.VisibleIndex(Other));                  // and the survivor's index follows
        // the first record: x 100 - 8 - 20 = 72 to 88, y 60 - 12 - 2 - 10 = 36 to 60; the second: x 130 - 8 - 20 = 102 to 118, y 90 - 12 - 10 = 68 to 92
        Assert.Equal(["repaint 20 10 1 72 36 118 92"], services.Calls);
        Assert.Equal(RegionGrid.Flag20, rig.World.Map![6, 3]);                  // flags 80 and 40 cleared at each record's tile
        Assert.Equal(RegionGrid.Flag20, rig.World.Map[8, 5]);
        var queue = rig.World.Time.Queue;
        Assert.Equal(1, queue.Count(1));
        Assert.Equal(0, queue.Count(0));
        Assert.Equal((16, TimedEventQueue.KindFade), (queue.Due(1, 0), queue.Kind(1, 0)));   // 64 / 4
        Assert.Equal([Actor, 0, 2, 0], queue.Payload(1, 0)[..4].ToArray().Select(b => (int)b));
    }

    [Fact]
    public void AtMostTenRecordsGoPerPassWithoutTheFlag()
    {
        var (rig, fade, services) = Make();
        Records(rig, [.. Enumerable.Range(0, 12).Select(i => Fading((ushort)(100 + i), 60)), Own()]);
        rig.World.Actors.SetVisibleIndex(Actor, 12);

        fade.Run(Actor, 0);

        Assert.Equal(3, rig.World.Resolver.Visible.Count);
        Assert.Equal(1, rig.World.Time.Queue.Count(1));
        Assert.Single(services.Calls);
    }

    [Fact]
    public void WithTheFlagEveryRecordGoesAndThenTheActorWithoutARepaint()
    {
        var (rig, fade, services) = Make();
        Records(rig, [.. Enumerable.Range(0, 12).Select(i => Fading((ushort)(100 + i), 60)), Own()]);
        rig.World.Actors.SetVisibleIndex(Actor, 12);

        fade.Run(Actor, 1);

        // the actor's own record was moved down by every removal before it; the removal then finds it at index 0
        Assert.Equal(0, rig.World.Resolver.Visible.Count);
        Assert.Empty(services.Calls);
        Assert.Equal(0, rig.World.Time.Queue.Count(1));
    }

    [Fact]
    public void WithoutAPositionedRecordTheActorIsRemovedAtOnce()
    {
        var (rig, fade, services) = Make();
        Records(rig, Own(), (110, 61, 0, VisibleObjects.InUse, Other));
        rig.World.Actors.SetVisibleIndex(Actor, 0);

        fade.Run(Actor, 0);

        Assert.Equal(1, rig.World.Resolver.Visible.Count);
        Assert.Equal(Other, rig.World.Resolver.Visible.Owner(0));
        // the removal of the actor repaints the area its sprite covered (the origin (0, 0) less the view, 16 x 24), as the removal always does with the low flag
        Assert.Equal(["repaint 20 10 1 -20 -10 -4 14"], services.Calls);
        Assert.Equal(0, rig.World.Time.Queue.Count(1));
    }

    [Fact]
    public void AnActorWithoutAnEffectTypeLeavesItsPositionedRecordsAndIsRemoved()
    {
        var (rig, fade, services) = Make();
        rig.Actor(Actor, 14, (byte)0);
        Records(rig, Fading(100, 60), Own());
        rig.World.Actors.SetVisibleIndex(Actor, 1);

        fade.Run(Actor, 0);

        Assert.Equal(1, rig.World.Resolver.Visible.Count);
        Assert.Equal(OwnPosition | VisibleObjects.InUse, rig.World.Resolver.Visible.Get(0).Flags);
        Assert.Equal(["repaint 20 10 1 -20 -10 -4 14"], services.Calls);
        Assert.Equal(0, rig.World.Time.Queue.Count(1));
    }

    [Fact]
    public void AnActorThatStandsSomewhereGivesItsObjectsContactPassATimedEvent()
    {
        var (rig, fade, _) = Make();
        rig.Creature(Creature, 100, 60);
        Records(rig, Own());
        rig.World.Actors.SetVisibleIndex(Actor, 0);

        fade.Run(Actor, 0);

        // the creature is in reach: its pass is queued for the next tick, kind 5, on the queue the fade uses
        var queue = rig.World.Time.Queue;
        Assert.Equal(1, queue.Count(1));
        Assert.Equal((17, TimedEventQueue.KindQueuedEffect), (queue.Due(1, 0), queue.Kind(1, 0)));
        Assert.Equal([Creature, 0], queue.Payload(1, 0)[..2].ToArray().Select(b => (int)b));
    }

    [Fact]
    public void AnActorAtTheUnplacedPositionHasNoContactPass()
    {
        var (rig, fade, _) = Make();
        rig.Creature(Creature, 100, 60);
        rig.World.Actors.SetCachedPosition(Actor, 0x840, 0x840);
        Records(rig, Own());
        rig.World.Actors.SetVisibleIndex(Actor, 0);

        fade.Run(Actor, 0);

        Assert.Equal(0, rig.World.Time.Queue.Count(1));
    }

    [Fact]
    public void OneUnplacedWordIsEnoughForTheContactPass()
    {
        var (rig, fade, _) = Make();
        rig.Creature(Creature, 100, 60);
        rig.World.Actors.SetCachedPosition(Actor, 0x840, 60);
        Records(rig, Own());
        rig.World.Actors.SetVisibleIndex(Actor, 0);

        fade.Run(Actor, 0);

        Assert.Equal(1, rig.World.Time.Queue.Count(1));
    }

    [Fact]
    public void TheTimeHostForwardsTheEventToTheFadeAndWithoutOneToTheWrappedHost()
    {
        var (rig, fade, services) = Make();
        Records(rig, Fading(100, 60), Own());
        rig.World.Actors.SetVisibleIndex(Actor, 1);
        var inner = new Host();

        new QueuedEffectTimeHost(new QueuedEffectVisuals(rig.World), inner, fade).ActorFade(Actor, 0);

        Assert.Empty(inner.Calls);
        Assert.Single(services.Calls);
        Assert.Equal(1, rig.World.Time.Queue.Count(1));

        new QueuedEffectTimeHost(new QueuedEffectVisuals(rig.World), inner).ActorFade(Actor, 5);
        Assert.Equal(["fade 50 5"], inner.Calls);
    }
}
