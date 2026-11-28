using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>The engine services behind Request 2, 5, 9, 15, 16, 17 and the Music opcode.</summary>
public sealed class RequestServiceTests
{
    private const int ItemStride = 21;
    private const int StateByte = 15;
    private const int SizeByte = 14;

    /// <summary>A host that records its calls and answers from fields the tests set.</summary>
    private sealed class RecordingHost : IRequestHost
    {
        public List<string> Calls { get; } = [];
        public bool Override { get; set; }
        public int Created { get; set; } = -1;
        public int Replaced { get; set; } = -1;

        public bool CursorOverrideActive() => Override;

        public int CursorOverrideResource() => 0x1234;

        public void ReleaseOverlayBuffer() => Calls.Add("release");

        public void SetCursor(int resource, bool service) => Calls.Add($"cursor {resource:X} {service}");

        public short LoadAnimation(int resource)
        {
            Calls.Add($"load {resource}");
            return 9;
        }

        public ushort AnimationSelector(int slot, int entry)
        {
            Calls.Add($"selector {slot} {entry}");
            return (ushort)(0x100 + 10 * slot + entry);
        }

        public int ResolveItemTemplate(int actor) => 0;

        public int CreateView(int template, int x, int y)
        {
            Calls.Add($"create {template} {x} {y}");
            return Created;
        }

        public void RedrawView() => Calls.Add("redraw");

        public void AnimateView(int actor) => Calls.Add($"animate {actor}");

        public void ReleaseView() => Calls.Add("release view");

        public int CreateReplacement(int template, int x, int y, int z, int visibleClass, int flags)
        {
            Calls.Add($"replace {template} {x} {y} {z} {visibleClass} {flags}");
            return Replaced;
        }
    }

