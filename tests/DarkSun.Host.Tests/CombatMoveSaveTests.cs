using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.Scripting;
using DarkSun.Content.World;
using DarkSun.Core;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Persistence;
using DarkSun.Presentation;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The combat step on the lockstep party save (needs the player's game and the maintainers' saved game SAVE01.SAV (not published); otherwise it writes NOT REPLAYABLE):
/// after the story fight starts, a creature given the order to walk up to a party member walks toward it, step by step, through
/// CombatMove.Walk and the animation pass, spending 10 movement points per straight step and 14 per diagonal.
/// </summary>
public sealed class CombatMoveSaveTests(ITestOutputHelper output)
{
    private sealed class NoInput : ITextWindowInput
    {
        public void WaitForDismiss(TextWindow window)
        {
        }

        public int ChooseItem(TextWindow window) => 1;
    }

    private static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACreatureWalksTowardThePartySpendingMovementPoints(bool animationsOn)
    {
        var game = GameDirectory.Locate();
        var savePath = Save();
        if (game is null || savePath is null || !File.Exists(Path.Combine(game, "RGN02.GFF")))
        {
            output.WriteLine("NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var bank = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(savePath))).Banks[0];
        var gpl = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "GPLDATA.GFF")));
        var region = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "RGN02.GFF")));
        var segobj = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "SEGOBJEX.GFF")));
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "RESOURCE.GFF")));
        var names = new WorldRegisters();
        var world = SavedWorld.Restore(bank, gpl, region, names, new LoggedScriptWorld(_ => { }), new GameResources(segobj, resource));
        world.BitmapSizes = new BitmapSizes(resource, segobj, gpl, region);
        var random = new BorlandRandom { State = 1 };
        var machine = new ScriptMachine(new ScriptLibrary(gpl),
            new ScriptHost(names, world.Objects, new TextWindow(new NoInput()), world, random.Next), SavedScriptVariables.Read(bank));
        var events = new ScriptEvents(machine, world);
        var update = new WorldUpdate(world, events);
        update.Tick();
        update.Frame();                                    // the story fight starts: name 0x20 becomes 1
        Assert.Equal(1, world.Registers.Mode);
        update.Stepping.CommandMovement = animationsOn;

        var cursor = 0;
        var creature = world.Objects.Next(ref cursor, -269);
        Assert.InRange(creature, 4, 47);
        var state = world.CombatState;
        var pool = world.Objects.Entry(creature).Index;
        var combat = world.Objects.Pool(ObjectKind.Combatant)!;
        var stride = world.Objects.Layout.Stride(ObjectKind.Combatant);
        var speed = combat[pool * stride + 0x1B];
        state.Initiative[pool] = 5;
        state.ActionWords[pool] = CombatState.HasMoves;
        state.SetMoves(pool, (short)(speed * 10));
        var attacks = new List<(int, int, int)>();
        world.CombatMove.Attack = (a, t, d) => attacks.Add((a, t, d));
        // the path planner reaches 16 steps: stand the creature 8 tiles south of member 0 (the story spawn is 16 to 18 tiles away)
        var (mx, my) = world.Actors.CachedPosition(0);
        world.Placer.Place(creature, mx, (ushort)(my + 8 * 16));
        world.Orders.SetOrder(creature, 0, 0, 19);         // walk up to party member 0
        world.PathService.Run(creature, true);
        var start = world.Actors.CachedPosition(creature);
        var target = world.Actors.CachedPosition(0);
        output.WriteLine($"animations {(animationsOn ? "on" : "off")}: creature {creature} (move rating {speed}) at tile ({start.X >> 4}, {start.Y >> 4}) walks toward member 0 at ({target.X >> 4}, {target.Y >> 4}); moves {state.Moves(pool)}");
        output.WriteLine($"order kind {world.Orders.Kind(creature)} target {world.Orders.Target(creature)} path dir {world.Paths.Direction(creature)} visible {world.Actors.VisibleIndex(creature)} flags {world.Actors.Flags(creature):X} status {state.Actions(creature)} anim {world.Actors.Animation(creature)}");
        var tiles = new List<(int X, int Y)>();
        var spent = 0;
        for (var iteration = 0; iteration < 20000 && attacks.Count == 0; iteration++)
        {
            update.Tick();
            var before = state.Moves(pool);
            var (bx, by) = world.Actors.CachedPosition(creature);
            var direction = world.CombatMove.Walk(creature);
            if (direction != CombatWalk.NoDirection)
            {
                var after = state.Moves(pool);
                spent += before - after;
                output.WriteLine($"  step {tiles.Count + 1} dir {direction} from ({bx >> 4}, {by >> 4}): moves {before} -> {after}, status {state.ActionWords[pool]:X}");
                tiles.Add((bx >> 4, by >> 4));
            }
            update.AnimationPass(true);   // the turn machine would start new rounds meanwhile
            if (state.Moves(pool) == 0 && (world.Actors.Flags(creature) & 0x20) == 0)
            {
                break;
            }
        }
        var (ex, ey) = world.Actors.CachedPosition(creature);
        output.WriteLine($"ended at ({ex >> 4}, {ey >> 4}) after {tiles.Count} steps, {spent} points spent, moves left {state.Moves(pool)}, attacks {attacks.Count}");
        Assert.NotEmpty(tiles);
        Assert.Single(attacks);                            // arrival: the order is cleared and the attack seam called with distance 1
        Assert.Equal((creature, 0, 1), attacks[0]);
        Assert.Equal(OrderKind.None, world.Orders.Kind(creature));
        Assert.Equal(speed * 10 - state.Moves(pool), spent);
        Assert.True(spent >= tiles.Count * 10);
        var movedTiles = Math.Max(Math.Abs((ex >> 4) - (start.X >> 4)), Math.Abs((ey >> 4) - (start.Y >> 4)));
        Assert.True(movedTiles >= tiles.Count - 1, $"{movedTiles} tiles moved for {tiles.Count} steps");
    }
}
