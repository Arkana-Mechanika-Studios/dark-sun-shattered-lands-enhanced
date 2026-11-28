using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Scripting;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using static DarkSun.Host.Sdl.SdlNative;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>The automap on the SDL host's window: the party save, the game's own art, the mouse and the keys.</summary>
[Collection(SdlCollection.Name)]
public sealed class TravelRmapHostTests(ITestOutputHelper output)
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

    private static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    private (GameSession Session, AutomapWindow Window)? Open()
    {
        var folder = GameDirectory.Locate();
        var save = Save();
        if (folder is null || save is null || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return null;
        }
        GffArchive Archive(string name) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, name)));
        var resource = Archive("RESOURCE.GFF");
        var session = GameSession.Open(folder, save, new NoText(),
            (region, shared, objects) => new RendererWorldView(new WorldRenderer(region, shared, objects, resource)), _ => { });
        var gui = GuiArt.Load(resource, Archive("GPLDATA.GFF"), Archive("SEGOBJEX.GFF"), resource);
        return (session, new AutomapWindow(gui, session));
    }

    [Fact]
    public void TheMapDrawsTheRegionAndAClickPansTheView()
    {
        if (Open() is not var (session, window))
        {
            return;
        }
        var world = session.World;
        window.Open();
        Assert.True(window.Active);
        Assert.False(world.WorldEnabled);
        if (!SDL_Init(InitVideo))
        {
            return;
        }
        try
        {
            using var gui = new GuiSession(GameDirectory.Locate()!, visible: false);
            window.Paint(gui.Stack);
            // the frame and the region's map picture cover the middle of the screen; the party's dot is the white pixel on the map
            Assert.True(gui.Stack.Screen.Covered[100 * 320 + 100], "the map picture is drawn");
            var (px, py) = world.Actors.CachedPosition(0);
            Assert.Equal(0x0F, gui.Stack.Screen.Pixels[(py / 11 + 0x1E) * 320 + px / 11 + 0x43]);
        }
        finally
        {
            SDL_Quit();
        }
        window.Click(120, 80);
        Assert.False(window.Active);
        Assert.True(world.WorldEnabled);
        Assert.Equal((416, 448), ((int)world.Engine.View.X, (int)world.Engine.View.Y));
        output.WriteLine($"the view is at ({world.Engine.View.X}, {world.Engine.View.Y}) after the click at (120, 80), as the original's camera was");
    }

    [Theory]
    [InlineData(SdlNative.SdlKeyEscape)]
    [InlineData(SdlNative.SdlKeyReturn)]
    [InlineData(SdlNative.SdlKeySpace)]
    public void EscapeEnterAndSpaceCloseTheMapWithoutMovingTheView(int key)
    {
        if (Open() is not var (session, window))
        {
            return;
        }
        var before = (session.World.Engine.View.X, session.World.Engine.View.Y);
        window.Open();
        window.Key(key);
        Assert.False(window.Active);
        Assert.Equal(before, (session.World.Engine.View.X, session.World.Engine.View.Y));
    }
}
