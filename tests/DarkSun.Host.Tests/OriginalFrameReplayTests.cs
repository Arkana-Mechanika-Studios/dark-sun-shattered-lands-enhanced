using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Frontend;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using DarkSun.Presentation.Gui.Interface;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// Replays the recording track's two original indexed frames (the arena world after the numbered-save load, and the command bar opened over it) through the C# game path
/// and measures how far the C# page is from them: differing pixels, the connected regions, the palette. The original frames are private (build/runtime) and never
/// committed; without them the tests print NOT REPLAYABLE. The ratchets fail if a count grows; lower them when the C# gets closer.
/// </summary>
// orig: the frames are the VGA page read back after the native numbered-save load and scene opening (world-after-load) and after the native service 0x61AF7 returned (hud)
[Collection(SdlCollection.Name)]
public sealed class OriginalFrameReplayTests(ITestOutputHelper output)
{
    /// <summary>The differing pixels of the C# world page against world-after-load; may only go down.</summary>
    internal const int WorldAfterLoadRatchet = 0;

    /// <summary>
    /// The palette entries that differ from the original's, in both frames: none. The colour-cycle entries 12..15 are the original's after one cycle step (the capture was taken after
    /// one pump of sub_333FC): the region setup starts the region's cycles from its RDAT, and <see cref="DrawWorldPage"/> pumps the cycle once.
    /// </summary>
    internal const int WorldAfterLoadPaletteRatchet = 0;

    /// <summary>The differing pixels of the command bar page against hud; may only go down.</summary>
    internal const int HudRatchet = 0;

    internal const int HudPaletteRatchet = 0;

    /// <summary>Where the original frames show the pointer (the arrow's top-left corner, found in the frames).</summary>
    internal const int PointerX = 252, PointerY = 46;

    /// <summary>The followers' button of the command bar (control 0x2849 at (44, 78) of the window at (55, 42), 28 by 16 pixels), on the screen.</summary>
    private const int FollowersLeft = 99, FollowersTop = 120, FollowersRight = 126, FollowersBottom = 135;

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

