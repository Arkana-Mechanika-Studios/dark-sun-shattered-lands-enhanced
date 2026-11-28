using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The camera's movers worked out by hand from the original's code: the window step sub_324F3 with its helper sub_32445 (exe 0x278F3,
/// 0x27845), the scroll to an actor sub_28F8D (exe 0x1E38D) and the draw mask's mark in sub_2DBD2 (exe 0x22FD2).
/// </summary>
public sealed class CameraScrollTests
{
    private const int East = 2;
    private const int NorthWest = 7;

    private static GameWorld World()
    {
        var layout = new ObjectLayout(Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray(), new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]);
        var store = new ObjectStore(layout, new byte[(ObjectStore.ReferenceHandle + 4) * 3], [null, null, null, null, null]);
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        var registers = new WorldRegisters();
        var resolver = new OrderSlotResolver(store, actors, new OrderTable(), new CatalogFreeLists(store), new VisibleObjects(), registers, NoEffectReferences.Instance);
        return new GameWorld(store, actors, registers, new TriggerTable(8), new LoggedScriptWorld(_ => { }), resolver);
    }

    [Fact]
    public void AnActorInsideTheMarginsDoesNotMoveTheWindow()
    {
        var world = World();
        world.Engine.View.X = 100;
        world.Engine.View.Y = 100;
        var direction = East;
        // relative (100, 100) + 16 east: between the margins 140 / 190 horizontally and 70 / 130 vertically? 116 < 140 and the step points east
        Assert.False(world.Camera.Follow(ref direction, 200, 200));
        Assert.Equal((100, 100), (world.Engine.View.X, world.Engine.View.Y));
    }

    [Fact]
    public void AnActorPastTheRightMarginMovesTheWindowOneStepInTheDirection()
    {
        var world = World();
        world.Engine.View.X = 100;
        world.Engine.View.Y = 100;
        var direction = East;
        // relative x 200 + 16 > 190 with a step to the east
        Assert.True(world.Camera.Follow(ref direction, 300, 200));
        Assert.Equal((116, 100, East), (world.Engine.View.X, world.Engine.View.Y, direction));
    }

    [Fact]
    public void AStepThatWouldLeaveTheMapKeepsTheWindowAndLosesTheDirection()
    {
        var world = World();
        world.Engine.View.X = 1728;
        world.Engine.View.Y = 100;
        var direction = East;
        Assert.False(world.Camera.Follow(ref direction, 1728 + 300, 200));
        Assert.Equal((1728, 100, CameraScroll.NoDirection), (world.Engine.View.X, world.Engine.View.Y, direction));
    }

    [Fact]
    public void ADiagonalStepAtAnEdgeBecomesTheStepAlongTheEdge()
    {
        var world = World();
        world.Engine.View.X = 8;
        world.Engine.View.Y = 400;
        var direction = NorthWest;
        // the window cannot move west by 16 from x = 8: the step becomes north
        Assert.True(world.Camera.Follow(ref direction, 8 + 20, 400 + 20));
        Assert.Equal((8, 384, 0), (world.Engine.View.X, world.Engine.View.Y, direction));
    }

    [Fact]
    public void AnActorTheWindowShowsIsNotScrolledTo()
    {
        var world = World();
        world.Actors.SetCachedPosition(3, 160, 100);
        Assert.True(world.Camera.Shows(3));
        world.Camera.ScrollToActor(3);
        Assert.Equal((0, 0), (world.Engine.View.X, world.Engine.View.Y));
        world.Actors.SetCachedPosition(3, 0, 100);
        Assert.False(world.Camera.Shows(3));
    }

    [Fact]
    public void TheScrollToAnActorMovesInStepsOf32UntilTheOriginIsInTheTargetsCell()
    {
        var world = World();
        world.Actors.SetCachedPosition(3, 1000, 700);
        var steps = new List<(int, int, int)>();
        world.Camera.Scrolled += direction => steps.Add((direction, world.Engine.View.X, world.Engine.View.Y));
        world.Camera.ScrollToActor(3);
        // the target origin is ((1000 - 160) & -8, (700 - 100) & -8) = (840, 600): cells (26, 18)
        Assert.All(steps, step => Assert.Equal(0, step.Item2 % 32));
        Assert.Equal((26, 18), (world.Engine.View.X / 32, world.Engine.View.Y / 32));
        Assert.Equal(26, steps.Count);
        // the options' words come back: animations on is 4, 4, 16, 16
        Assert.Equal((4, 4, 16, 16), (world.Camera.DrawStepX, world.Camera.DrawStepY, world.Camera.StepX, world.Camera.StepY));
    }

    [Fact]
    public void TheTargetOriginIsHeldInsideTheMap()
    {
        var world = World();
        world.Actors.SetCachedPosition(3, 2040, 1560);
        world.Camera.ScrollToActor(3);
        Assert.Equal((0x6C0 / 32, 0x558 / 32), (world.Engine.View.X / 32, world.Engine.View.Y / 32));
    }

    private sealed class NoBitmaps : IActorBitmaps
    {
        public void Prepare(int actor, bool noAnimation, int actorFlag4)
        {
        }
    }

    [Fact]
    public void TheDrawMaskKeepsTheDrawnMarkOfTheActorsItReaches()
    {
        var world = World();
        var visible = world.Resolver.Visible;
        // actors 0 (stationary), 1 (moving, flag 0x20), 2 (hidden sprite, flag 0x80) and 3 (stationary, marked already)
        byte[] flags = [0x00, 0x20, 0x80, 0x08];
        for (var actor = 0; actor < 4; actor++)
        {
            world.Actors.SetFlags(actor, flags[actor]);
            world.Actors.SetBitmapSlot(actor, 1);
            visible.Set(actor, new VisibleRecord((ushort)(100 + actor), (ushort)(100 + actor), 0, VisibleObjects.InUse, (short)actor));
        }
        visible.Count = 4;
        var caches = new ViewportCaches(null!, visible, world.Actors, new NoBitmaps());
        caches.Draw(0, 0, 319, 199, 6);
        // mask 6: stationary actors are drawn and marked, the moving one is left out and loses the mark, the hidden one is untouched
        Assert.Equal([0x08, 0x20, 0x80, 0x08], Enumerable.Range(0, 4).Select(actor => (int)world.Actors.Flags(actor)).ToArray());
        world.Actors.SetFlags(1, 0x28);
        caches.Draw(0, 0, 319, 199, 6);
        Assert.Equal(0x20, world.Actors.Flags(1));
        // mask 7 draws the moving actor too
        caches.Draw(0, 0, 319, 199, 7);
        Assert.Equal(0x28, world.Actors.Flags(1));
        // without mask bit 2 no mark changes
        world.Actors.SetFlags(0, 0);
        caches.Draw(0, 0, 319, 199, 3);
        Assert.Equal(0, world.Actors.Flags(0));
    }

    [Fact]
    public void ScrollingByAPointAtTheRightEdgeMovesTheWindowOneStepEastAndClearsThePendingRedraw()
    {
        var world = World();
        world.Engine.View.X = 100;
        world.Engine.View.Y = 100;
        world.Engine.View.Pending = 5;
        Assert.True(world.Camera.ScrollBy(300, 100));
        Assert.Equal((116, 100, 0), (world.Engine.View.X, world.Engine.View.Y, world.Engine.View.Pending));
    }

    [Fact]
    public void ScrollingByAPointAtTheLeftEdgeMovesTheWindowWestAndOneInTheMiddleDoesNot()
    {
        var world = World();
        world.Engine.View.X = 100;
        world.Engine.View.Y = 100;
        Assert.True(world.Camera.ScrollBy(5, 100));
        Assert.Equal((84, 100), (world.Engine.View.X, world.Engine.View.Y));
        world.Engine.View.Pending = 5;
        Assert.False(world.Camera.ScrollBy(160, 100));
        Assert.Equal((84, 100, 5), (world.Engine.View.X, world.Engine.View.Y, world.Engine.View.Pending));
    }

    [Fact]
    public void ScrollingTowardTheMapsCornerFromItsOriginMovesNothing()
    {
        var world = World();
        Assert.False(world.Camera.ScrollBy(0, 0));
        Assert.Equal((0, 0), (world.Engine.View.X, world.Engine.View.Y));
    }
}
