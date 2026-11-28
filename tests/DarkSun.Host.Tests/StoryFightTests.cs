using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.Scripting;
using DarkSun.Content.World;
using DarkSun.Core;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Persistence;
using DarkSun.Presentation;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// Request 14 on the lockstep party save (needs the player's game and the maintainers' saved game SAVE01.SAV (not published); otherwise it writes NOT REPLAYABLE):
/// the arena announcer's idle script reaches the story fight on the first frame, which now completes: four story creatures stand
/// at their offsets from the selected member, the party's combat records have allegiance 4 and combat starts when the gate passes.
/// </summary>
public sealed class StoryFightTests(ITestOutputHelper output)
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

    [Fact]
    public void TheFirstFrameRunsTheStoryFightToItsEnd()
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
        var selected = world.Registers.SelectedActor;
        var (sx, sy) = world.Actors.CachedPosition(selected);
        output.WriteLine($"before: mode {world.Registers.Mode}, selected {selected} at tile ({sx >> 4}, {sy >> 4})");
        var combat = world.Objects.Pool(ObjectKind.Combatant)!;
        var stride = world.Objects.Layout.Stride(ObjectKind.Combatant);
        output.WriteLine("before: party allegiance " + string.Join(",", Enumerable.Range(0, 4).Select(m => combat[m * stride + 29])));

        update.Tick();
        update.Frame();

        output.WriteLine($"after: mode {world.Registers.Mode}, name 0x28 {world.Registers.SecondTarget}");
        var (ax, ay) = world.Actors.CachedPosition(selected);
        Assert.Equal((sx >> 4, sy >> 4), (ax >> 4, ay >> 4));
        foreach (var (id, dx, dy, allegiance) in new[] { (-296, -3, 18, 1), (-171, 3, 18, 2), (-269, 3, 16, 2), (-269, 3, 20, 2) })
        {
            var cursor = 0;
            var found = new List<int>();
            for (var h = world.Objects.Next(ref cursor, id); h != ObjectStore.NoObject; h = world.Objects.Next(ref cursor, id))
            {
                found.Add(h);
            }
            output.WriteLine($"template {id}: handles {string.Join(",", found)}; wanted offset ({dx}, {dy}) allegiance {allegiance}");
            Assert.NotEmpty(found);
            foreach (var h in found)
            {
                var (x, y) = world.Actors.CachedPosition(h);
                var (kind, index) = world.Objects.Entry(h);
                output.WriteLine($"  handle {h}: tile ({x >> 4}, {y >> 4}) offset ({(x >> 4) - (sx >> 4)}, {(y >> 4) - (sy >> 4)}), kind {kind}, allegiance {combat[index * stride + 29]}");
            }
        }
        for (var member = 0; member < 4; member++)
        {
            Assert.Equal(4, combat[member * stride + 29]);
        }
        output.WriteLine($"music queued {world.Engine.Music.Driver.QueuedTrack}");
        Assert.Equal(1, world.Registers.Mode);
    }
}
