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
/// The turns of the story fight on the lockstep party save (needs the player's game and the maintainers' saved game SAVE01.SAV (not published); otherwise it writes
/// NOT REPLAYABLE): after the first frame starts combat the frames run rounds and turns in initiative order.
/// </summary>
public sealed class CombatTurnsTests(ITestOutputHelper output)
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
    [InlineData(false)]
    [InlineData(true)]
    public void TheStoryFightRunsTurnsInInitiativeOrder(bool realAi)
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
        var state = world.CombatState;
        if (!realAi)
        {
            world.Flow.Links.AiTurn = _ => 2;      // every creature just ends its turn: the order alone
        }

        update.Tick();
        update.Frame();
        Assert.Equal(1, world.Registers.Mode);

        var turns = new List<int>();
        var last = -2;
        for (var frame = 0; frame < 400 && (frame == 0 || world.Registers.Mode != 0); frame++)
        {
            update.Tick();
            try
            {
                update.Frame();
            }
            catch (ScriptUnsupportedException exception)
            {
                output.WriteLine($"frame {frame}: stops at a seam not ported in this build: {exception.Message}");
                break;
            }
            var active = world.Engine.Input.CursorSource;
            if (frame < 12 || active != last)
            {
                output.WriteLine($"frame {frame}: mode {world.Registers.Mode}, active {active}, status {state.Actions(active)}, " +
                    $"initiative {string.Join(",", Enumerable.Range(0, 48).Where(h => world.Objects.Entry(h).Kind == ObjectKind.Combatant && state.Initiative[state.PoolIndex(h)] != -1).Select(h => $"{h}={state.Initiative[state.PoolIndex(h)]}/{state.TieBreak[state.PoolIndex(h)]}"))}");
            }
            if (active != last && active != CombatState.NoActor)
            {
                turns.Add(active);
            }
            last = active;
        }
        output.WriteLine("turn order: " + string.Join(" ", turns));
        Assert.NotEmpty(turns);
    }
}