    private static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    internal static GffArchive Archive(string name) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(GameDirectory.Locate()!, name)));

    /// <summary>The game as the native load leaves it: SAVE01 opened, its scene opened, a GUI session over the game's RESOURCE.GFF.</summary>
    internal static (GameSession Game, GuiSession Gui, List<GffArchive> Objects)? OpenArena(ITestOutputHelper output)
    {
        var folder = GameDirectory.Locate();
        var save = Save();
        if (folder is null || save is null || !File.Exists(Path.Combine(folder, "DSUN.EXE")) || !SDL_Init(InitVideo))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game, SAVE01.SAV or SDL is not at hand");
            return null;
        }
        var resource = Archive("RESOURCE.GFF");
        // the object archives the stack's inventory kit reads items' bitmaps from (SEGOBJEX.GFF, then the region's)
        var objects = new List<GffArchive>();
        var game = GameSession.Open(folder, save, new NoText(), (region, shared, shared2) =>
        {
            objects.Clear();
            objects.AddRange([shared2, region]);
            return new RendererWorldView(new WorldRenderer(region, shared, shared2, resource));
        }, _ => { });
        return (game, new GuiSession(folder, visible: false), objects);
    }

    internal static byte[] DacBytes(GuiSession gui)
    {
        var bytes = new byte[768];
        for (var i = 0; i < 256; i++)
        {
            var (r, g, b) = gui.Dac.Read(i);
            (bytes[i * 3], bytes[i * 3 + 1], bytes[i * 3 + 2]) = (IndexedCanvas.Expand(r), IndexedCanvas.Expand(g), IndexedCanvas.Expand(b));
        }
        return bytes;
    }

    /// <summary>The palette entries whose colour differs from the original's.</summary>
    internal static List<int> DifferingEntries(OriginalFrame original, GuiSession gui)
    {
        var mine = DacBytes(gui);
        return [.. Enumerable.Range(0, 256).Where(i => !original.Palette.AsSpan(i * 3, 3).SequenceEqual(mine.AsSpan(i * 3, 3)))];
    }

    /// <summary>The world page as the original's idle loop leaves it: the world, then the interface (<see cref="GuiInterface.Draw"/>: frame 0 of the frame picture, sub_2956E) and, last, the pointer.</summary>
    // orig: sub_2DBD2 draws the world onto the page, sub_2956E(surface, 0, ..) the frame picture at (10, 10), and the display exchange draws the software cursor
    // DIVERGENCE: the game's WorldWindow does not draw the cursor yet (worldinput's work); this is what it must put on the page. The pointer is where the original frame has it
    internal static void DrawWorldPage(GameSession game, GuiSession gui, GuiInterface ui)
    {
        var view = game.World.Engine.View;
        var page = gui.Stack.Screen;
        var cursor = gui.Stack.Cursor;
        cursor.Erase();
        Array.Clear(page.Pixels);
        Array.Clear(page.Covered);
        game.View.Draw(page, game.World, view.X, view.Y);
        gui.UsePalette(game.View.Palette);
        // orig: the frames were captured after the first pump of the colour-cycle tick (sub_333FC): the timer routine makes it due on the 8th tick and the main loop runs it
        // (the scene's slot 2 steps on every pump, the others on every second one)
        game.CycleDisplay = gui.StepCycles;
        while (!game.Update.PaletteDue)
        {
            game.Update.Tick();
        }
        game.PumpColourCycles();
        ui.Draw(gui.Stack);
        (cursor.X, cursor.Y, cursor.MouseX, cursor.MouseY) = (PointerX, PointerY, PointerX, PointerY);
        cursor.Draw();
    }

    // the page of the session against the original frame: the report, the images under build/runtime, and the counts
    private (int Pixels, List<int> Palette) Measure(string name, OriginalFrame original, GuiSession gui)
    {
        var page = gui.Stack.Screen;
        var diff = new FrameDiff(original.Indices, page.Pixels);
        var entries = DifferingEntries(original, gui);
        var mine = DacBytes(gui);
        output.WriteLine(diff.Report(name, entries.Count == 0));
        foreach (var i in entries)
        {
            output.WriteLine($"  palette {i}: original ({original.Palette[i * 3]},{original.Palette[i * 3 + 1]},{original.Palette[i * 3 + 2]}) C# ({mine[i * 3]},{mine[i * 3 + 1]},{mine[i * 3 + 2]})");
        }
        diff.WriteImages(name, original.Indices, original.Palette, page.Pixels, mine, entries.Count == 0);
        return (diff.Count, entries);
    }

    private (GameSession Game, GuiSession Gui, GuiInterface Interface, OriginalFrame Original)? Arena(string id)
    {
        var original = OriginalFrame.Load(id, out var reason);
        if (original is null)
        {
            output.WriteLine("NOT REPLAYABLE: " + reason);
            return null;
        }
        if (OpenArena(output) is not var (game, gui, objects))
        {
            return null;
        }
        // the interface as the game builds it: over the session's stack, the character screens of the game and the world's view
        var screens = gui.CharacterScreens(game, GameDirectory.Locate()!, objects);
        var ui = new GuiInterface(gui.Stack, game.World, GuiArt.Load(Archive("RESOURCE.GFF"), Archive("GPLDATA.GFF")), screens,
            new GuiInterfaceHost(game.Update.Stepping, (viewX, viewY, screenX, screenY) => game.View.ObjectAt(game.World, viewX, viewY, screenX, screenY) ?? -1));
        return (game, gui, ui, original);
    }

    // the palette entries 12..15 (the colour-cycle entries) are the only ones that may differ (see WorldAfterLoadPaletteRatchet)
    private static void AssertPalette(List<int> entries, int ratchet)
    {
        Assert.True(entries.Count <= ratchet, $"{entries.Count} palette entries differ (ratchet {ratchet})");
        Assert.All(entries, entry => Assert.InRange(entry, 12, 15));
    }

    [Fact]
    public void TheWorldAfterLoadIsMeasuredAgainstTheOriginalFrame()
    {
        if (Arena("world-after-load") is not var (game, gui, ui, original))
        {
            return;
        }
        try
        {
            using (gui)
            {
                DrawWorldPage(game, gui, ui);
                var (pixels, palette) = Measure("world-after-load", original, gui);
                Assert.True(pixels <= WorldAfterLoadRatchet, $"{pixels} pixels differ from world-after-load (ratchet {WorldAfterLoadRatchet})");
                AssertPalette(palette, WorldAfterLoadPaletteRatchet);
            }
        }
        finally
        {
            SDL_Quit();
        }
    }

    [Fact]
    public void TheCommandBarOverTheWorldIsMeasuredAgainstTheOriginalFrame()
    {
        if (Arena("hud") is not var (game, gui, ui, original))
        {
            return;
        }
        try
        {
            using (gui)
            {
                DrawWorldPage(game, gui, ui);
                // orig: the native service 0x61AF7 (sub_6B757) the hud frame was captured after: the opener with the display hold around it, then one renderer frame
                ui.OpenCommandBar();
                var (pixels, palette) = Measure("hud", original, gui);
                Assert.True(pixels <= HudRatchet, $"{pixels} pixels differ from hud (ratchet {HudRatchet})");
                AssertPalette(palette, HudPaletteRatchet);

                // the frames after it: the world is drawn again, the interface repaints over it (the bar's window with it) and the cursor goes on top, as every frame of the game does.
                // The only pixels that change are the followers' button's: the opener presses it and releases it (states 4 and 5), which draws the pressed look and then the released look
                // over it without a frame behind the icon, so the original's capture shows the pressed figure; a full repaint of the window draws the released look alone
                // UNCERTAIN: that the original's full repaint of the bar (sub_364D8) drops the figure as the ported button draw does; the original has no capture of it
                DrawWorldPage(game, gui, ui);
                var page = gui.Stack.Screen.Pixels;
                var outside = 0;
                var inside = 0;
                for (var i = 0; i < page.Length; i++)
                {
                    if (page[i] == original.Indices[i])
                    {
                        continue;
                    }
                    var (x, y) = (i % 320, i / 320);
                    if (x is >= FollowersLeft and <= FollowersRight && y is >= FollowersTop and <= FollowersBottom)
                    {
                        inside++;
                    }
                    else
                    {
                        outside++;
                    }
                }
                output.WriteLine($"hud after a repaint: {inside} pixels differ in the followers' button, {outside} elsewhere");
                Assert.Equal(0, outside);
                Assert.True(inside > 0, "the repaint is expected to drop the pressed figure of the followers' button");
            }
        }
        finally
        {
            SDL_Quit();
        }
    }
}
