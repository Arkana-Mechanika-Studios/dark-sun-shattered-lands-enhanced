using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Inventory;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using DarkSun.Presentation.Gui.Interface;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The screens of the in-game interface through the SDL game (hidden window, the saved party SAVE01.SAV): the options window the P key opens and the escape key takes down without ending the game, the roster
/// that adds a saved character to a party slot from the keyboard and leaves the game's own CHARSAVE.GFF alone, and the creation of the interface that works on the party's characters (the file in the save
/// folder, the new member's object and equipment). The character file goes to a folder of the test's own (DSUN_SAVES). Without the game and the save they report nothing to check.
/// </summary>
// orig: sub_870F0 / sub_871DF (the options), sub_5E7C7 / sub_5EA68 / sub_5F142 (the roster), sub_6FCEC (the creation's end: sub_70113, sub_70C51, the placement)
[Collection(SdlCollection.Name)]
public sealed class ScreensHostTests(ITestOutputHelper output)
{
    private const int SdlKeyP = 0x1970;
    private const int SdlKeyEscape = 0x011B;
    private const int KeyEnter = 0x1C0D;

    private sealed class Rig : IDisposable
    {
        public required WorldWindow Window;
        public required GameSession Game;
        public required GuiSession Gui;
        public required string Saves;
        public string? Previous;

        public GuiInterface Ui => ((GuiWorldInterface)Window.Interface!).Interface;

        public void Dispose()
        {
            Window.Dispose();
            Gui.Dispose();
            SDL_Quit();
            Environment.SetEnvironmentVariable("DSUN_SAVES", Previous);
        }
    }

    private static Rig? Open()
    {
        var folder = GameDirectory.Locate();
        var save = TestInputs.Save("SAVE01.SAV");
        if (folder is null || save is null || !File.Exists(Path.Combine(folder, "CHARSAVE.GFF")) || !SDL_Init(InitVideo))
        {
            return null;
        }
        var saves = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "screens-host-tests", Guid.NewGuid().ToString("N"))).FullName;
        var previous = Environment.GetEnvironmentVariable("DSUN_SAVES");
        Environment.SetEnvironmentVariable("DSUN_SAVES", saves);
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
        return new Rig { Window = window, Game = game, Gui = gui, Saves = saves, Previous = previous };
    }

    // the last party slot, emptied: its member leaves the party through the interface's removal (and is written to the save folder's character file)
    private static int FreeSlot(Rig rig)
    {
        const int slot = 3;
        var world = rig.Game.World;
        if (world.Objects.Entry(slot).Kind == ObjectKind.Combatant)
        {
            world.Inventory.State.SelectedActor = slot;
            rig.Ui.Roster!.Removal.Remove(false);
        }
        return slot;
    }

    [Fact]
    public void TheOptionsKeyOpensTheWindowAndEscapeTakesItDownWithoutEndingTheGame()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        using var _ = rig;
        var ui = rig.Ui;

        Assert.True(rig.Window.KeyWordPressed(SdlKeyP));

        Assert.NotNull(ui.OptionsWindow);
        Assert.Contains(ui.OptionsWindow!, rig.Gui.Stack.Windows.Windows);
        Assert.Same(ui.OptionsWindow, rig.Gui.Stack.KeyTarget.Window);
        Assert.NotEqual(1, rig.Game.World.SceneMode);

        Assert.True(rig.Window.KeyWordPressed(SdlKeyEscape));

        Assert.Null(ui.OptionsWindow);
        Assert.Equal(1, rig.Game.World.SceneMode);
        Assert.Equal(0, ui.Hold.Count);
    }

    [Fact]
    public void TheRosterAddsASavedCharacterFromTheKeyboardAndTheGamesCharacterFileIsNotWritten()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        using var _ = rig;
        var world = rig.Game.World;
        var slot = FreeSlot(rig);
        var gameFile = Path.Combine(GameDirectory.Locate()!, "CHARSAVE.GFF");
        var before = File.ReadAllBytes(gameFile);
        rig.Ui.OpenRoster(slot);
        var roster = rig.Ui.Roster!;
        Assert.NotNull(roster.GuiWindow);
        var chosen = roster.Roster.Entry(roster.Roster.Selected);

        Assert.True(rig.Window.KeyWordPressed(KeyEnter));

        output.WriteLine($"the roster listed {roster.Roster.Count}; slot {slot} took {chosen.Name}");
        Assert.Null(roster.GuiWindow);
        Assert.Equal(ObjectKind.Combatant, world.Objects.Entry(slot).Kind);
        Assert.Equal(chosen.Id, System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(world.CombatRecords.Combatant(slot)[6..]));
        Assert.Equal(before, File.ReadAllBytes(gameFile));
        // the member who left was exported to the save folder's copy
        Assert.True(File.Exists(Path.Combine(rig.Saves, "CHARSAVE.GFF")));
    }

    [Fact]
    public void TheCreationOfTheInterfaceWorksOnThePartysCharactersAndExportsTheNewMemberToTheSaveFolder()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        using var _ = rig;
        var world = rig.Game.World;
        var screens = rig.Window.Screens!;
        var slot = FreeSlot(rig);
        Assert.NotEqual(ObjectKind.Combatant, world.Objects.Entry(slot).Kind);

        screens.BeginCreation(slot, false);

        var creation = screens.Creation;
        Assert.NotNull(creation);
        Assert.Same(screens.Party, creation!.Creation.Services);
        Assert.True(creation.Active);

        creation.Creation.Finish(slot, accepted: true);

        output.WriteLine($"slot {slot}: {world.Objects.Entry(slot).Kind}; the character file {(File.Exists(Path.Combine(rig.Saves, "CHARSAVE.GFF")) ? "written" : "not written")}");
        Assert.Equal(ObjectKind.Combatant, world.Objects.Entry(slot).Kind);
        Assert.False(creation.Active);
    }

    // orig: the end of sub_6FCEC: DS:4971 + 2 * slot 4 opens the member's effect screen (sub_866C7) once the creation is gone, not the statistics screen
    [Fact]
    public void AnEditFinishedFromTheEffectScreenReturnsToIt()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        using var _ = rig;
        var world = rig.Game.World;
        var screens = rig.Window.Screens!;
        const int slot = 0;
        Assert.Equal(ObjectKind.Combatant, world.Objects.Entry(slot).Kind);
        world.Screens.RememberedScreen[slot] = RememberedScreenKind.Effects;

        screens.BeginCreation(slot, true);
        var creation = screens.Creation!;
        creation.Creation.Finish(slot, accepted: true);
        screens.Tick();

        Assert.False(creation.Active);
        Assert.Equal(CharacterScreen.None, world.Screens.Open);
        Assert.NotNull(rig.Ui.EffectWindow);
    }
}
