using DarkSun.Content;
using DarkSun.Core.Frontend;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using DarkSun.Presentation.Gui.Interface;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The in-game interface over the real world of the saved arena, drawn through the hidden SDL path (the GUI session's page, palette and presenter): the frame, the name plate, the effect and
/// spell screens, the object action menu and the damage number, each written as a picture under build/runtime/2026-10-24-wave-e for review. The pictures are not committed; the checks
/// are that each screen put its pixels on the page.
/// </summary>
// orig: the screens of sub_6B757 (command bar), sub_866C7 (effects), sub_8F535 (spells), sub_68C10 (action menu), sub_2962B (name plate) and sub_8A13E (damage number), as the player sees them
[Collection(SdlCollection.Name)]
public sealed class InterfaceScreensTests(ITestOutputHelper output)
{
    private const int KeyE = 0x1265;
    private const int KeyC = 0x2E63;

    private static string? Folder()
    {
        if (OriginalFrame.RuntimeFolder() is not { } runtime)
        {
            return null;
        }
        var folder = Path.Combine(runtime, "2026-10-24-wave-e");
        Directory.CreateDirectory(folder);
        return folder;
    }

    // the arena after the native load, the interface over it and the pointer where the original frames have it
    private static (GameSession Game, GuiSession Gui, GuiInterface Ui)? Open(ITestOutputHelper output, bool visible = false, IGuiMessageSource? modal = null, Action<int>? wait = null)
    {
        if (OriginalFrameReplayTests.OpenArena(output) is not var (game, gui, objects))
        {
            return null;
        }
        var screens = gui.CharacterScreens(game, GameDirectory.Locate()!, objects);
        var ui = new GuiInterface(gui.Stack, game.World, GuiArt.Load(OriginalFrameReplayTests.Archive("RESOURCE.GFF"), OriginalFrameReplayTests.Archive("GPLDATA.GFF")), screens,
            new GuiInterfaceHost(game.Update.Stepping, (viewX, viewY, screenX, screenY) => game.View.ObjectAt(game.World, viewX, viewY, screenX, screenY) ?? -1, modal, Wait: wait));
        return (game, gui, ui);
    }

    private void Write(GuiSession gui, string name)
    {
        gui.Present();
        if (Folder() is { } folder)
        {
            PngWriter.WriteArgb(Path.Combine(folder, name), 320, 200, gui.Capture());
            output.WriteLine("wrote " + Path.Combine(folder, name));
        }
    }

    // the pixels of the page that differ between two copies, within a rectangle
    private static int Differing(byte[] a, byte[] b, int left, int top, int right, int bottom)
    {
        var count = 0;
        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                if (a[y * 320 + x] != b[y * 320 + x])
                {
                    count++;
                }
            }
        }
        return count;
    }

    [Fact]
    public void TheFrameAndTheNamePlateAreDrawnOverTheWorld()
    {
        if (Open(output) is not var (game, gui, ui))
        {
            return;
        }
        try
        {
            using (gui)
            {
                OriginalFrameReplayTests.DrawWorldPage(game, gui, ui);
                var plain = (byte[])gui.Stack.Screen.Pixels.Clone();
                Write(gui, "interface-frame.png");
                ui.PartyMode = 2;
                OriginalFrameReplayTests.DrawWorldPage(game, gui, ui);
                var withPlate = (byte[])gui.Stack.Screen.Pixels.Clone();
                Write(gui, "interface-plate.png");
                var plate = Differing(plain, withPlate, 215, 4, 315, 38);
                output.WriteLine($"{plate} pixels of the plate");
                Assert.True(plate > 0);
                Assert.Equal(0, Differing(plain, withPlate, 0, 40, 319, 199));
            }
        }
        finally
        {
            SDL_Quit();
        }
    }

    [Fact]
    public void TheEffectAndSpellScreensOpenOverTheWorldThroughTheirKeys()
    {
        if (Open(output) is not var (game, gui, ui))
        {
            return;
        }
        try
        {
            using (gui)
            {
                OriginalFrameReplayTests.DrawWorldPage(game, gui, ui);
                var world = (byte[])gui.Stack.Screen.Pixels.Clone();
                Assert.True(ui.Handle(GuiMessage.KeyPressed(KeyE)));
                var effects = (byte[])gui.Stack.Screen.Pixels.Clone();
                Write(gui, "interface-effects.png");
                Assert.NotNull(ui.EffectWindow);
                Assert.True(Differing(world, effects, 0, 0, 319, 199) > 10000, "the effect screen covers most of the page");

                gui.Stack.Manager.CloseWindow(ui.EffectWindow!);
                game.World.ResumeScene();
                OriginalFrameReplayTests.DrawWorldPage(game, gui, ui);
                Assert.True(ui.Handle(GuiMessage.KeyPressed(KeyC)));
                var spells = (byte[])gui.Stack.Screen.Pixels.Clone();
                Write(gui, "interface-spells.png");
                Assert.NotNull(ui.SpellWindow);
                Assert.True(Differing(world, spells, 0, 0, 319, 199) > 10000, "the spell screen covers most of the page");
            }
        }
        finally
        {
            SDL_Quit();
        }
    }

    [Fact]
    public void TheActionMenuOpensOverTheCreatureUnderTheClick()
    {
        if (Open(output) is not var (game, gui, ui))
        {
            return;
        }
        try
        {
            using (gui)
            {
                OriginalFrameReplayTests.DrawWorldPage(game, gui, ui);
                var world = (byte[])gui.Stack.Screen.Pixels.Clone();
                ui.OpenActionMenu(0, 120, 60);
                Write(gui, "interface-action-menu.png");
                Assert.NotNull(ui.ActionWindow);
                Assert.True(Differing(world, gui.Stack.Screen.Pixels, 100, 40, 260, 160) > 500);
            }
        }
        finally
        {
            SDL_Quit();
        }
    }

    [Fact]
    public void TheDamageNumberIsShownOverTheCreatureWhileTheHostWaits()
    {
        uint[]? shown = null;
        GuiSession? session = null;
        if (Open(output, wait: _ =>
        {
            session!.Present();
            shown = session.Capture();
        }) is not var (game, gui, ui))
        {
            return;
        }
        session = gui;
        try
        {
            using (gui)
            {
                game.World.Engine.View.CenterOn(0, 0);
                OriginalFrameReplayTests.DrawWorldPage(game, gui, ui);
                gui.Stack.Cursor.Erase();
                var world = (byte[])gui.Stack.Screen.Pixels.Clone();
                gui.Stack.Cursor.Draw();
                ui.DamageShown(14, 0, 0x41);
                Assert.NotNull(shown);
                if (Folder() is { } folder)
                {
                    PngWriter.WriteArgb(Path.Combine(folder, "interface-damage-number.png"), 320, 200, shown!);
                }
                // the number was taken away again: the page is the world's, but for the cursor the release drew
                gui.Stack.Cursor.Erase();
                Assert.Equal(0, Differing(world, gui.Stack.Screen.Pixels, 0, 0, 319, 199));
            }
        }
        finally
        {
            SDL_Quit();
        }
    }

    [Fact]
    public void TheWorldWindowCarriesTheInterfaceItBuildsAtAttach()
    {
        var folder = GameDirectory.Locate();
        string? save = null;
        save = TestInputs.Save("SAVE01.SAV");
        if (folder is null || save is null || !SDL_Init(InitVideo))
        {
            return;
        }
        try
        {
            PlayCommand.SetFolder(folder);
            var resource = DarkSun.Content.Gff.GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "RESOURCE.GFF")));
            var shared = DarkSun.Content.Gff.GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF")));
            var art = GuiArt.Load(resource, shared, DarkSun.Content.Gff.GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "SEGOBJEX.GFF"))), resource);
            using var gui = new GuiSession(folder, visible: false);
            using var window = new WorldWindow(TextWindowArt.Load(resource, shared), visible: false, gui);
            var game = GameSession.Open(folder, save, window.Text, PlayCommand.MakeView, _ => { });
            window.Attach(game, art);

            Assert.IsType<GuiWorldInterface>(window.Interface);
            Assert.True(window.SceneOwns(160, 100));
            Assert.False(window.SceneOwns(20, 15));
            Assert.True(window.Interface!.Handle(GuiMessage.KeyPressed(0x0F09)));
            Assert.True(game.World.CommandBar.IsOpen);
        }
        finally
        {
            SDL_Quit();
        }
    }

    /// <summary>
    /// One run through a real, visible SDL window (set DSUN_REALWINDOW=1): the world, the interface and the command bar are drawn on the session's page, presented, and the window stays
    /// up for a moment. Without the variable the test does nothing.
    /// </summary>
    [Fact]
    public void TheInterfaceShowsInARealWindow()
    {
        if (Environment.GetEnvironmentVariable("DSUN_REALWINDOW") != "1")
        {
            return;
        }
        if (OriginalFrameReplayTests.OpenArena(output) is not var (game, hidden, objects))
        {
            return;
        }
        hidden.Dispose();
        using var gui = new GuiSession(GameDirectory.Locate()!, visible: true);
        var screens = gui.CharacterScreens(game, GameDirectory.Locate()!, objects);
        var ui = new GuiInterface(gui.Stack, game.World, GuiArt.Load(OriginalFrameReplayTests.Archive("RESOURCE.GFF"), OriginalFrameReplayTests.Archive("GPLDATA.GFF")), screens,
            new GuiInterfaceHost(game.Update.Stepping, (viewX, viewY, screenX, screenY) => game.View.ObjectAt(game.World, viewX, viewY, screenX, screenY) ?? -1));
        try
        {
            OriginalFrameReplayTests.DrawWorldPage(game, gui, ui);
            ui.OpenCommandBar();
            gui.Present();
            var until = Environment.TickCount64 + 4000;
            while (Environment.TickCount64 < until)
            {
                gui.Pump();
                Thread.Sleep(16);
            }
            Write(gui, "interface-real-window.png");
            Assert.True(gui.Visible);
        }
        finally
        {
            SDL_Quit();
        }
    }
}
