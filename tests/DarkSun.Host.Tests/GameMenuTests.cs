using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The running game's own menu: Escape, F3 and Alt-X run the original's quit menu (sub_79E43 -> sub_5F861), F1 and F2 its save and load selectors, Tab its command bar;
/// the program's old stand-ins F5 / F9 are gone (F5 is the original's sound switch); QUIT ends the program, SAVE AND QUIT ends it after a confirmed save and a cancelled selector does not;
/// the window's close button takes the Alt-X route. Without the game and a saved game in a non-combat region they report nothing to check.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class GameMenuTests(ITestOutputHelper output) : IDisposable
{
    private const ushort Escape = 0x011B, F1 = 0x3B00, F2 = 0x3C00, F5 = 0x3F00, F9 = 0x4300, AltX = 0x2D00;
    private readonly string _saves = Path.Combine(Path.GetTempPath(), "dsun-gamemenu-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_saves))
        {
            Directory.Delete(_saves, recursive: true);
        }
    }

    private sealed class Rig : IDisposable
    {
        public required WorldWindow Window;
        public required GameSession Game;
        public required GuiSession Gui;
        public required GuiArt Art;

        /// <summary>The menu items the modal menus take, in order (1 to 3 for a button, 0 for cancel); the number of waits is kept.</summary>
        public Queue<int> Answers { get; } = new();

        public int Waits;

        public void Dispose()
        {
            Window.Dispose();
            Gui.Dispose();
            SDL_Quit();
        }
    }

    private Rig? Open()
    {
        var folder = GameDirectory.Locate();
        var save = TestInputs.Save("desert-d22a474c.SAV");
        if (folder is null || save is null || !SDL_Init(InitVideo))
        {
            return null;
        }
        Directory.CreateDirectory(_saves);
        Environment.SetEnvironmentVariable("DSUN_SAVES", _saves);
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
        var rig = new Rig { Window = window, Game = game, Gui = gui, Art = art };
        ((IReplaySeam<Func<GuiMessage>>)gui).Answer = () =>
        {
            rig.Waits++;
            var answer = rig.Answers.Count > 0 ? rig.Answers.Dequeue() : 0;
            return answer == 0 ? GuiMessage.KeyPressed(Escape) : GuiMessage.ControlPressed(PopupButtonMenu.FirstLargeButton + answer - 1);
        };
        return rig;
    }

    [Fact]
    public void EscapeAsksTheOriginalsQuitMenuAndCancelGoesOn()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        Assert.Equal(0, rig.Game.World.Registers.Mode);
        Assert.True(rig.Window.KeyWordPressed(Escape));
        Assert.Equal(1, rig.Waits);
        Assert.False(rig.Window.SaveMenu!.Active);
        // F3 and Alt-X are the same menu
        Assert.True(rig.Window.KeyWordPressed(0x3D00));
        Assert.True(rig.Window.KeyWordPressed(AltX));
        Assert.Equal(3, rig.Waits);
    }

    [Fact]
    public void TheQuitMenusQuitEndsTheProgramAndTheWindowsCloseButtonAsksFirst()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        rig.Answers.Enqueue(2);
        Assert.False(rig.Window.KeyWordPressed(Escape));

        // the close button on a scene that has the screen is Alt-X: cancel goes on, QUIT ends
        using var again = Open();
        rig.Answers.Clear();
        Assert.NotNull(again);
        again!.Answers.Enqueue(0);
        Assert.True(again.Window.AskQuit());
        Assert.Equal(1, again.Waits);
        again.Answers.Enqueue(2);
        Assert.False(again.Window.AskQuit());
    }

    [Fact]
    public void SaveAndQuitEndsTheProgramOnlyAfterAConfirmedSave()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var window = rig.Window;
        var menu = window.SaveMenu!;
        // SAVE AND QUIT opens the save selector with the stopped word set; cancelling it goes on, and clears the word
        rig.Answers.Enqueue(1);
        Assert.True(window.KeyWordPressed(Escape));
        Assert.True(menu.Active);
        Assert.True(menu.Stopped);
        menu.Key(SdlKeyEscape);
        Assert.False(menu.Active);
        Assert.False(menu.Stopped);
        Assert.True(window.KeyWordPressed(AltX));

        // the same again, confirmed: slot 2 with a caption
        rig.Answers.Clear();
        rig.Answers.Enqueue(1);
        Assert.True(window.KeyWordPressed(Escape));
        var template = rig.Art.Window(SaveMenuWindow.Template)!;
        var slot = template.Controls.First(c => c.Id == 2060);
        menu.Click(slot.X + 2, 10 + slot.Y + 2, right: false);
        output.WriteLine($"slot at {slot.X},{slot.Y}; selected {menu.Menu!.SelectedSlot}; window {menu.Window!.X},{menu.Window.Y}");
        foreach (var c in "Camp")
        {
            window.KeyWordPressed(SaveMenuWindow.Word(c)!.Value);
        }
        var ended = !window.KeyWordPressed(SaveMenuWindow.Word(SdlKeyReturn)!.Value);
        output.WriteLine($"{menu.Status}; {string.Join(',', menu.Slots.Find())}; stopped {menu.Stopped}; ended {ended}");
        Assert.True(ended);
        Assert.Equal(["SAVE02.SAV"], menu.Slots.Find());
        output.WriteLine("save and quit: SAVE02.SAV written, the program ends");
    }

    // orig: sub_7CF7B shows [GameSaved] in the message window (sub_5FCAE) after the save: a modal wait the player dismisses
    [Fact]
    public void ASavedGameIsToldInTheMessageWindow()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var (window, menu) = (rig.Window, rig.Window.SaveMenu!);
        Assert.True(window.KeyWordPressed(F1));
        var slot = rig.Art.Window(SaveMenuWindow.Template)!.Controls.First(c => c.Id == 2060);
        menu.Click(slot.X + 2, 10 + slot.Y + 2, right: false);
        window.KeyWordPressed(SaveMenuWindow.Word('A')!.Value);
        Assert.Equal(0, rig.Waits);
        window.KeyWordPressed(SaveMenuWindow.Word(SdlKeyReturn)!.Value);
        Assert.Equal(["SAVE02.SAV"], menu.Slots.Find());
        Assert.Equal(1, rig.Waits);
    }

    [Fact]
    public void F1AndF2AreTheOriginalsSaveAndLoadAndF5AndF9AreNotTheProgramsOwn()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var (window, menu) = (rig.Window, rig.Window.SaveMenu!);
        Assert.True(window.KeyWordPressed(F1));
        Assert.True(menu.Active);
        Assert.False(menu.Stopped);
        menu.Key(SdlKeyEscape);
        Assert.True(window.KeyWordPressed(F2));
        Assert.True(menu.Active);
        menu.Key(SdlKeyEscape);
        Assert.False(menu.Active);
        // F9 is nothing of the original's; F5 is its sound-effects switch
        Assert.True(window.KeyWordPressed(F9));
        Assert.False(menu.Active);
        Assert.True(window.KeyWordPressed(F5));
        Assert.False(menu.Active);
    }

    // the file menu's quit and a script's game-over request set DS:116A; `_main` tests it on every pass and goes back to the title (no game-over window)
    [Fact]
    public void AGameOverRequestStopsTheWorldWindowForTheTitle()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        Assert.True(rig.Window.Pump());
        Assert.False(rig.Window.QuitToTitle);
        rig.Game.World.Request(19, 0, 0, 0);   // RequestCode.GameOver
        Assert.True(rig.Window.QuitToTitle);
        Assert.False(rig.Window.Pump());
    }
}
