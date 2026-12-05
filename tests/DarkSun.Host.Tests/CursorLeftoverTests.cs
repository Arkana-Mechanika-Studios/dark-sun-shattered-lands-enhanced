using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Core.Scripting;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>the cursor work: no pixel of the software cursor is left in the page when it moves or changes its shape.</summary>
[Collection(SdlCollection.Name)]
public sealed class CursorLeftoverTests(ITestOutputHelper output)
{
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

    private static GuiArt Art(string folder)
    {
        GffArchive Archive(string name) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, name)));
        var resource = Archive("RESOURCE.GFF");
        return GuiArt.Load(resource, Archive("GPLDATA.GFF"), Archive("SEGOBJEX.GFF"), resource);
    }

    private static byte[] CleanPage(GuiStack stack)
    {
        // the page as the picture holds it: the cursor taken off (its saved pixels put back), then drawn again
        stack.Cursor.Erase();
        var page = stack.Screen.Pixels.ToArray();
        stack.Cursor.Draw();
        return page;
    }

    private static int Differences(byte[] a, byte[] b) => a.Where((value, index) => value != b[index]).Count();

    private static int Rectangle(byte[] page, int left, int top, int width, int height, Func<byte, bool> test)
    {
        var count = 0;
        for (var y = top; y < top + height; y++)
        {
            for (var x = left; x < left + width; x++)
            {
                count += test(page[y * GuiStack.ScreenWidth + x]) ? 1 : 0;
            }
        }
        return count;
    }

    /// <summary>
    /// The title's page without the cursor is the same whatever the cursor did: the picture of the title opened, then the pointer moved over it, a shape change, and the load selector
    /// opened and cancelled. At the corner (0, 0), where the cursor began (the wait cursor, the hourglass), the page is the title's fill and nothing else.
    /// </summary>
    [Fact]
    public void TheTitlePageHoldsNoCursorPixelsWhateverTheCursorDid()
    {
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "SEGOBJEX.GFF")) || !SDL_Init(InitVideo))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game is not at hand");
            return;
        }
        try
        {
            PlayCommand.SetFolder(folder);
            using var session = new GuiSession(folder, visible: false);
            var title = new StackTitle(session, GameSession.NewGame(folder, new NoText(), PlayCommand.MakeView, output.WriteLine), Art(folder));
            title.Open();
            var stack = session.Stack;
            var picture = CleanPage(stack);
            // the corner is the fill: no hourglass, no arrow
            Assert.Equal(24 * 24, Rectangle(picture, 0, 0, 24, 24, value => value == 0xFE));

            // with the cursor on, the page differs from the picture only where the arrow is (and the arrow is at the pointer, not at the corner)
            var shown = stack.Screen.Pixels.ToArray();
            Assert.InRange(Differences(shown, picture), 1, 400);
            Assert.Equal(0, Rectangle(shown, 0, 0, 24, 24, value => value != 0xFE));
            Assert.True(Rectangle(shown, 160, 100, 24, 24, value => value != 0xFE) > 0);

            foreach (var (x, y) in new[] { (5, 5), (200, 150), (0, 0), (319, 199), (40, 30), (160, 100) })
            {
                session.Input.Move(x, y);
                title.Run(3);
                Assert.Equal(session.Input.Pointer, ((int)stack.Cursor.MouseX, (int)stack.Cursor.MouseY));
                Assert.Equal(0, Differences(CleanPage(stack), picture));
            }

            // a change of shape (the wait cursor and back) leaves nothing behind
            stack.CursorImages.Select(0x177A, 1);
            stack.CursorImages.Select(0x1771, 1);
            Assert.Equal(0, Differences(CleanPage(stack), picture));

            // the load selector opened over the title and cancelled: the title's picture again
            title.Choose("load");
            title.Key(SdlKeyEscape);
            Assert.True(title.Title.IsOpen);
            var again = CleanPage(stack);
            Assert.Equal(24 * 24, Rectangle(again, 0, 0, 24, 24, value => value == 0xFE));
            foreach (var (x, y) in new[] { (60, 60), (300, 20) })
            {
                session.Input.Move(x, y);
                title.Run(3);
                Assert.Equal(0, Differences(CleanPage(stack), again));
            }
        }
        finally
        {
            SDL_Quit();
        }
    }

    /// <summary>
    /// Create on the title: the statistics screen (the roster of the four slots) and the creation screen of a slot are shown with the software cursor on them, at the pointer, as the title is.
    /// The page the window shows (Capture) differs from the page without the cursor only where the arrow is. (Play-test of 0.9.0: the cursor was gone on both screens, creation looked unresponsive.)
    /// </summary>
    // orig: the statistics window and the creation window WIND 3011 are windows of the one GUI; its display exchange sub_3F3B7 (erase, flip, draw) shows the cursor over them
    [Fact]
    public void TheCreateScreensOfTheTitleShowTheCursor()
    {
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "SEGOBJEX.GFF")) || !SDL_Init(InitVideo))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game is not at hand");
            return;
        }
        try
        {
            PlayCommand.SetFolder(folder);
            using var session = new GuiSession(folder, visible: false);
            var title = new StackTitle(session, GameSession.NewGame(folder, new NoText(), PlayCommand.MakeView, output.WriteLine), Art(folder));
            title.Open();
            var stack = session.Stack;

            void AssertCursorShown(string screen, int x, int y)
            {
                title.Screens.Move(x, y);
                title.Capture();
                var shown = stack.Screen.Pixels.ToArray();
                var clean = CleanPage(stack);
                var differences = Differences(shown, clean);
                output.WriteLine($"{screen} at ({x}, {y}): cursor {stack.CursorImages.Resource:X}, press state {stack.Pointer.PressState}, draw lock {stack.Cursor.DrawLocked}, {differences} pixels of the cursor shown");
                Assert.Equal((short)x, stack.Cursor.X);
                Assert.Equal((short)y, stack.Cursor.Y);
                Assert.InRange(differences, 1, 400);
            }

            title.Choose("create");
            Assert.True(title.Screens.Active);
            AssertCursorShown("statistics", 200, 150);
            AssertCursorShown("statistics", 60, 40);

            title.Screens.BeginCreation(0, false);
            Assert.True(title.Screens.CreationActive);
            AssertCursorShown("creation", 200, 150);
            AssertCursorShown("creation", 60, 40);
        }
        finally
        {
            SDL_Quit();
        }
    }

    /// <summary>
    /// Create on the title, then a slot's creation left with Escape: the statistics screen comes back on the title's fill, as it first opened. (Play-test of 0.9.1: the creation screen
    /// stayed around the statistics screen's frame.)
    /// </summary>
    [Fact]
    public void TheStatisticsScreenAfterCreationStandsOnTheTitlesFill()
    {
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "SEGOBJEX.GFF")) || !SDL_Init(InitVideo))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game is not at hand");
            return;
        }
        try
        {
            PlayCommand.SetFolder(folder);
            using var session = new GuiSession(folder, visible: false);
            var title = new StackTitle(session, GameSession.NewGame(folder, new NoText(), PlayCommand.MakeView, output.WriteLine), Art(folder));
            title.Open();
            var stack = session.Stack;
            title.Choose("create");
            title.Screens.Move(5, 5);
            title.Capture();
            var first = CleanPage(stack);
            var fill = first.Where((value, index) => index % GuiStack.ScreenWidth < 20 && value == 0xFE).Count();
            Assert.True(fill > 2000, $"{fill} pixels of the fill around the frame");

            title.Screens.BeginCreation(0, false);
            title.Capture();
            for (var press = 0; press < 10 && title.Screens.CreationActive; press++)
            {
                title.Screens.Key(SdlKeyEscape);
                title.Capture();
            }
            Assert.False(title.Screens.CreationActive);
            Assert.True(title.Screens.Active);
            title.Screens.Move(5, 5);
            title.Capture();
            var again = CleanPage(stack);
            // the strips beside the frame (the header label's text is drawn in other colours after creation)
            bool Beside(int index) => index % GuiStack.ScreenWidth is < 20 or >= GuiStack.ScreenWidth - 20;
            var left = first.Where((value, index) => Beside(index) && value == 0xFE && again[index] != 0xFE).Count();
            output.WriteLine($"{left} pixels of the fill covered after creation");
            Assert.Equal(0, left);
        }
        finally
        {
            SDL_Quit();
        }
    }

    /// <summary>
    /// A story scene played over a page with the cursor on it (the world's scene click, the opening before the title): the page it held comes back as it was, and the cursor taken off it again
    /// shows the page's picture and none of what the scene drew. The scene's own frames (the stills, the player's pages) were drawn over the cursor's pixels.
    /// </summary>
    [Fact]
    public void AStorySceneLeavesTheHeldPageAndItsCursorAsTheyWere()
    {
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "CINE.GFF")) || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")) || !SDL_Init(InitVideo))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game (CINE.GFF) is not at hand");
            return;
        }
        try
        {
            var dac = new VgaDac();
            var stack = GuiStack.Create(GuiGameResources.Open(folder), new GuiStackOptions(Dac: dac));
            var scenes = SdlStoryScenesHost.Create(stack, dac, new PaletteCycles(), new ManualMovieShell(), folder, null, null, enabled: true);
            // a page the world would have: bands of colour, the cursor over them at the pointer
            stack.Cursor.Erase();
            for (var y = 0; y < GuiStack.ScreenHeight; y += 8)
            {
                stack.Drawing.FillRect(0, 0, y, GuiStack.ScreenWidth - 1, y + 7, (byte)(1 + y / 8));
            }
            stack.Run(GuiRun.StartOnly, () => (100, 80));
            var world = CleanPage(stack);

            scenes.HoldScene();
            Assert.True(scenes.OpenSceneFile());
            scenes.PlayScene(1);
            scenes.CloseSceneFile();
            scenes.EndPlayer();
            scenes.ResumeScene();
            Assert.Equal(0, Differences(CleanPage(stack), world));
            // and the cursor moves over it as before
            foreach (var (x, y) in new[] { (0, 0), (250, 150) })
            {
                stack.Cursor.Erase();
                (stack.Cursor.X, stack.Cursor.Y) = ((short)x, (short)y);
                stack.Cursor.Draw();
                Assert.Equal(0, Differences(CleanPage(stack), world));
            }
        }
        finally
        {
            SDL_Quit();
        }
    }

    /// <summary>
    /// The world screen: a frame drawn, then the pointer moved over the scene, the interface and the corners (the cursor's shape changes with what is under it): the page without the cursor is the
    /// frame, and no hover leaves a pixel of an earlier cursor behind.
    /// </summary>
    [Fact]
    public void TheWorldPageHoldsNoCursorPixelsWhereverThePointerWent()
    {
        var folder = GameDirectory.Locate();
        var save = TestInputs.Save("SAVE01.SAV");
        if (folder is null || save is null || !SDL_Init(InitVideo))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game or a saved game is not at hand");
            return;
        }
        try
        {
            PlayCommand.SetFolder(folder);
            var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "RESOURCE.GFF")));
            var shared = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF")));
            var art = GuiArt.Load(resource, shared, GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "SEGOBJEX.GFF"))), resource);
            using var gui = new GuiSession(folder, visible: false);
            using var window = new WorldWindow(TextWindowArt.Load(resource, shared), visible: false, gui);
            var game = GameSession.Open(folder, save, window.Text, PlayCommand.MakeView, _ => { });
            window.Attach(game, art);
            window.Ticks(window.FrameTicks * 2);
            window.IdleStep();
            var stack = gui.Stack;
            var frame = CleanPage(stack);
            var worst = 0;
            foreach (var (x, y) in new[] { (160, 100), (0, 0), (100, 60), (319, 199), (250, 20), (20, 150), (160, 100), (160, 120), (200, 100), (300, 100), (5, 5) })
            {
                window.PointerMove(x, y);
                window.IdleStep();
                var differences = Differences(CleanPage(stack), frame);
                output.WriteLine($"({x}, {y}): cursor {stack.CursorImages.Resource:X}, {differences} pixels differ from the frame");
                worst = Math.Max(worst, differences);
            }
            Assert.Equal(0, worst);
        }
        finally
        {
            SDL_Quit();
        }
    }
}
