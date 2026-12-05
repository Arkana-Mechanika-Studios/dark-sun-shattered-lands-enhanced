using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Core.Scripting;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The front screens on the GUI session (StackTitle, StackGameOver, the automap's Paint) in a hidden SDL window over the player's game: each is compared with the picture the host's
/// own indexed-canvas drawing made before the screen moved onto the stack (the old drawing is rebuilt here from the game's GuiArt), apart from the software cursor the stack draws.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class StackFrontHostTests(ITestOutputHelper output)
{
    private const int Width = 320;
    private const int Height = 200;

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

    private sealed record Game(string Folder, GffArchive Resource, GuiArt Art);

    private Game? Locate()
    {
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")) || !File.Exists(Path.Combine(folder, "SEGOBJEX.GFF")))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game is not at hand");
            return null;
        }
        GffArchive Archive(string name) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, name)));
        var resource = Archive("RESOURCE.GFF");
        return new Game(folder, resource, GuiArt.Load(resource, Archive("GPLDATA.GFF"), Archive("SEGOBJEX.GFF"), resource));
    }

    private static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    // the pixels that differ, outside the stack's software cursor at the pointer's start position (the centre, 160 x 100; the corner for the screens that start the GUI later)
    // DSUN_CAPTURE_DIR set: the screens are also written as PNGs (build/runtime/<date>-<topic>/)
    private static void Capture(string name, uint[] argb)
    {
        if (Environment.GetEnvironmentVariable("DSUN_CAPTURE_DIR") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            PngWriter.WriteArgb(Path.Combine(dir, name), Width, Height, argb);
        }
    }

    private static int Differences(uint[] a, uint[] b)
    {
        var count = 0;
        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i] && !(i % Width < 16 && i / Width < 16) && !(i % Width is >= 160 and < 184 && i / Width is >= 100 and < 124))
            {
                count++;
            }
        }
        return count;
    }

    private static uint[] OldTitle(Game game, Palette palette, StackTitle title)
    {
        // the drawing of the old TitleWindow: the fill, the banner, the panel and each button's icon in its normal frame
        var canvas = new IndexedCanvas(Width, Height);
        canvas.Fill(0, 0, Width, Height, 0xFE);
        canvas.Draw(game.Art.Image("BMP ", 20028)!, 47, 25, mirrored: false);
        canvas.Draw(game.Art.Image("BMP ", 20029)!, 4, 45, mirrored: false);
        foreach (var button in title.Title.Controls!.All)
        {
            if (game.Art.Control("BUTN", button.Id) is { } def && def.IconId != 0 && (game.Art.Image("ICON", def.IconId, 0) ?? game.Art.Image("ICON", def.IconId)) is { } image)
            {
                canvas.Draw(image, button.Left, button.Top, mirrored: false);
            }
        }
        return canvas.ToArgb(palette);
    }

    [Fact]
    public void TheTitleOnTheSessionIsThePictureTheOldTitleWindowDrew_AndItsButtonsLeadWhereTheyDid()
    {
        if (Locate() is not { } game || !SDL_Init(InitVideo))
        {
            return;
        }
        try
        {
            PlayCommand.SetFolder(game.Folder);
            var palette = Palette.Read(game.Resource.ReadChunk(Palette.PaletteType, 1001)!);
            GameSession NewGame() => GameSession.NewGame(game.Folder, new NoText(), PlayCommand.MakeView, output.WriteLine);

            using (var session = new GuiSession(game.Folder, visible: false))
            {
                var title = new StackTitle(session, NewGame(), game.Art);
                title.Open();
                Assert.Equal(0, Differences(title.Capture(), OldTitle(game, palette, title)));

                // Create: the statistics screen of the host over the title, drawn on the page; Escape leaves it and the title opens again
                title.Choose("create");
                Assert.True(title.Screens.Active);
                Assert.True(title.Overlay);
                var canvas = new IndexedCanvas(Width, Height);
                canvas.Fill(0, 0, Width, Height, 0xFE);
                title.Screens.Draw(canvas);
                title.Capture();
                // the page is the screen's picture with the cursor drawn over it: taken off, the picture
                var withCursor = session.Stack.Screen.Pixels.ToArray();
                session.Stack.Cursor.Erase();
                Assert.Equal(canvas.Pixels, session.Stack.Screen.Pixels);
                Assert.NotEqual(canvas.Pixels, withCursor);
                session.Stack.Cursor.Draw();
                title.Key(SdlKeyEscape);
                Assert.False(title.Screens.Active);
                Assert.True(title.Title.IsOpen);
                Assert.Equal(0, Differences(title.Capture(), OldTitle(game, palette, title)));

                // Load: the load selector over the title; Escape (a cancel) opens the title again
                title.Choose("load");
                Assert.True(title.Menu.Active);
                title.Key(SdlKeyEscape);
                Assert.False(title.Menu.Active);
                Assert.True(title.Title.IsOpen);
                Assert.Equal(0, Differences(title.Capture(), OldTitle(game, palette, title)));

                // Exit ends the run
                title.Choose("exit");
                Assert.False(title.Title.Running);
            }

            using (var session = new GuiSession(game.Folder, visible: false))
            {
                // a click on the Start button, through the SDL driver records and the stack's poll, begins the new game
                var title = new StackTitle(session, NewGame(), game.Art);
                title.Open();
                var start = title.Title.Controls!.ControlAt(100, 70)!;
                Assert.Equal(TitleScreen.StartButton, start.Id);
                title.Click(100, 70);
                Assert.True(title.Started);
            }

            using (var session = new GuiSession(game.Folder, visible: false))
            {
                // S is the accelerator of Start (ACCL 8100)
                var title = new StackTitle(session, NewGame(), game.Art);
                title.Open();
                title.Key('s');
                Assert.True(title.Started);
            }
        }
        finally
        {
            SDL_Quit();
        }
    }

    [Fact]
    public void GameOverOnTheSessionIsTheOldWindowsPictureOverTheFrozenWorld_AndOnlyItsButtonEndsTheWait()
    {
        if (Locate() is not { } game || Save() is not { } save || !SDL_Init(InitVideo))
        {
            return;
        }
        try
        {
            PlayCommand.SetFolder(game.Folder);
            var session = GameSession.Open(game.Folder, save, new NoText(), PlayCommand.MakeView, _ => { });
            var palette = session.View.Palette;
            var world = new IndexedCanvas(Width, Height);
            session.View.Draw(world, session.World, session.World.Engine.View.X, session.World.Engine.View.Y);
            var backdrop = world.ToArgb(palette);

            // the old GameOverWindow: the picture over the frozen world
            var old = new IndexedCanvas(Width, Height);
            old.Draw(game.Art.Image("BMP ", 10004)!, 68, 24, mirrored: false);
            var argb = old.ToArgb(palette);
            var expected = (uint[])backdrop.Clone();
            for (var i = 0; i < expected.Length; i++)
            {
                if (old.Covered[i])
                {
                    expected[i] = argb[i];
                }
            }

            using var gui = new GuiSession(game.Folder, visible: false);
            var host = new StackGameOver(gui, palette, backdrop);
            Assert.Equal(0, StackGameOver.Index(backdrop, palette).Unmatched);
            IGameOverHost over = host;
            over.OpenWindow();
            over.Present();
            Assert.Equal(0, Differences(host.Capture(), expected));
            Capture("new-gameover.png", host.Capture());
            Capture("old-gameover.png", expected);

            // only a click on the window's button makes a message that ends the modal wait: a key and a click are polled through the stack
            gui.Input.Key(4, 0, true);
            gui.Input.Key(4, 0, false);
            gui.Input.Move(100, 100);
            gui.Input.Button(ButtonLeft, true, 100, 100);
            gui.Input.Button(ButtonLeft, false, 100, 100);
            var seen = new List<GuiMessage>();
            var answer = GuiModal.Run(new Recording(gui.Stack.MessageSource, seen), null, out var message);
            Assert.Equal(0, answer);
            Assert.Equal(GuiEvent.Control, message.Event);
            Assert.Equal(GameOver.Button, message.ControlId);
            output.WriteLine($"the modal wait polled {seen.Count} messages and ended on control {message.ControlId}");

            var rules = new GameOver(session.World) { Host = host };
            rules.Run();
            Assert.False(rules.IsOpen);
            Assert.Equal(GameOver.Button, rules.LastMessage.ControlId);
        }
        finally
        {
            SDL_Quit();
        }
    }

    private sealed class Recording(IGuiMessageSource inner, List<GuiMessage> seen) : IGuiMessageSource
    {
        public GuiMessage Next()
        {
            var message = inner.Next();
            seen.Add(message);
            return message;
        }
    }

    [Fact]
    public void TheAutomapPaintsTheMapOnTheSessionsPage()
    {
        if (Locate() is not { } game || Save() is not { } save || !SDL_Init(InitVideo))
        {
            return;
        }
        try
        {
            PlayCommand.SetFolder(game.Folder);
            var session = GameSession.Open(game.Folder, save, new NoText(), PlayCommand.MakeView, _ => { });
            var window = new AutomapWindow(game.Art, session);
            window.Open();
            Assert.True(window.Active);
            using var gui = new GuiSession(game.Folder, visible: false);
            window.Paint(gui.Stack);
            // the frame (27, 10) and the region's map (67, 30) cover the middle of the screen, and the party's dot is the white pixel on the map
            Assert.True(gui.Stack.Screen.Covered[100 * Width + 100]);
            var (px, py) = session.World.Actors.CachedPosition(0);
            Assert.Equal(0x0F, gui.Stack.Screen.Pixels[(py / 11 + 0x1E) * Width + px / 11 + 0x43]);
            Capture("new-automap.png", gui.Stack.RenderArgb());
        }
        finally
        {
            SDL_Quit();
        }
    }
}
