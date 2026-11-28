using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Inventory;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui.Inventory;
using DarkSun.Host.Sdl;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>The GUI session of the SDL host (GuiSession) over the player's RESOURCE.GFF, in a hidden window; without the game folder there is nothing to check.</summary>
[Collection(SdlCollection.Name)]
public sealed class GuiSessionTests
{
    [Fact]
    public void ASessionPresentsTheStacksPageThroughTheSharedPaletteAndFeedsItsQueue()
    {
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")))
        {
            return;
        }
        if (!SDL_Init(InitVideo))
        {
            return;
        }
        try
        {
            using var session = new GuiSession(folder, visible: false);
            // the stack's palette registers are the session's DAC: the resource palette is in it
            Assert.Equal(session.Stack.Dac, session.Dac);
            Assert.Equal(session.Stack.Resources.Chunk("PAL ", 1000)!.Take(3), new[] { session.Dac.Read(0).Red, session.Dac.Read(0).Green, session.Dac.Read(0).Blue });

            session.Stack.SetInputMode(0);
            var window = session.Stack.OpenWindow(3000, 0, 0);
            Assert.NotNull(window);
            session.Stack.Display.Present();
            session.Present();
            Assert.Contains(session.Capture(), pixel => pixel != 0xFF000000u);

            // the SDL records reach the stack's input queue (a mouse move is one fourteen-byte record)
            var before = session.Stack.Input.Free;
            Assert.True(session.Input.Move(10, 20));
            Assert.False(session.Stack.Input.IsEmpty);
            Assert.Equal(before - SdlInput.MouseRecordSize, session.Stack.Input.Free);
        }
        finally
        {
            SDL_Quit();
        }
    }

    [Fact]
    public void APaletteIsWrittenToTheRegistersOnceAndShownThroughThemOnThePage()
    {
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")) || !SDL_Init(InitVideo))
        {
            return;
        }
        try
        {
            using var session = new GuiSession(folder, visible: false);
            var bytes = new byte[DarkSun.Content.Graphics.Palette.Size];
            bytes[3 * 7] = 63;
            bytes[3 * 7 + 1] = 32;
            var palette = DarkSun.Content.Graphics.Palette.Read(bytes);
            session.UsePalette(palette);
            var version = session.Dac.Version;
            session.UsePalette(palette);
            Assert.Equal(version, session.Dac.Version);                                   // already shown: not written again
            var page = session.Stack.Screen;
            Array.Clear(page.Pixels);
            page.Pixels[5] = 7;
            session.Present();
            Assert.Equal(0xFF000000u | (uint)DarkSun.Presentation.IndexedCanvas.Expand(63) << 16 | (uint)DarkSun.Presentation.IndexedCanvas.Expand(32) << 8, session.Capture()[5]);
            Assert.Equal(0xFF000000u, session.Capture()[6]);
            session.Dac.Write(7, 1, 2, 3);                                                // something else wrote the registers: the palette is written again
            session.UsePalette(palette);
            Assert.Equal((63, 32, 0), (session.Dac.Read(7).Red, session.Dac.Read(7).Green, session.Dac.Read(7).Blue));
        }
        finally
        {
            SDL_Quit();
        }
    }

    private sealed class NoText : IScriptText
    {
        public void Print(ReadOnlySpan<byte> text, int mode) { }
        public void PrintValue(int value, int mode) { }
        public void NewLine() { }
        public void Continue() { }
        public int YesNo() => 0;
        public void ShowPicture(int picture) { }
        public void ClearPicture() { }
        public void MenuLine(int line, ReadOnlySpan<byte> text) { }
        public int MenuChoice() => 1;
    }

    private static string? Find(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine([dir.FullName, .. parts]);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }

    // the saved party of SAVE01.SAV loaded as the host loads a game, the session's openers over it, and the objects the stack's kit reads items' bitmaps from
    private static (GameSession Game, GuiCharacterScreens Screens) Open(GuiSession session, string folder, string save)
    {
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "RESOURCE.GFF")));
        var objects = new List<GffArchive>();
        var game = GameSession.Open(folder, save, new NoText(), (region, shared, shared2) =>
        {
            objects.Clear();
            objects.AddRange([shared2, region]);
            return new RendererWorldView(new WorldRenderer(region, shared, shared2, resource));
        }, _ => { });
        return (game, session.CharacterScreens(game, folder, objects));
    }

    [Fact]
    public void TheInventoryOpensOnTheSessionAndThePresentedPageIsTheStacks()
    {
        var folder = GameDirectory.Locate();
        var save = TestInputs.Save("SAVE01.SAV");
        if (folder is null || save is null || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")) || !File.Exists(Path.Combine(folder, "DSUN.EXE")) || !SDL_Init(InitVideo))
        {
            return;
        }
        try
        {
            using var session = new GuiSession(folder, visible: false);
            var (game, screens) = Open(session, folder, save);
            screens.OpenInventory(0);
            session.Present();
            // the pixels the SDL screen presented are the stack's page through the shared palette registers (a pixel nothing drew has no colour in the stack's own render and shows its register on the screen)
            var (page, shown) = (session.Stack.RenderArgb(), session.Capture());
            for (var at = 0; at < page.Length; at++)
            {
                if (session.Stack.Screen.Covered[at])
                {
                    Assert.Equal(page[at], shown[at]);
                }
            }
            if (Find("CONTRIBUTING.md") is { } root)
            {
                var runtime = Path.Combine(Path.GetDirectoryName(root)!, "build", "runtime", "2026-10-24-invpres");
                Directory.CreateDirectory(runtime);
                PngWriter.WriteArgb(Path.Combine(runtime, "inventory-sdl.png"), 320, 200, session.Capture());
                screens.OpenStatistics(0);
                session.Present();
                PngWriter.WriteArgb(Path.Combine(runtime, "statistics-sdl.png"), 320, 200, session.Capture());
            }
            Assert.Equal(CharacterScreen.Statistics, game.World.Screens.Open);
            Assert.Contains(session.Capture(), pixel => pixel != 0xFF000000u);
        }
        finally
        {
            SDL_Quit();
        }
    }

    /// <summary>A developer's look: DSUN_SHOW=1 opens the inventory in a visible SDL window for a few seconds and then the statistics screen (nothing runs otherwise).</summary>
    [Fact]
    public void TheInventoryInAVisibleWindowForADeveloper()
    {
        var folder = GameDirectory.Locate();
        var save = TestInputs.Save("SAVE01.SAV");
        if (Environment.GetEnvironmentVariable("DSUN_SHOW") != "1" || folder is null || save is null || !SDL_Init(InitVideo))
        {
            return;
        }
        try
        {
            using var session = new GuiSession(folder, visible: true);
            var (_, screens) = Open(session, folder, save);
            foreach (var open in new Action[] { () => screens.OpenInventory(0), () => screens.OpenStatistics(0) })
            {
                open();
                for (var frame = 0; frame < 150 && session.Pump(); frame++)
                {
                    session.Step();
                    SDL_Delay(16);
                }
                Assert.Contains(session.Capture(), pixel => pixel != 0xFF000000u);
            }
        }
        finally
        {
            SDL_Quit();
        }
    }
}
