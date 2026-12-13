using System.Globalization;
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
/// The arena's sewer grate during the fight, GitHub issue #9. Stepping onto the grate (region 41) runs a script that asks the yes/no question and, on yes, teleports the
/// party into the sewers (region 40) without printing "CLOSE": the region change's dialog end is what takes the question down. The port ended only the world's half of it,
/// so the question stayed over the sewers and the game looked frozen. Needs the player's game and the save; otherwise it reports nothing to check.
/// </summary>
// orig: sub_729F7 exe 0x69487 calls sub_856F5 exe 0x7D655 (GameWorld.EndDialogs), which frees the text and question windows (TextWindow.EndDialogs)
[Collection(SdlCollection.Name)]
public sealed class SewerGrateQuestionTests(ITestOutputHelper output)
{
    // the party is put beside the grate, the fight runs until a member's turn, then the member is sent onto the grate (screen 65, 50)
    private static readonly string[] Steps = ["--tport", "41", "4", "6", "--frames", "250", "--click", "65", "50", "--frames", "100"];

    [Fact]
    public void YesAtTheGrateTakesThePartyIntoTheSewersAndTheQuestionDown()
    {
        var folder = GameDirectory.Locate();
        var save = TestInputs.Save("arena-sewers-47020581.SAV");
        if (folder is null || save is null || !SDL_Init(InitVideo))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game, the arena sewers save or SDL is not at hand");
            return;
        }
        PlayCommand.SetFolder(folder);
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "RESOURCE.GFF")));
        var shared = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF")));
        var art = GuiArt.Load(resource, shared, GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "SEGOBJEX.GFF"))), resource);
        var gui = new GuiSession(folder, visible: false);
        var window = new WorldWindow(TextWindowArt.Load(resource, shared), visible: false, gui);
        var shot = Path.Combine(AppContext.BaseDirectory, "sewer-grate-question.png");
        try
        {
            var game = GameSession.Open(folder, save, window.Text, PlayCommand.MakeView, _ => { });
            window.Attach(game, art);
            PlayCommand.ConnectEncounters(game, resource);
            PlayCommand.Snapshot(window, game, shot, PlayCommand.ParseSteps(Steps, CultureInfo.InvariantCulture));
            Assert.Equal(40, game.World.Region);
            Assert.False(window.Text.TextVisible);
            Assert.False(window.Text.MenuVisible);
        }
        finally
        {
            window.Dispose();
            gui.Dispose();
            SDL_Quit();
            foreach (var file in Directory.GetFiles(AppContext.BaseDirectory, "sewer-grate-question*.png"))
            {
                File.Delete(file);
            }
        }
    }
}
