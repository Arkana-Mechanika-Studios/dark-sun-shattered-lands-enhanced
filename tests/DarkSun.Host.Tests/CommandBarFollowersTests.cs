using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The command bar over the world (Tab) on the White Sands save, GitHub issue #8. The followers button (bottom left) gathers the party while the scene is
/// suspended: the followers' animations are deferred then (the resources are off), and the gather failed reading the pose of a deferred slot. Hovering a button writes its
/// name on the bar's help line, which the host's per-frame composition drew over. Needs the player's game and the save; otherwise it reports nothing to check.
/// </summary>
// orig: the bar's callback sub_6B2B0 exe 0x61650 -> sub_28979 exe 0x1DD79 (CombatStart.Gather); the hover callback sub_6B91D exe 0x61CBD -> sub_6BB1A -> sub_7914D (HudText.DrawDescription)
[Collection(SdlCollection.Name)]
public sealed class CommandBarFollowersTests(ITestOutputHelper output)
{
    private const ushort TabKey = 0x0F09;
    private const int FollowersX = 114;
    private const int FollowersY = 127;
    private const int BarX = 150;
    private const int BarY = 120;

    // the help line of the bar: the screen rows its caption covers
    private const int LineTop = 144;
    private const int LineBottom = 154;
    private const int LineLeft = 92;
    private const int LineRight = 228;

    private void Run(Action<WorldWindow, Core.World.GameWorld> body)
    {
        var folder = GameDirectory.Locate();
        var save = TestInputs.Save("whitesands-f6726112.SAV");
        if (folder is null || save is null || !SDL_Init(InitVideo))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game, the White Sands save or SDL is not at hand");
            return;
        }
        PlayCommand.SetFolder(folder);
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "RESOURCE.GFF")));
        var shared = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF")));
        var art = GuiArt.Load(resource, shared, GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "SEGOBJEX.GFF"))), resource);
        var gui = new GuiSession(folder, visible: false);
        var window = new WorldWindow(TextWindowArt.Load(resource, shared), visible: false, gui);
        try
        {
            var game = GameSession.Open(folder, save, window.Text, PlayCommand.MakeView, _ => { });
            window.Attach(game, art);
            game.RunFrame();
            window.KeyWordPressed(TabKey);
            body(window, game.World);
        }
        finally
        {
            window.Dispose();
            gui.Dispose();
            SDL_Quit();
        }
    }

    [Fact]
    public void TheFollowersButtonGathersTheFollowersWhoseAnimationsAreDeferred()
    {
        Run((window, world) =>
        {
            Assert.False(world.PlaceFollowers);
            window.PointerClick(FollowersX, FollowersY, right: false);
            Assert.True(world.PlaceFollowers);
        });
    }

    [Fact]
    public void TheNameOfTheButtonUnderThePointerStaysOnTheHelpLine()
    {
        Run((window, world) =>
        {
            window.PointerMove(BarX, BarY);
            var before = Line(window.Capture());
            window.PointerMove(FollowersX, FollowersY);
            Assert.False(world.HudText.DescriptionIsDefault);
            Assert.NotEqual(before, Line(window.Capture()));
        });
    }

    private static uint[] Line(uint[] screen)
    {
        var line = new List<uint>();
        for (var y = LineTop; y <= LineBottom; y++)
        {
            for (var x = LineLeft; x <= LineRight; x++)
            {
                line.Add(screen[y * 320 + x]);
            }
        }
        return [.. line];
    }
}
