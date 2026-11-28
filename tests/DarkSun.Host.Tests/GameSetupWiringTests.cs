using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Regions;
using DarkSun.Persistence;
using DarkSun.Presentation;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// What GameSetup.Load connects for both hosts (needs the player's game and the maintainers' saved game SAVE01.SAV (not published); otherwise it writes NOT REPLAYABLE): the product
/// request host, the queued-effect time host, the item scripts of the inventory and the door script; a game folder without DSUN.EXE fails at once.
/// </summary>
public sealed class GameSetupWiringTests(ITestOutputHelper output)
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
    public void LoadConnectsTheWorldsHostsAndServices()
    {
        var folder = GameDirectory.Locate();
        var path = Save();
        if (folder is null || path is null || !File.Exists(Path.Combine(folder, "DSUN.EXE")))
        {
            output.WriteLine("NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var save = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(path)));
        var game = GameSetup.Load(folder, save.Banks[0], save, new TextWindow(new NoInput()), new LoggedScriptWorld(_ => { }), NullRegionHost.Instance);
        Assert.IsType<WorldRequestHost>(game.World.Engine.Host);
        Assert.IsType<QueuedEffectTimeHost>(game.World.Time.Host);
        Assert.IsType<DarkSun.Core.World.Inventory.ItemScripts>(game.World.ItemUse.Services);
        Assert.NotNull(game.World.ActorUse.Door);
        Assert.NotNull(game.World.ItemTrade.Instantiate);
    }

    [Fact]
    public void LoadFailsWhenTheGameFolderHasNoExecutable()
    {
        var folder = GameDirectory.Locate();
        var path = Save();
        if (folder is null || path is null || !File.Exists(Path.Combine(folder, "DSUN.EXE")))
        {
            output.WriteLine("NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        // a private copy of the game folder's archives, without the executable
        var copy = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(path))!, "tmp", "dsun-noexe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(copy);
        try
        {
            foreach (var name in new[] { "GPLDATA.GFF", "SEGOBJEX.GFF", "RESOURCE.GFF", "RGN02.GFF" })
            {
                File.Copy(Path.Combine(folder, name), Path.Combine(copy, name));
            }
            var save = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(path)));
            Assert.Throws<FileNotFoundException>(() =>
                GameSetup.Load(copy, save.Banks[0], save, new TextWindow(new NoInput()), new LoggedScriptWorld(_ => { }), NullRegionHost.Instance));
        }
        finally
        {
            Directory.Delete(copy, true);
        }
    }
}
