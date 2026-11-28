using DarkSun.Content;
using DarkSun.Content.Graphics;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Content.World;
using DarkSun.Core;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Persistence;
using DarkSun.Presentation;

namespace DarkSun.Host.Tests;

/// <summary>
/// The world's per-frame update on the lockstep party save (needs the player's game and the save, the maintainers' saved game SAVE01.SAV (not published) of the
/// project or the file DSUN_LOCKSTEP_SAVE names; without them the tests pass without checking anything): a party member given a
/// GoToTile order walks its route, frame by frame, to the tile, and the move-tile events fire on the way.
/// </summary>
public sealed class WorldUpdateTests
{
    private sealed class NoInput : ITextWindowInput
    {
        public void WaitForDismiss(TextWindow window)
        {
        }

        public int ChooseItem(TextWindow window) => 1;
    }

    private sealed class Recorder(ScriptEvents events) : ScriptMovementHost(events)
    {
        public List<(int Actor, int X, int Y, int Mode)> Moves { get; } = [];

        public override void Moved(int actor, int x, int y, int mode)
        {
            Moves.Add((actor, x, y, mode));
            base.Moved(actor, x, y, mode);
        }
    }

    private static string? Save()
    {
        var named = Environment.GetEnvironmentVariable("DSUN_LOCKSTEP_SAVE");
        if (!string.IsNullOrEmpty(named))
        {
            return File.Exists(named) ? named : null;
        }
        return TestInputs.Save("SAVE01.SAV");
    }

    [Fact]
    public void APartyMemberWalksItsGoxyRouteFrameByFrame()
    {
        var game = GameDirectory.Locate();
        var savePath = Save();
        if (game is null || savePath is null || !File.Exists(Path.Combine(game, "RGN02.GFF")))
        {
            return;
        }
        var bank = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(savePath))).Banks[0];
        var gpl = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "GPLDATA.GFF")));
        var region = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "RGN02.GFF")));
        var segobj = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "SEGOBJEX.GFF")));
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "RESOURCE.GFF")));
        var names = new WorldRegisters();
        var resources = new GameResources(segobj, resource);
        var world = SavedWorld.Restore(bank, gpl, region, names, new LoggedScriptWorld(_ => { }), resources);
        world.BitmapSizes = new BitmapSizes(resource, segobj, gpl, region);
        var random = new BorlandRandom { State = 1 };
        var machine = new ScriptMachine(new ScriptLibrary(gpl),
            new ScriptHost(names, world.Objects, new TextWindow(new NoInput()), world, random.Next), SavedScriptVariables.Read(bank));
        var events = new ScriptEvents(machine, world);
        var recorder = new Recorder(events);
        world.MovementHost = recorder;
        var update = new WorldUpdate(world, events);
        world.Registers.SelectedActor = 0;
        world.Engine.Input.CursorSource = 0;
        world.Registers.Mode = 0;
        // the story fight (Request 14) now runs to the end and starts combat, whose update is not ported (no walk happens in it): without a
        // cloning service the request goes to the host and stops the frame, as before
        world.Cloning = null;

        var (startX, startY) = world.Actors.CachedPosition(0);
        (int X, int Y) start = (startX >> 4, startY >> 4);
        (int X, int Y)? goal = null;
        foreach (var (dx, dy) in new[] { (3, 0), (-3, 0), (0, 3), (0, -3), (4, 2), (-4, -2), (2, 4), (-2, -4), (5, 0), (-5, 0) })
        {
            var (x, y) = (start.X + dx, start.Y + dy);
            world.IssueOrder(0, OrderKind.Coordinate, x, y);
            if (world.Paths.Direction(0) != PathTable.NoDirection && world.Orders.Kind(0) == OrderKind.Coordinate)
            {
                goal = (x, y);
                break;
            }
        }
        Assert.NotNull(goal);

        // the arena announcer's idle script runs on the first frames and stops at Request 14 (the story fight, held back above); as in the host, a script that stops ends that frame's work and the walk goes on
        var frames = 0;
        var stopped = 0;
        for (; frames < 4000; frames++)
        {
            update.Tick();
            try
            {
                update.Frame();
            }
            catch (ScriptUnsupportedException)
            {
                stopped++;
            }
            var (cx, cy) = world.Actors.CachedPosition(0);
            if (cx >> 4 == goal!.Value.X && cy >> 4 == goal.Value.Y && (world.Actors.Flags(0) & 0x20) == 0)
            {
                break;
            }
        }
        var (endX, endY) = world.Actors.CachedPosition(0);
        Assert.Equal(goal!.Value, (endX >> 4, endY >> 4));
        Assert.Contains(recorder.Moves, m => m.Actor == 0 && m.Mode == 0);
        Assert.All(recorder.Moves.Where(m => m.Actor == 0), m => Assert.True(Math.Abs(m.X - start.X) <= 6 && Math.Abs(m.Y - start.Y) <= 6));
        Assert.True(frames > 8, "a walk of several tiles takes several frames");
    }
}
