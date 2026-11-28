using System.Buffers.Binary;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The flight of an object over the map (sub_89975 exe 0x81ED5) and its wrapper to an actor's sprite (sub_89F7E exe 0x824DE), worked out by hand from the disassembly.
/// The original has no captured case for them.
/// </summary>
public sealed class ObjectFlightTests
{
    private const int Missile = 5;
    private const int Target = 9;

    private sealed class Animations : IResourceSource
    {
        // an animation whose selector table gives entry e the command 100 + e
        public byte[]? Read(ResourceKind kind, int resource)
        {
            if (kind != ResourceKind.Animation)
            {
                return null;
            }
            var bytes = new byte[AnimationCache.HeaderSize + 8];
            for (var entry = 0; entry < 36; entry++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(entry * 2), (ushort)(100 + entry));
            }
            return bytes;
        }
    }

    private sealed class Screen(List<string> log) : IFlightScreen
    {
        public bool CanOpen { get; set; } = true;

        public void Present() => log.Add("present");

        public bool Open()
        {
            log.Add("open");
            return CanOpen;
        }

        public void Frame(FlightFrame f) =>
            log.Add($"frame {f.Left},{f.Top},{f.Right},{f.Bottom} actor {f.Actor} at {f.X},{f.Y} slot {f.Slot} frame {f.BitmapFrame} {(f.Mirrored ? "mirrored" : "plain")}");

        public void Close() => log.Add("close");
    }

    private sealed class Host(List<string> log) : IRequestHost
    {
        public bool CursorOverrideActive() => false;

        public int CursorOverrideResource() => 0;

        public void ReleaseOverlayBuffer()
        {
        }

        public void SetCursor(int resource, bool service)
        {
        }

        public short LoadAnimation(int resource) => 0;

        public ushort AnimationSelector(int slot, int entry) => 0;

        public int ResolveItemTemplate(int actor) => 0;

        public int CreateView(int template, int x, int y) => -1;

        public void RedrawView() => log.Add("redraw");

        public void AnimateView(int actor)
        {
        }

        public void ReleaseView()
        {
        }

        public int CreateReplacement(int template, int x, int y, int z, int visibleClass, int flags) => -1;
    }

    // the missile at (100, 100) with a sprite of 8 x 6 (no anchor), its record first in the list, bitmap slot 7, frame 3, the view at the map's origin
    private static (ChampionRig Rig, ObjectFlight Flight, AnimationStepping Stepping, List<string> Log, Screen Screen) Make(ushort x = 100, ushort y = 100)
    {
        var rig = new ChampionRig();
        var log = new List<string>();
        var screen = new Screen(log);
        rig.World.Engine.Host = new Host(log);
        var cache = new AnimationCache(new Animations(), rig.World.Engine.Animations);
        var actors = rig.World.Actors;
        actors.SetAnimation(Missile, cache.Acquire(1));
        actors.SetCachedPosition(Missile, x, y);
        actors.SetSpriteOrigin(Missile, (short)x, (short)y);
        actors.SetBitmapSize(Missile, 8, 6);
        actors.SetBitmapSlot(Missile, 7);
        actors.SetBitmapFrame(Missile, 3);
        actors.SetVisibleIndex(Missile, 0);
        rig.World.Resolver.Visible.Set(0, new VisibleRecord(x, y, 0, VisibleObjects.InUse, Missile));
        rig.World.Resolver.Visible.Count = 1;
        var stepping = new AnimationStepping(rig.World, NullWorldUpdateHost.Instance, () => -1, _ => { });
        return (rig, new ObjectFlight(rig.World, stepping, screen), stepping, log, screen);
    }

    [Fact]
    public void TheObjectFliesToThePointOneScaledStepAtATimeShowingAFrameForEach()
    {
        var (rig, flight, stepping, log, _) = Make();
        stepping.LoadRectangle(0, new UpdateRect(90, 90, 10, 10, Missile));

        // the line from (100, 100) to (140, 100) over 4: (25, 25) to (35, 25); ten points, the object at 4 times each
        flight.FlyTo(Missile, 140, 100, 4);

        var frames = Enumerable.Range(26, 10).Select(p => $"frame 90,90,{p * 4 + 8},106 actor 5 at {p * 4},100 slot 7 frame 3 plain");
        Assert.Equal(["present", "open", .. frames, "redraw", "present", "close"], log);
        Assert.Equal((140, 100), rig.World.Actors.CachedPosition(Missile));
        Assert.Equal((140, 100), rig.World.Actors.SpriteOrigin(Missile));
        var record = rig.World.Resolver.Visible.Get(0);
        Assert.Equal((140, 100), ((int)record.X, (int)record.Y));
        Assert.Equal(VisibleObjects.InUse | 0x10, record.Flags);               // hidden from the scene while it flies by hand
        Assert.Equal(104, rig.World.Actors.Command(Missile));                   // facing right: the angle 64 over 16 picks the selector entry 4
        Assert.Equal(0x21, rig.World.Actors.Flags(Missile) & 0x21);             // pending, and moved
    }

    [Fact]
    public void TheMirroredMarkOfTheRecordMirrorsTheSpriteInEveryFrame()
    {
        var (rig, flight, _, log, _) = Make();
        rig.World.Resolver.Visible.Set(0, new VisibleRecord(100, 100, 0, VisibleObjects.InUse | 0x80, Missile));

        // (25, 25) to (27, 25) over 4: the points 26 and 27
        flight.FlyTo(Missile, 108, 100, 4);

        Assert.Equal(["present", "open",
            "frame 0,0,112,106 actor 5 at 104,100 slot 7 frame 3 mirrored",
            "frame 0,0,116,106 actor 5 at 108,100 slot 7 frame 3 mirrored",
            "redraw", "present", "close"], log);
    }

    [Fact]
    public void TheDirectionPicksTheCommandOfItsSixteenthOfTheCircle()
    {
        var (rig, flight, _, _, _) = Make();

        flight.FlyTo(Missile, 100, 140, 4);          // straight down: the angle 128, entry 8
        Assert.Equal(108, rig.World.Actors.Command(Missile));

        var (up, upFlight, _, _, _) = Make();
        upFlight.FlyTo(Missile, 100, 60, 4);         // straight up: the angle 0, entry 0
        Assert.Equal(100, up.World.Actors.Command(Missile));
    }

    [Fact]
    public void AScreenThatCannotBeOpenedEndsTheFlightAtTheReleaseWithTheObjectHiddenAndStill()
    {
        var (rig, flight, _, log, screen) = Make();
        screen.CanOpen = false;

        flight.FlyTo(Missile, 140, 100, 4);

        Assert.Equal(["present", "open", "close"], log);
        Assert.Equal((100, 100), rig.World.Actors.CachedPosition(Missile));
        Assert.Equal(VisibleObjects.InUse | 0x10, rig.World.Resolver.Visible.Get(0).Flags);
    }

    [Fact]
    public void ASpriteOutsideTheViewBringsTheViewToItFirst()
    {
        var (rig, flight, _, log, _) = Make(1000, 500);

        flight.FlyTo(Missile, 1000, 500, 4);

        // the view is centred on the object (1000 - 160 and 500 - 100, snapped down to 8); the redraw is the centring's, and the line has no point
        Assert.Equal((840, 400), (rig.World.Engine.View.X, rig.World.Engine.View.Y));
        Assert.Equal(["redraw", "present", "open", "close"], log);
    }

    [Fact]
    public void AFlightToItsOwnPointEndsAtTheFirstPointRead()
    {
        // the start and the end of the line are the same point, so the line has no points: the sentinel is read at once
        var (rig, flight, _, log, _) = Make();

        flight.FlyTo(Missile, 100, 100, 4);

        Assert.Equal(["present", "open", "close"], log);
        Assert.Equal((100, 100), rig.World.Actors.CachedPosition(Missile));
    }

    [Fact]
    public void ThePointIsHeldInsideTheMapBeforeTheLineIsMade()
    {
        var (rig, flight, _, log, _) = Make(2040, 5);

        flight.FlyTo(Missile, 5000, -3, 4);

        // the point is (2047, 0): over 4 the line goes from (510, 1) to (511, 0), one point, where the object stands at 4 times it
        Assert.Equal((2044, 0), rig.World.Actors.CachedPosition(Missile));
        Assert.Equal(1, log.Count(l => l.StartsWith("frame", StringComparison.Ordinal)));
    }

    [Fact]
    public void ASpriteThatLeavesTheViewMovesTheCameraToThePointAndGoesOn()
    {
        var (rig, flight, stepping, log, _) = Make();
        // an earlier rectangle off to the right of the screen: the frames lying there are not shown
        stepping.LoadRectangle(0, new UpdateRect(400, 100, 10, 10, Missile));

        flight.FlyTo(Missile, 500, 100, 4);

        // the camera went to the point (500, 100): 500 - 160 snapped to 8 = 336 across, 100 - 100 = 0 down
        Assert.Equal((336, 0), (rig.World.Engine.View.X, rig.World.Engine.View.Y));
        Assert.Equal((500, 100), rig.World.Actors.CachedPosition(Missile));
        // the frames of the steps 26..79 are shown; at 80 the rectangle is off the screen, the camera moves and the line is made again from the object held inside the
        // view (336, 100), so it goes on with the steps 85..125; the scene is drawn after the move and again at the end
        Assert.Equal(54 + 41, log.Count(l => l.StartsWith("frame", StringComparison.Ordinal)));
        Assert.Equal(2, log.Count(l => l == "redraw"));
        Assert.Equal(3, log.Count(l => l == "present"));
        Assert.Equal(["redraw", "present", "close"], log[^3..]);
    }

    [Fact]
    public void AScaleOfZeroFaultsAtTheDivision()
    {
        var (_, flight, _, _, _) = Make();
        Assert.Throws<ScriptFatalException>(() => flight.FlyTo(Missile, 140, 100, 0));
        Assert.Throws<ScriptFatalException>(() => flight.FlyTo(Missile, 140, 100, 256));        // only the low byte counts
    }

    [Fact]
    public void FlyingToAnActorAimsAtTheMiddleOfItsSprite()
    {
        var (rig, flight, _, _, _) = Make();
        rig.World.Actors.SetSpriteOrigin(Target, 200, 120);
        rig.World.Actors.SetBitmapSize(Target, 16, 10);

        flight.FlyToActor(Missile, Target, 1);

        // (200 + 16 / 2, 120 + 10 / 2)
        Assert.Equal((208, 125), rig.World.Actors.CachedPosition(Missile));
    }

    [Fact]
    public void TheHalvesOfTheTargetsSizeTruncateTowardsZero()
    {
        var (rig, flight, _, _, _) = Make();
        rig.World.Actors.SetSpriteOrigin(Target, 200, 120);
        rig.World.Actors.SetBitmapSize(Target, 15, 9);

        flight.FlyToActor(Missile, Target, 1);

        Assert.Equal((207, 124), rig.World.Actors.CachedPosition(Missile));
    }
}
