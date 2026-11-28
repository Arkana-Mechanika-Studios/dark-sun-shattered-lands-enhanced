using DarkSun.Content;
using DarkSun.Content.Graphics;
using DarkSun.Core.World;
using DarkSun.Content.Gff;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The individual-creation screen takes its input the way every window of the stack does: the SDL events of the world window's loop become the driver's records on the stack's queue and the
/// stack's poll hands them to the screen's windows (no screen-specific event path). Needs the player's game and a save; returns early without them.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class CreationInputTests(ITestOutputHelper output)
{
    private static SdlEvent Key(int scancode, int symbol) => new()
    {
        Type = EventKeyDown,
        Keyboard = new SdlKeyboardEvent { Type = EventKeyDown, Down = 1, Scancode = scancode, Key = (uint)symbol },
    };

    [Fact]
    public void AnEscapeKeyEventReachesTheCreationWindowThroughTheQueueAndThePoll()
    {
        var folder = GameDirectory.Locate();
        var save = TestInputs.Save("desert-d22a474c.SAV");
        if (folder is null || save is null || !SDL_Init(InitVideo))
        {
            return;
        }
        PlayCommand.SetFolder(folder);
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "RESOURCE.GFF")));
        var shared = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF")));
        var textArt = TextWindowArt.Load(resource, shared);
        var art = GuiArt.Load(resource, shared, GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "SEGOBJEX.GFF"))), resource);
        using var gui = new GuiSession(folder, visible: false);
        using var window = new WorldWindow(textArt, visible: false, gui);
        var game = GameSession.Open(folder, save, window.Text, PlayCommand.MakeView, _ => { });
        window.Attach(game, art);
        game.RunFrame();
        window.Screens!.BeginCreation(3, false);
        Assert.True(window.Screens.CreationActive);
        var before = window.Screens.Creation!.Stack.Input.IsEmpty;

        var escape = Key(41, SdlKeyEscape);
        Assert.True(SDL_PushEvent(ref escape));
        Assert.True(window.Pump());

        output.WriteLine($"creation active after Escape: {window.Screens.CreationActive}");
        Assert.True(before);
        Assert.True(window.Screens.Creation.Stack.Input.IsEmpty);
        SDL_Quit();
    }
}
