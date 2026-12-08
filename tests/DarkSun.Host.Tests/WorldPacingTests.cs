using DarkSun.Content;
using DarkSun.Content.Graphics;
using DarkSun.Content.Gff;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using System.Diagnostics;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The world window's real-time pacing. An actor takes at most one step per tick (the animation pass runs on the pending tick), so a loop that makes several ticks and then one
/// frame loses steps whenever the display is slower than 96 Hz; the window's loop makes a frame after each tick. Without the game and a saved game they report nothing to check.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class WorldPacingTests(ITestOutputHelper output)
{
    private sealed class Rig : IDisposable
    {
        public required WorldWindow Window;
        public required GameSession Game;
        public required GuiSession Gui;

        public void Dispose()
        {
            Window.Dispose();
            Gui.Dispose();
            SDL_Quit();
        }
    }

    private static Rig? Open()
    {
        var folder = GameDirectory.Locate();
        var save = TestInputs.Save("desert-d22a474c.SAV");
        if (folder is null || save is null || !SDL_Init(InitVideo))
        {
            return null;
        }
        PlayCommand.SetFolder(folder);
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "RESOURCE.GFF")));
        var shared = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF")));
        var textArt = TextWindowArt.Load(resource, shared);
        var art = GuiArt.Load(resource, shared, GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "SEGOBJEX.GFF"))), resource);
        var gui = new GuiSession(folder, visible: false);
        var window = new WorldWindow(textArt, visible: false, gui);
        var game = GameSession.Open(folder, save, window.Text, PlayCommand.MakeView, _ => { });
        window.Attach(game, art);
        game.RunFrame();
        return new Rig { Window = window, Game = game, Gui = gui };
    }

    // the distance in pixels the party walks in ten frames of a 60 Hz display (a sixth of a second, 16 ticks) after a walk click, shorter than the walk; the driver makes the loop's
    // calls for each frame
    private (int Pixels, uint Ticks) Walk(Action<GameSession, int> frame)
    {
        using var rig = Open();
        if (rig is null)
        {
            return (-1, 0);
        }
        var game = rig.Game;
        rig.Window.PointerClick(240, 150, right: false);
        var from = game.World.Actors.CachedPosition(0);
        var start = game.World.Engine.Animations.Clock;
        for (var number = 1; number <= 10; number++)
        {
            frame(game, number);
        }
        var to = game.World.Actors.CachedPosition(0);
        return (Math.Abs(to.X - from.X) + Math.Abs(to.Y - from.Y), game.World.Engine.Animations.Clock - start);
    }

    [Fact]
    public void AnActorTakesOneStepPerTickAtAnyFrameRate()
    {
        // the old loop's shape on a 60 Hz display: the clock is synchronised, then one frame runs
        var burst = Walk((game, number) =>
        {
            game.SyncClock(number * 1000 / 60);
            game.RunFrame();
        });
        // the window's loop on the same display: each due tick is made with a frame after it
        var paced = Walk((game, number) =>
        {
            var due = (int)(GameSession.Ticks(number * 1000 / 60) - GameSession.Ticks((number - 1) * 1000 / 60));
            for (var tick = 0; tick < due; tick++)
            {
                game.Update.Tick();
                game.RunFrame();
            }
        });
        if (burst.Pixels < 0)
        {
            return;
        }
        output.WriteLine($"ten frames at 60 Hz: burst loop {burst.Pixels} px in {burst.Ticks} ticks, paced loop {paced.Pixels} px in {paced.Ticks} ticks");
        Assert.Equal(paced.Ticks, burst.Ticks);
        // the burst loop takes one step per frame (a diagonal step is 8 pixels), the paced loop one per tick (the first tick only plans the walk)
        Assert.True(burst.Pixels <= 8 * 10, $"burst {burst.Pixels}");
        Assert.True(paced.Pixels >= 4 * ((int)paced.Ticks - 1), $"paced {paced.Pixels}");
        Assert.True(paced.Pixels >= burst.Pixels + 16, $"paced {paced.Pixels} burst {burst.Pixels}");
    }

    // orig: _main's loop calls sub_2D3E5 (exe 0x227E5) after the idle pump sub_27661; nothing else calls either. The product's pass (RunFrame) tops the
    // points up and restarts the clock; the recorder's frame (the idle pump alone, RunIdleFrame) leaves the clock alone
    [Fact]
    public void TheMainLoopPassRunsThePassiveRegenerationAndTheIdleFrameDoesNot()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var world = rig.Game.World;
        var start = world.Registers.Time - 301;
        world.Regeneration.LastTime = start;
        rig.Game.RunIdleFrame();
        Assert.Equal(start, world.Regeneration.LastTime);
        rig.Game.RunFrame();
        Assert.Equal(world.Registers.Time, world.Regeneration.LastTime);
    }

    // orig: _main's colour-cycle step (DS:1194 set by the timer routine, then sub_333FC) belongs to the main loop's pass, not to the idle pump the recorder's frame calls: the
    // screen witness of oracle/contracts/sweeps/regions/rgn1e-walls-x2 shows the original's DAC still as loaded in the cycled entries after its idle frames
    [Fact]
    public void TheMainLoopPassStepsTheColourCyclesAndTheIdleFrameDoesNot()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var game = rig.Game;
        var steps = 0;
        game.CycleDisplay = _ => steps++;
        game.Update.PaletteDue = true;
        game.RunIdleFrame();
        Assert.Equal(0, steps);
        Assert.True(game.Update.PaletteDue);
        game.RunFrame();
        Assert.Equal(1, steps);
        Assert.False(game.Update.PaletteDue);
    }

    // the party's distance in pixels over a number of ticks after a walk click (the window's own tick and frame step), and the world frames made
    private (int Pixels, long Frames)? WalkTicks(int frameTicks, int ticks, bool pressOnly)
    {
        using var rig = Open();
        if (rig is null)
        {
            return null;
        }
        rig.Window.FrameTicks = frameTicks;
        var from = rig.Game.World.Actors.CachedPosition(0);
        if (pressOnly)
        {
            rig.Window.PointerPress(240, 150, right: false);
        }
        else
        {
            rig.Window.PointerClick(240, 150, right: false);
        }
        rig.Window.Ticks(ticks);
        var to = rig.Game.World.Actors.CachedPosition(0);
        return (Math.Abs(to.X - from.X) + Math.Abs(to.Y - from.Y), rig.Window.Frames);
    }

    [Fact]
    public void TheWalkStartsOnThePressNotTheRelease()
    {
        // orig: the view control answers the left press (notification 0x40); the release (0x20) only clears DS:0BBF
        var pressed = WalkTicks(1, 12, pressOnly: true);
        var clicked = WalkTicks(1, 12, pressOnly: false);
        if (pressed is null || clicked is null)
        {
            return;
        }
        output.WriteLine($"12 ticks after the press alone: {pressed.Value.Pixels} px; after press and release: {clicked.Value.Pixels} px");
        Assert.True(pressed.Value.Pixels >= 4 * 10, $"press alone {pressed.Value.Pixels}");
        // the release neither walks again nor stops the walk
        Assert.Equal(clicked.Value.Pixels, pressed.Value.Pixels);
    }

    [Fact]
    public void AWorldFrameComesEveryFrameTicksTicksAndTheWalkSlowsInProportion()
    {
        var fast = WalkTicks(1, 16, pressOnly: false);
        var paced = WalkTicks(WorldFeel.DefaultFrameTicks, 16, pressOnly: false);
        var slow = WalkTicks(WorldFeel.DefaultFrameTicks, 96, pressOnly: false);
        if (fast is null || paced is null || slow is null)
        {
            return;
        }
        output.WriteLine($"16 ticks: {fast.Value.Frames} frames {fast.Value.Pixels} px at 1 tick per frame; {paced.Value.Frames} frames {paced.Value.Pixels} px at {WorldFeel.DefaultFrameTicks}; 96 ticks at {WorldFeel.DefaultFrameTicks}: {slow.Value.Frames} frames {slow.Value.Pixels} px");
        Assert.Equal(16, fast.Value.Frames);
        Assert.Equal(16 / WorldFeel.DefaultFrameTicks, paced.Value.Frames);
        Assert.Equal(96 / WorldFeel.DefaultFrameTicks, slow.Value.Frames);
        // the first frames of the walk are diagonal steps of 8 pixels: one frame per FrameTicks ticks goes only that fraction of the way
        Assert.True(paced.Value.Pixels <= 8 * paced.Value.Frames, $"paced {paced.Value.Pixels}");
        Assert.True(fast.Value.Pixels >= 3 * paced.Value.Pixels, $"fast {fast.Value.Pixels} paced {paced.Value.Pixels}");
    }

    [Fact]
    public void TheSmoothingShowsTheTimelineOneFramePeriodBehindAndNeverMovesTheGame()
    {
        var positions = new (ushort X, ushort Y)[ActorTable.Capacity];
        var smoothing = new WorldSmoothing(1000, 100);
        positions[3] = (100, 200);
        smoothing.Frame(a => positions[a], 50, 60, 0);
        smoothing.Present(10);
        Assert.Equal((0, 0), smoothing.ActorOffset(3, 100, 200));
        Assert.Equal((50, 60), smoothing.ViewOrigin);
        // a frame, due at 5000 after a long stall, moves actor 3 by 4 pixels and the view by 16: the old place is held until the last period before it, and the drawing is one period behind
        positions[3] = (104, 200);
        smoothing.Frame(a => positions[a], 66, 60, 5000);
        Assert.True(smoothing.Animating(5000));
        smoothing.Present(5000);
        Assert.Equal((-4, 0), smoothing.ActorOffset(3, 104, 200));
        var last = -4;
        for (var now = 5100; now <= 6100; now += 100)
        {
            smoothing.Present(now);
            var offset = smoothing.ActorOffset(3, 104, 200).X;
            // moving toward the game's place, never back
            Assert.InRange(offset, last, 0);
            last = offset;
        }
        Assert.Equal(0, last);
        Assert.Equal((0, 0), smoothing.ActorOffset(4, 0, 0));
        // the scroll's 16 pixels are spread over four frame periods, ending at the game's origin (and the picture is not still animating after that)
        var origins = new List<int>();
        for (var now = 6200; now <= 11000; now += 100)
        {
            smoothing.Present(now);
            origins.Add(smoothing.ViewOrigin.X);
        }
        Assert.Equal(66, origins[^1]);
        Assert.Equal(origins.Order(), origins);
        Assert.False(smoothing.Animating(11000));
        // a change outside a frame is a tentative key where the next frame is due; the frame confirms it
        positions[3] = (108, 200);
        smoothing.Sync(a => positions[a], 66, 60, 11500);
        smoothing.Frame(a => positions[a], 66, 60, 12000);
        smoothing.Present(13000);
        Assert.Equal((0, 0), smoothing.ActorOffset(3, 108, 200));
        // a jump bigger than SnapPixels (a region change) is drawn at once
        positions[3] = (108 + WorldSmoothing.SnapPixels + 1, 200);
        smoothing.Frame(a => positions[a], 66, 60, 14000);
        smoothing.Present(14000);
        Assert.Equal((0, 0), smoothing.ActorOffset(3, 108 + WorldSmoothing.SnapPixels + 1, 200));
    }

    [Fact]
    public void AnInputFrameBetweenTwoWorldFramesDoesNotTakeTheTicksAnimationStep()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var game = rig.Game;
        rig.Window.PointerClick(240, 150, right: false);
        game.Update.Tick();
        var from = game.World.Actors.CachedPosition(0);
        var clock = game.World.Engine.Animations.Clock;
        // the mouse reports many times between two ticks: each report's frame work leaves the pending tick for the world frame that owns it, so the walk does not speed up with the mouse
        for (var report = 0; report < 20; report++)
        {
            rig.Window.EventFrame();
        }
        Assert.Equal(from, game.World.Actors.CachedPosition(0));
        Assert.True(game.Update.TickPending);
        Assert.Equal(clock, game.World.Engine.Animations.Clock);
        // the frame itself takes it
        game.RunFrame();
        Assert.False(game.Update.TickPending);
    }

    [Fact]
    public void TheRendererDrawsAnActorAtItsOffsetPlaceOnlyWhileAskedTo()
    {
        using var rig = Open();
        if (rig is null || rig.Game.View is not RendererWorldView view)
        {
            return;
        }
        var world = rig.Game.World;
        var plain = new IndexedCanvas(320, 200);
        var zero = new IndexedCanvas(320, 200);
        var shifted = new IndexedCanvas(320, 200);
        var after = new IndexedCanvas(320, 200);
        view.Draw(plain, world, world.Engine.View.X, world.Engine.View.Y);
        view.Draw(zero, world, world.Engine.View.X, world.Engine.View.Y, _ => (0, 0));
        view.Draw(shifted, world, world.Engine.View.X, world.Engine.View.Y, actor => actor == 0 ? (-6, 0) : (0, 0));
        view.Draw(after, world, world.Engine.View.X, world.Engine.View.Y);
        Assert.Equal(plain.Pixels, zero.Pixels);
        Assert.NotEqual(plain.Pixels, shifted.Pixels);
        // the offset is for that one drawing; the game's own state is untouched
        Assert.Equal(plain.Pixels, after.Pixels);
    }

    [Fact]
    public void TheWindowLoopKeepsTheClockAtNinetySixAndFramesAtOneInFrameTicksTicksInRealTime()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        rig.Window.FrameTicks = WorldFeel.DefaultFrameTicks;
        var game = rig.Game;
        var clock = game.World.Engine.Animations.Clock;
        var dropped = game.Pacer.DroppedTicks;
        rig.Window.PointerPress(240, 150, right: false);
        var from = game.World.Actors.CachedPosition(0);
        // the loop runs for two seconds, then the host's end request stops it (an SDL quit opens the original's quit menu now)
        var stopper = new Thread(() =>
        {
            Thread.Sleep(2000);
            rig.Window.RequestEnd();
        });
        stopper.Start();
        var watch = Stopwatch.StartNew();
        rig.Window.Run();
        var seconds = watch.Elapsed.TotalSeconds;
        stopper.Join();
        var ticks = game.World.Engine.Animations.Clock - clock;
        var to = game.World.Actors.CachedPosition(0);
        var skipped = game.Pacer.DroppedTicks - dropped;
        output.WriteLine($"{seconds:F2} s: {ticks} ticks ({ticks / seconds:F1} a second, {skipped} dropped in stalls), {rig.Window.Frames} frames ({rig.Window.Frames / seconds:F1} a second, one per {(double)ticks / Math.Max(1, rig.Window.Frames):F2} ticks), party moved {Math.Abs(to.X - from.X) + Math.Abs(to.Y - from.Y)} px");
        // never faster than the clock; slower only by the ticks a stall dropped (a loaded machine starves the loop, and the pacer drops that time by design)
        Assert.InRange(ticks / seconds, 0, 100);
        // every elapsed tick is run or dropped, except a backlog the pacer may still hold undropped (up to MaxLagTicks, at the end and once at the loop's start)
        // and the loop's entry and exit (50 ms): a rate bound of 92 a second allowed only 8 ticks in 2 s and failed under an integration's load (91.9)
        Assert.InRange(ticks + skipped, seconds * GameSession.TicksPerSecond - 2 * TickPacer.MaxLagTicks - 0.05 * GameSession.TicksPerSecond, seconds * 100);
        Assert.InRange((double)ticks / rig.Window.Frames, WorldFeel.DefaultFrameTicks * 0.95, WorldFeel.DefaultFrameTicks * 1.08);
    }

    [Fact]
    public void TheTickScheduleHoldsTheClockRateAndDropsAnOldBacklog()
    {
        var pacer = new TickPacer();
        pacer.Reset(100);
        var first = pacer.NextDeadline(100);
        Assert.InRange(pacer.NextDeadline(101) - first, Stopwatch.Frequency / 96 - 1, Stopwatch.Frequency / 96 + 1);
        Assert.False(pacer.Due(100));
        // four ticks late: the ticks that follow clock 100 .. 103 are all due (the one that follows 104 is not yet)
        Thread.Sleep(45);
        Assert.True(pacer.Due(100));
        Assert.True(pacer.Due(103));
        Assert.False(pacer.Due(110));
        // a long stall (more than TickPacer.MaxLagTicks ticks): the backlog is dropped, the next tick is due now and the one after it a period later, not at once
        Thread.Sleep(150);
        Assert.True(pacer.Due(103));
        Assert.False(pacer.Due(104));
        Assert.False(pacer.Due(105));
    }

    [Fact]
    public void AHoldOfNinetySixTicksTakesASecondAndEachTickIsOnTime()
    {
        var old = Stopwatch.StartNew();
        for (var tick = 0; tick < 96; tick++)
        {
            Thread.Sleep(1000 / GameSession.TicksPerSecond);
        }
        var oldMilliseconds = old.Elapsed.TotalMilliseconds;

        var pacer = new TickPacer();
        var clock = 0u;
        pacer.Reset(clock);
        var late = new List<double>();
        var watch = Stopwatch.StartNew();
        for (var tick = 1; tick <= 96; tick++)
        {
            pacer.Await(clock);
            late.Add(watch.Elapsed.TotalMilliseconds - tick * 1000.0 / 96);
            clock++;
        }
        var milliseconds = watch.Elapsed.TotalMilliseconds;
        output.WriteLine($"96 holds: Thread.Sleep(10) {oldMilliseconds:F1} ms, paced {milliseconds:F1} ms, latest tick {late.Max():F2} ms late, earliest {late.Min():F2} ms");
        // a shared machine (a CI runner, which sets CI=true, or the test runner's last attempt on a machine busy with other work, which sets
        // DSUN_SHARED_MACHINE=1) may hold the thread for a frame or more at any moment: there only the second's pace is checked, loosely
        var shared = Environment.GetEnvironmentVariable("CI") == "true" || Environment.GetEnvironmentVariable("DSUN_SHARED_MACHINE") == "1";
        Assert.InRange(milliseconds, 995, shared ? 1100 : 1010);
        if (!shared)
        {
            Assert.InRange(late.Max(), 0, 3);
        }
    }
}
