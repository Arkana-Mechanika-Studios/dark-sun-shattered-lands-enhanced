using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Frontend;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.Regions;
using DarkSun.Persistence;
using DarkSun.Presentation.Gui;

namespace DarkSun.Presentation.Tests.Gui;

/// <summary>
/// A saved party over the player's game with the GUI stack made as a host makes it: the game folder, a saved game of the repository's saves (the maintainers' saved game SAVE01.SAV (not published)), the world
/// loaded by <see cref="GameSetup"/>, and a <see cref="GuiStack"/> whose options are the executable's data and the object archives. <see cref="Open"/> is null without the game or
/// the save, and the tests report nothing to check.
/// </summary>
internal sealed class InventoryRig
{
    private sealed class NoInput : ITextWindowInput
    {
        public void WaitForDismiss(TextWindow window)
        {
        }

        public int ChooseItem(TextWindow window) => 1;
    }

    private InventoryRig(string folder, PlayedGame game, GuiStack stack)
    {
        Folder = folder;
        Game = game;
        Stack = stack;
    }

    public string Folder { get; }

    public PlayedGame Game { get; }

    public GameWorld World => Game.World;

    public GuiStack Stack { get; }

    public static string? SavePath(string name = "SAVE01.SAV")
    {
        return TestInputs.Save(name);
    }

    public static InventoryRig? Open(string save = "SAVE01.SAV", Action<int>? fatal = null)
    {
        var folder = GameDirectory.Locate();
        var path = SavePath(save);
        if (folder is null || path is null || !File.Exists(Path.Combine(folder, "DSUN.EXE")) || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")))
        {
            return null;
        }
        var saved = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(path)));
        var game = GameSetup.Load(folder, saved.Banks[0], saved, new TextWindow(new NoInput()), new LoggedScriptWorld(_ => { }), NullRegionHost.Instance);
        var objects = new List<GffArchive> { game.Objects };
        if (game.RegionArchive(game.World.Region) is { } region)
        {
            objects.Add(region);
        }
        var stack = GuiStack.Create(GuiGameResources.Open(folder), new GuiStackOptions(Fatal: fatal, Parts: game.World.InterfaceData, Objects: objects));
        return new InventoryRig(folder, game, stack);
    }
}
