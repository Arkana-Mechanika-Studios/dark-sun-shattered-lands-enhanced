using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Regions;

namespace DarkSun.Core.Tests;

/// <summary>The camera service and the automap, without the player's game.</summary>
public sealed class TravelRmapTests
{
    private sealed class MapHost((int X, int Y) mouse) : IAutomapHost
    {
        public int Shown { get; private set; }

        public int Hidden { get; private set; }

        public IReadOnlyList<AutomapMarker> Markers { get; private set; } = [];

        public void Show(int region, IReadOnlyList<AutomapMarker> markers)
        {
            Shown++;
            Markers = markers;
        }

        public void Hide() => Hidden++;

        public (int X, int Y) MousePosition() => mouse;
    }

    private static (GameWorld World, ActorTable Actors, ObjectStore Store) World()
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [1, 1, 1, 1, 1]), catalog, [null, null, null, null, null]);
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        var world = new GameWorld(store, actors, new WorldRegisters(), new TriggerTable(0), new LoggedScriptWorld(_ => { })) { SceneMode = 1 };
        return (world, actors, store);
    }

    [Theory]
    [InlineData(583, 550, 416, 448)]      // the arena-automap-pan case: the request and the camera the original ended on
    [InlineData(0, 0, 0, 0)]              // a negative origin becomes 0
    [InlineData(100, 100, 0, 0)]
    [InlineData(2000, 1500, 0x6C0, 0x558)] // the window never passes the map's edge
    [InlineData(168, 107, 8, 0)]          // snapped down to 8
    public void TheCameraServiceCentersAndClamps(int x, int y, int cameraX, int cameraY)
    {
        var (world, _, _) = World();
        world.Engine.View.SetCamera(x, y, 0);
        Assert.Equal((cameraX, cameraY), ((int)world.Engine.View.X, (int)world.Engine.View.Y));
        Assert.Equal(8, world.Engine.View.ScrollStep);
        Assert.Equal(0, world.Engine.View.Pending);
    }

    [Fact]
    public void OpeningSuspendsTheSceneAndClosingResumesIt()
    {
        var (world, _, _) = World();
        var host = new MapHost((0, 0));
        world.Automap.Host = host;
        world.Automap.Open();
        Assert.True(world.Automap.IsOpen);
        Assert.False(world.WorldEnabled);
        Assert.Equal(2, world.SceneMode);
        Assert.Equal(0, world.Engine.Input.UpdateMode);
        world.Automap.Close();
        Assert.False(world.Automap.IsOpen);
        Assert.True(world.WorldEnabled);
        Assert.Equal(1, world.SceneMode);
        Assert.Equal(1, world.Engine.Input.UpdateMode);
        Assert.Equal((1, 1), (host.Shown, host.Hidden));
    }

    [Fact]
    public void AClickOnTheMapClosesItAndPansTheCamera()
    {
        var (world, _, _) = World();
        var host = new MapHost((120, 80));
        world.Automap.Host = host;
        world.Automap.Open();
        // event 2 on control 0x833 with the mouse at (120, 80): the case's callback
        var packet = new short[12];
        (packet[0], packet[1]) = (2, 0x833);
        Assert.Equal(0, world.Automap.Callback(packet));
        Assert.False(world.Automap.IsOpen);
        Assert.Equal((416, 448), ((int)world.Engine.View.X, (int)world.Engine.View.Y));
    }

    [Theory]
    [InlineData(66, 80)]
    [InlineData(254, 80)]
    [InlineData(120, 29)]
    [InlineData(120, 170)]
    public void AClickOutsideTheMapOnlyCloses(int x, int y)
    {
        var (world, _, _) = World();
        world.Engine.View.X = 40;
        world.Automap.Open();
        world.Automap.Click(x, y);
        Assert.False(world.Automap.IsOpen);
        Assert.Equal(40, world.Engine.View.X);
    }

    [Theory]
    [InlineData(0x011B, false)]
    [InlineData(0x1C0D, false)]
    [InlineData(0x3920, false)]
    [InlineData(0x1E61, true)]
    public void OnlyEscapeEnterAndSpaceCloseTheMap(int key, bool stays)
    {
        var (world, _, _) = World();
        world.Automap.Open();
        var packet = new short[12];
        (packet[0], packet[6]) = (6, (short)key);
        Assert.Equal(0, world.Automap.Callback(packet));
        Assert.Equal(stays, world.Automap.IsOpen);
    }

    [Fact]
    public void TheCloseEventClosesAndAnswersMinusOne()
    {
        var (world, _, _) = World();
        world.Automap.Open();
        var packet = new short[12];
        packet[0] = 1;
        Assert.Equal(-1, world.Automap.Callback(packet));
        Assert.False(world.Automap.IsOpen);
        packet[0] = 4;
        world.Automap.Open();
        Assert.Equal(0, world.Automap.Callback(packet));
        Assert.True(world.Automap.IsOpen);
    }

    [Fact]
    public void TheMapShowsCreaturesAndOnlyTheSelectedMemberOfTheParty()
    {
        var (world, actors, store) = World();
        foreach (var (handle, x, y) in new[] { (0, 110, 220), (1, 330, 440), (5, 1100, 550), (7, 2047, 1567) })
        {
            store.SetEntry(handle, ObjectKind.Combatant, handle);
            actors.SetCachedPosition(handle, (ushort)x, (ushort)y);
        }
        store.SetEntry(6, ObjectKind.Item, 0);
        world.Registers.SelectedActor = 1;
        var markers = world.Automap.Markers();
        // the selected member 1 and the creatures from handle 5 on; the item is not a creature; the pixel is the map's over 11 from (67, 30)
        Assert.Equal([new AutomapMarker(330 / 11 + 67, 440 / 11 + 30, true), new AutomapMarker(100 + 67, 50 + 30, false),
            new AutomapMarker(2047 / 11 + 67, 1567 / 11 + 30, false)], markers);
    }
}