    private static (GameWorld World, RecordingHost Host, ActorTable Actors, byte[] Items, WorldRegisters Names) World()
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var items = new byte[4 * ItemStride];
        for (var h = 0; h < 4; h++)
        {
            catalog[(10 + h) * 3] = (byte)ObjectKind.Item;
            BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan((10 + h) * 3 + 1), (short)h);
        }
        var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [ItemStride, 1, 1, 1, 1]), catalog, [items, null, null, null, null]);
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        var names = new WorldRegisters();
        var host = new RecordingHost();
        var world = new GameWorld(store, actors, names, new TriggerTable(0), new LoggedScriptWorld(_ => { })) { Engine = new EngineServices(store, actors, host) };
        return (world, host, actors, items, names);
    }

    [Theory]
    [InlineData(0, 3, true)]
    [InlineData(0, 34, true)]
    [InlineData(0, 0, false)]                // track 0 is outside 1..34
    [InlineData(0, 35, false)]               // and so is 35
    [InlineData(0, -1, false)]
    [InlineData(3, 3, false)]                // the device state refuses 3 and 5
    [InlineData(5, 3, false)]
    [InlineData(4, 3, true)]
    public void TheDriverQueuesATrackOnlyWhenTheDeviceAllowsIt(int deviceState, int track, bool queued)
    {
        var driver = new MusicDriver { DeviceState = (short)deviceState, Transition = 2, TrackLimits = [0, 0, 0, 0, 0, 0, 40] };
        driver.QueuePending = 9;
        driver.QueueStarted = 9;
        Assert.Equal(queued, driver.SelectTrack(track));
        Assert.Equal(queued ? track : 0, driver.QueuedTrack);
        Assert.Equal(queued ? 0 : 9, driver.QueuePending);
        Assert.Equal(queued ? 0 : 9, driver.QueueStarted);
    }

    [Fact]
    public void TheDriverRefusesByDescriptorTransitionAndSlotLimit()
    {
        var driver = new MusicDriver { Transition = 1, TrackLimits = [0, 0, 0, 6, 0, 0] };
        Assert.True(driver.SelectTrack(6));
        Assert.False(driver.SelectTrack(7));                                    // above the slot's limit
        driver.DeviceDescriptor = MusicDriver.RefusingDevice;
        Assert.False(driver.SelectTrack(2));
        driver.DeviceDescriptor = 0;
        driver.Transition = MusicDriver.NoTransition;
        Assert.False(driver.SelectTrack(2));
        driver.Transition = 5;                                                  // beyond the table: nothing is accepted
        Assert.False(driver.SelectTrack(1));
    }

    [Fact]
    public void RequestSixteenCachesBeforeTheDriverCanRefuse()
    {
        var (world, _, _, _, _) = World();
        var music = world.Engine.Music;
        music.Driver.DeviceState = 5;                                           // refuses every track
        Assert.Equal(0, world.Request(16, 0, 7, 0));
        Assert.Equal(7, music.RequestedTrack);
        Assert.Equal(0, music.Driver.QueuedTrack);
        music.Driver.DeviceState = 0;
        music.Driver.Transition = 0;
        music.Driver.TrackLimits = [20];
        world.Request(16, 0, 7, 0);                                             // the cache already holds 7: no new ask
        Assert.Equal(0, music.Driver.QueuedTrack);
        world.Request(16, 0, 8, 0);
        Assert.Equal(8, music.Driver.QueuedTrack);
        music.Enabled = false;
        world.Request(16, 0, 9, 0);
        Assert.Equal(8, music.RequestedTrack);                                  // sound off: nothing changes at all
        Assert.Equal(8, music.Driver.QueuedTrack);
    }

    [Fact]
    public void TheMusicOpcodeHasItsOwnCacheAndGate()
    {
        var calls = new List<string>();
        var (world, _, _, _, _) = World();
        var logged = new GameWorld(world.Objects, world.Actors, new WorldRegisters(), new TriggerTable(0), new LoggedScriptWorld(calls.Add));
        logged.Music(4);
        logged.Music(4);
        logged.Music(5);
        Assert.Equal(["music 4", "music 5"], calls);
        Assert.Equal(0, logged.Engine.Music.RequestedTrack);                    // the Request 16 cache is not touched
        logged.Engine.Music.Enabled = false;
        logged.Music(6);
        Assert.Equal(2, calls.Count);
        Assert.Equal(5, logged.Engine.Music.OpcodeSound);
    }

    [Fact]
    public void InputModesChooseTheirCursorAndOnlyChangeItOnce()
    {
        var (world, host, _, _, _) = World();
        var input = world.Engine.Input;
        Assert.Equal(0, world.Request(15, 0, 0, 0));                            // mode 1 with the source below 4
        Assert.Equal([1, 1, 0x1771], [input.UpdateMode, input.ControlMode, input.CursorResource]);
        world.Request(15, 0, 0, 0);
        Assert.Equal(["cursor 1771 True"], host.Calls);                         // an unchanged cursor is not selected again
        input.CursorSource = 4;
        world.Request(15, 0, 0, 0);
        Assert.Equal(0x177A, input.CursorResource);
        input.Apply(2);
        input.Apply(4);
        Assert.Equal(["cursor 1771 True", "cursor 177A True", "cursor 1777 True", "cursor 1773 True"], host.Calls);
        input.Apply(7);
        Assert.Equal(0x177A, input.CursorResource);
    }

    [Fact]
    public void InputModeThreeUsesTheOverrideOrFallsBack()
    {
        var (world, host, _, _, _) = World();
        var input = world.Engine.Input;
        host.Override = true;
        input.Apply(3);
        Assert.Equal(["cursor 1234 False"], host.Calls);                        // the override is shown without the service flag
        host.Override = false;
        input.UpdateMode = input.ControlMode = 3;
        input.Apply(3);
        Assert.Equal([1, 1, 0x1771], [input.UpdateMode, input.ControlMode, input.CursorResource]);
        input.Apply(5);
        Assert.Equal("release", host.Calls[^1]);
        Assert.True(input.OverlayReleased);
        Assert.Equal(0x1771, input.CursorResource);                             // mode 5 selects no cursor
    }

    [Theory]
    [InlineData(498, 341, 336, 240)]         // the original's captured case: snapped to 8
    [InlineData(100, 50, 0, 0)]              // a negative origin becomes 0
    [InlineData(2000, 1500, 1728, 1368)]     // a window past the map's edge becomes the last origin
    public void CenteringSnapsAndClampsTheWindow(int pixelX, int pixelY, int x, int y)
    {
        var (world, host, actors, _, _) = World();
        actors.SetCachedPosition(3, (ushort)pixelX, (ushort)pixelY);
        world.Engine.View.Pending = 5;
        world.Engine.View.CenterOn(3, 1);
        Assert.Equal([x, y, 8, 0], [world.Engine.View.X, world.Engine.View.Y, world.Engine.View.ScrollStep, world.Engine.View.Pending]);
        Assert.Equal(["redraw"], host.Calls);
    }

    private sealed class SceneHost : DarkSun.Core.Cinematics.IStoryScenesHost
    {
        public List<string> Calls { get; } = [];
        public bool Enabled => true;
        public bool EnterMode(int mode) { Calls.Add($"enter {mode}"); return true; }
        public void LeaveMode(int again) => Calls.Add($"leave {again}");
        public bool OpenSceneFile() { Calls.Add("open"); return true; }
        public void CloseSceneFile() { }
        public bool PlayScene(int scene) { Calls.Add($"play {scene}"); return true; }
        public void EndPlayer() { }
        public void ClearPages() { }
        public void FadeToBlack() { }
        public void PrepareDisplay() { }
        public void HoldScene() { }
        public bool LoadStill(int id) => false;
        public void ShowStill() { }
        public void Wait(int ticks) { }
        public void ResumeScene() { }
    }

    [Fact]
    public void ARequestSixPlaysTheStorySceneOfTheLowWordOfItsFirstOperand()
    {
        var (world, _, _, _, _) = World();
        var scenes = new SceneHost();
        world.Scenes = new DarkSun.Core.Cinematics.StoryScenes(scenes);
        Assert.Equal(0, world.Request(6, 0, 0x50001, 0));                       // the high word is dropped: selector 1, the arena
        Assert.Equal(["enter 1", "open", "play 9", "play 10", "leave 1"], scenes.Calls);
    }

    [Fact]
    public void ARequestSeventeenOutsideTheWindowCentersOnTheNewObject()
    {
        var (world, host, actors, _, _) = World();
        actors.SetCachedPosition(30, 800, 600);
        host.Created = 30;
        Assert.Equal(0, world.Request(17, 0, 0, 0));                            // a nonnegative template does nothing
        Assert.Empty(host.Calls);
        Assert.Equal(0, world.Request(17, -2060, 50, 40));                      // tile (50, 40) is pixel (800, 640), outside 0..320
        Assert.Equal(["create 2060 800 640", "redraw", "animate 30", "release view"], host.Calls);
        Assert.Equal([640, 496], [world.Engine.View.X, world.Engine.View.Y]);
    }

    [Fact]
    public void AViewInsideTheWindowIsNotCenteredAndAFailedCreationStops()
    {
        var (world, host, _, _, _) = World();
        host.Created = 4;
        world.Engine.View.CreateAnimateRemove(7, 100, 100, 0);
        Assert.Equal(["create 7 100 100", "animate 4", "release view"], host.Calls);
        host.Calls.Clear();
        world.Engine.View.CreateAnimateRemove(7, 0, 100, 0);                    // the window's edge is not inside
        world.Engine.View.CreateAnimateRemove(7, 320, 100, 0);
        Assert.Empty(host.Calls);
        host.Created = -1;
        world.Engine.View.CreateAnimateRemove(7, 400, 100, 1);                  // forced, but nothing was created
        Assert.Equal(["create 7 400 100"], host.Calls);
    }

    [Fact]
    public void SelectingACommandMaterializesAndRecordsTheClock()
    {
        var (world, host, actors, _, _) = World();
        var animations = world.Engine.Animations;
        animations.Clock = 3072;
        actors.SetAnimation(20, -160);
        actors.SetCommand(20, 0xFF);
        animations.SetCommand(20, 34);
        Assert.Equal(["load 160"], host.Calls);
        Assert.Equal([9, 34, 1], [actors.Animation(20), actors.Command(20), actors.Flags(20)]);
        Assert.Equal(3072u, actors.AnimationTick(20));
        animations.CommandsEnabled = false;
        animations.SetCommand(20, 5);
        Assert.Equal(34, actors.Command(20));
        animations.CommandsEnabled = true;
        animations.SetCommand(ActorTable.Capacity, 5);                          // an actor beyond the table is ignored
        animations.ResourcesEnabled = false;
        actors.SetAnimation(22, -3);
        animations.SetCommand(22, 6);                                           // still deferred: nothing is selected
        Assert.Equal([0, -3], [actors.Flags(22), actors.Animation(22)]);
    }

    [Fact]
    public void ARequestFiveFlipsTheFlagAndSelectsTheOtherAnimation()
    {
        var (world, host, actors, _, _) = World();
        actors.SetAnimation(8, 2);
        actors.SetAnimation(9, short.MinValue);                                 // no animation: left alone
        Assert.Equal(0, world.Request(5, 8, 0, 0));
        Assert.Equal([0x41, (0x100 + 20 + 34) & 0xFF], [actors.Flags(8), actors.Command(8)]);   // toggled, pending, the closing animation
        world.Request(5, 8, 0, 0);
        Assert.Equal([0x01, (0x100 + 20) & 0xFF], [actors.Flags(8), actors.Command(8)]);
        world.Request(5, 9, 0, 0);
        Assert.Equal(0, actors.Flags(9));
        world.Engine.Animations.ResourcesEnabled = false;
        world.Request(5, 8, 0, 0);
        Assert.Equal(0, actors.Flags(8) & 0x40);
        Assert.Equal(["selector 2 34", "selector 2 0"], host.Calls);
    }

    [Fact]
    public void AReplacementKeepsHeightAndClassAndNamesTheNewObject()
    {
        var (world, host, actors, _, names) = World();
        actors.SetCachedPosition(12, 0x123, 0x2A7);
        host.Replaced = 40;
        world.Request(9, 12, 77, 0);
        Assert.Equal("replace 77 296 680 0 0 7", host.Calls[0]);             // the middle of tile (18, 42): 18 * 16 + 8, 42 * 16 + 8
        Assert.Equal(40, names.Read(0x28));
        host.Replaced = -1;
        world.Request(9, 12, 79, 1);                                            // exact placement at the sprite origin
        Assert.Equal("replace 79 0 0 0 0 15", host.Calls[1]);
        Assert.Equal(40, names.Read(0x28));                                     // a failed creation leaves name 0x28
    }

    private static (GameWorld World, RecordingHost Host, ActorTable Actors, byte[] Items, RegionGrid Map) PortalWorld()
    {
        var (world, host, actors, items, _) = World();
        actors.SetAnimation(10, 7);
        actors.SetAnimation(11, 8);
        actors.SetCachedPosition(10, 3 * 16 + 2, 4 * 16 + 2);
        actors.SetCachedPosition(11, 9 * 16, 9 * 16);
        actors.SetTemplate(10, 1131);                                           // an odd icon: its pair is 1132
        actors.SetTemplate(11, 1132);
        items[SizeByte] = 2;
        world.Map = new RegionGrid(new byte[RegionGrid.Cells]);
        return (world, host, actors, items, world.Map);
    }

    [Fact]
    public void OpeningAPortalWritesBothItemsMarksTheMapAndSelectsBothAnimations()
    {
        var (world, host, actors, items, map) = PortalWorld();
        world.Engine.Animations.Clock = 500;
        Assert.Equal(0, world.Request(2, 10, 1, 0));
        Assert.Equal([1, 1], [items[StateByte], items[ItemStride + StateByte]]);
        Assert.All([3, 4, 5], x => Assert.Equal(0xC0, map[x, 4]));
        Assert.Equal([0, 0xC0], [map[6, 4], map[9, 9]]);                        // the pair has size 0: just its own cell
        Assert.Equal(["selector 7 3", "selector 8 3"], host.Calls);
        Assert.Equal((0x100 + 70 + 3) & 0xFF, actors.Command(10));
        Assert.Equal((0x100 + 80 + 3) & 0xFF, actors.Command(11));
        Assert.Equal(500u, actors.AnimationTick(11));
        host.Calls.Clear();
        world.Request(2, 10, 1, 0);                                             // already open: the bytes are written, nothing else
        Assert.Empty(host.Calls);
    }

    [Fact]
    public void ClosingAPortalClearsTheFootprintButMarksTheOriginAgainWhenItsNeighbourIsOpen()
    {
        var (world, _, _, items, map) = PortalWorld();
        world.Request(2, 10, 1, 0);
        items[StateByte] = 0x81;                                                // high bits of the first item are copied to the pair
        world.Request(2, 10, 0, 0);
        Assert.Equal([0x80, 0x80], [items[StateByte], items[ItemStride + StateByte]]);
        Assert.Equal(0xC0, map[3, 4]);                                          // cleared, then the origin is marked: its left neighbour is passable
        Assert.Equal(0, map[4, 4]);
        RegionGrid.SetFlag(map, 2, 4, RegionGrid.Flag40);
        items[SizeByte] = 0;
        world.Request(2, 10, 1, 0);
        world.Request(2, 10, 0, 0);
        Assert.Equal(0, map[3, 4]);                                             // an impassable neighbour and a one-cell footprint: the origin stays clear
    }

    [Fact]
    public void ALockedPortalRefusesUnlessForcedAndSomeStateBitsOpenThePair()
    {
        var (world, _, actors, items, _) = PortalWorld();
        items[StateByte] = 0x04;
        var portals = world.Engine.Portals;
        portals.SetState(world.Map, 10, 1, 0);
        Assert.Equal(0x04, items[StateByte]);
        portals.SetState(world.Map, 10, 1, 1);
        Assert.Equal([0x05, 0x05], [items[StateByte], items[ItemStride + StateByte]]);
        portals.SetState(world.Map, 10, 2, 1);                                  // bit 1 ORs 3
        Assert.Equal(0x07, items[StateByte]);
        portals.SetState(world.Map, 10, 0, 1);                                  // 0 clears 3
        Assert.Equal(0x04, items[StateByte]);
        portals.SceneActive = false;
        portals.SetState(world.Map, 10, 1, 1);
        Assert.Equal(0x04, items[StateByte]);
        portals.SceneActive = true;
        actors.SetAnimation(10, short.MinValue);                                // no animation: refused
        portals.SetState(world.Map, 10, 1, 1);
        Assert.Equal(0x04, items[StateByte]);
    }
}
