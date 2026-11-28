using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>The hover highlight (sub_28D26, matched C): which actors are picked, the colour, the throttle and the toggling redraw. No original case captured it.</summary>
public sealed class HoverHighlightTests
{
    private sealed class Host : IHoverHost
    {
        public List<string> Calls { get; } = [];

        public int Answer { get; set; }

        public void RestorePanels() => Calls.Add("restore");

        public int RedrawView(int viewX, int viewY)
        {
            Calls.Add($"redraw {viewX},{viewY}");
            return Answer;
        }

        public void DrawPanels() => Calls.Add("panels");
    }

    // handles: 1 a combatant of the party's side, 2 a foe, 3 a combatant of no side, 4 the highlightable item, 5 another item, 6 a name (not highlightable)
    private static (HoverHighlight Pump, GameWorld World, AnimationStepping Stepping, Host Host, List<(int, int, int, int)> Asked) Create(Func<(int, int)>? pointer = null, int objectAt = -1)
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        void Handle(int handle, ObjectKind kind, int index)
        {
            catalog[handle * 3] = (byte)kind;
            BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(handle * 3 + 1), (short)index);
        }
        Handle(1, ObjectKind.Combatant, 0);
        Handle(2, ObjectKind.Combatant, 1);
        Handle(3, ObjectKind.Combatant, 2);
        Handle(4, ObjectKind.Item, 0);
        Handle(5, ObjectKind.Item, 1);
        Handle(6, ObjectKind.Name, 0);
        var combat = new byte[3 * 58];
        combat[0 * 58 + 29] = 1;
        combat[1 * 58 + 29] = 4;
        combat[2 * 58 + 29] = 2;
        var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]), catalog, [null, combat, null, null, null]);
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0), new LoggedScriptWorld(_ => { }));
        for (var handle = 1; handle <= 6; handle++)
        {
            world.Actors.SetVisibleIndex(handle, 3);
            world.Actors.SetBitmapSlot(handle, 7);
            world.Actors.SetBitmapSize(handle, 10, 20);
        }
        world.Actors.SetTemplate(4, 0x44D);
        world.Actors.SetTemplate(5, 0x44E);
        world.Engine.View.X = 96;
        world.Engine.View.Y = 48;
        var stepping = new AnimationStepping(world, NullWorldUpdateHost.Instance, () => 0, _ => { }) { TickPending = true };
        var host = new Host();
        var asked = new List<(int, int, int, int)>();
        var pump = new HoverHighlight(world, stepping, (vx, vy, x, y) =>
        {
            asked.Add((vx, vy, x, y));
            return objectAt;
        }, pointer ?? (() => (150, 90)), host);
        return (pump, world, stepping, host, asked);
    }

    [Fact]
    public void ThePumpStartsInTheStateTheDataSegmentHolds()
    {
        var (pump, _, _, _, _) = Create();

        Assert.Equal((-1, 0, -1, 0xFE, 0), (pump.Hovered, pump.Shown, pump.Highlighted, pump.Color, pump.Countdown));
        Assert.All(pump.RemapTable, entry => Assert.Equal(0xFE, entry));
    }

    [Theory]
    [InlineData(1, 0x2D)]
    [InlineData(2, 0x18)]
    [InlineData(3, 0xFE)]
    [InlineData(4, 0x2D)]
    public void AnActorIsHighlightedInTheColourOfItsSide(int actor, int color)
    {
        var (pump, _, stepping, host, _) = Create();

        pump.Update((short)actor);

        Assert.Equal(color, pump.Color);
        Assert.All(pump.RemapTable, entry => Assert.Equal(color, entry));
        Assert.Equal(actor, stepping.Rectangles[0].Actor);
        Assert.Equal(["restore", "redraw 96,48", "panels"], host.Calls);
        Assert.Equal((actor, 1, actor), (pump.Highlighted, pump.Shown, pump.Hovered));
        Assert.Equal(5, pump.Countdown);
    }

    [Fact]
    public void TheRedrawThatDrewThePanelsItselfLeavesThemAlone()
    {
        var (pump, _, _, host, _) = Create();
        host.Answer = 1;

        pump.Update(1);

        Assert.Equal(["restore", "redraw 96,48"], host.Calls);
    }

    [Fact]
    public void TheNextCallThatPicksAnActorTakesTheHighlightOffTheOneItWasOn()
    {
        var (pump, _, stepping, host, _) = Create();
        pump.Update(1);
        host.Calls.Clear();

        pump.Update(2);

        // the actor that was highlighted is redrawn (not the one picked now) and the highlight is no longer shown; the colour is the new actor's
        Assert.Equal(1, stepping.Rectangles[0].Actor);
        Assert.Equal(["restore", "redraw 96,48", "panels"], host.Calls);
        Assert.Equal((0, 1), (pump.Shown, (int)pump.Highlighted));
        Assert.Equal(1, pump.Hovered);
        Assert.Equal(0x18, pump.Color);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(-1)]
    public void AnActorThatCannotBeHighlightedDoesNothingWhenNoHighlightIsShown(int actor)
    {
        var (pump, _, _, host, _) = Create();

        pump.Update((short)actor);

        Assert.Empty(host.Calls);
        Assert.Equal((-1, 0), (pump.Hovered, pump.Shown));
    }

    [Fact]
    public void AnActorThatCannotBeHighlightedTakesAShownHighlightOffAndForgetsIt()
    {
        var (pump, _, stepping, host, _) = Create();
        pump.Update(1);
        host.Calls.Clear();

        pump.Update(-1);

        Assert.Equal(["restore", "redraw 96,48", "panels"], host.Calls);
        Assert.Equal(1, stepping.Rectangles[0].Actor);
        Assert.Equal((-1, 0, -1), (pump.Hovered, pump.Shown, (int)pump.Highlighted));
    }

    [Fact]
    public void ThePumpUnderThePointerAsksForTheObjectAtTheViewOriginAndThePointer()
    {
        var (pump, _, _, host, asked) = Create(objectAt: 2);

        pump.Update(HoverHighlight.UnderPointer);

        // the animation word is set, the countdown was 0: the pick runs
        Assert.Equal([(96, 48, 150, 90)], asked);
        Assert.Equal(2, pump.Highlighted);
        Assert.Equal(["restore", "redraw 96,48", "panels"], host.Calls);
    }

    [Fact]
    public void WithAnimationsPendingThePumpUnderThePointerWaitsFiveCalls()
    {
        var (pump, _, _, host, _) = Create(objectAt: 1);
        pump.Update(HoverHighlight.UnderPointer);                     // runs: the countdown was 0 and becomes 5
        host.Calls.Clear();

        for (var call = 0; call < 5; call++)
        {
            pump.Update(HoverHighlight.UnderPointer);                 // the countdown goes 5, 4, 3, 2, 1 down to 0: the old value was above 0
        }
        Assert.Empty(host.Calls);
        Assert.Equal(0, pump.Countdown);

        pump.Update(HoverHighlight.UnderPointer);                     // the old value is 0: it runs again and toggles the highlight off
        Assert.NotEmpty(host.Calls);
        Assert.Equal((0, 5), (pump.Shown, (int)pump.Countdown));
    }

    [Fact]
    public void WithoutAnimationsPendingThePumpUnderThePointerDoesNothingButAnIndexAlwaysRuns()
    {
        var (pump, _, stepping, host, _) = Create(objectAt: 1);
        stepping.TickPending = false;

        pump.Update(HoverHighlight.UnderPointer);
        Assert.Empty(host.Calls);
        Assert.Equal(1, pump.Hovered);                                // the pick was made, not acted on

        pump.Update(1);
        Assert.NotEmpty(host.Calls);
    }

    [Fact]
    public void AnIndexRunsEvenWhileTheCountdownIsRunningAndTheCountdownStillTicks()
    {
        var (pump, _, _, host, _) = Create();
        pump.Update(1);
        host.Calls.Clear();

        pump.Update(2);

        Assert.NotEmpty(host.Calls);
        Assert.Equal(5, pump.Countdown);                              // reset by the run after the decrement
    }

    [Fact]
    public void AnActorWithoutABitmapSlotGetsItPreparedAndAnActorThatCannotHaveOneEndsTheCall()
    {
        var (pump, world, _, host, _) = Create();
        world.Actors.SetBitmapSlot(1, -1);

        pump.Update(1);

        // no bitmap resource can be found for the actor: the slot stays -1 after the preparation and nothing is redrawn; the colour table was filled before
        Assert.Empty(host.Calls);
        Assert.Equal(0x2D, pump.Color);
        Assert.Equal((-1, 0), (pump.Highlighted, pump.Shown));
    }
}
