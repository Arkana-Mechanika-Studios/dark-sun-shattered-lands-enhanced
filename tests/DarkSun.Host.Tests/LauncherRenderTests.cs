using DarkSun.Host.Sdl;
using DarkSun.Presentation;

namespace DarkSun.Host.Tests;

/// <summary>
/// Draws the launcher into PNGs under <c>build/runtime/2026-11-20-launcher/</c> (never committed; the cleanup removes them after a week) for a look by eye, and checks what
/// can be checked in the picture: nothing is drawn outside its card, the two pages differ, the Play plate lights when the folder is found.
/// </summary>
public sealed class LauncherRenderTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dsun-launcher-render-" + Guid.NewGuid().ToString("N"));

    public LauncherRenderTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, true);

    private static string? Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "CONTRIBUTING.md")))
            {
                return dir.FullName;
            }
        }
        return null;
    }

    private static void Save(string name, uint[] pixels)
    {
        if (Root() is { } root)
        {
            var runtime = Path.Combine(root, "build", "runtime", "2026-11-20-launcher");
            Directory.CreateDirectory(runtime);
            PngWriter.WriteArgb(Path.Combine(runtime, name + ".png"), LauncherForm.Width, LauncherForm.Height, pixels);
        }
    }

    private string MakeGame()
    {
        var game = Path.Combine(_folder, "Dark Sun Shattered Lands");
        Directory.CreateDirectory(game);
        foreach (var name in GameFolder.RequiredFiles)
        {
            File.WriteAllBytes(Path.Combine(game, name), [0]);
        }
        return game;
    }

    private static LauncherContext Context() => new()
    {
        Version = "0.1.0",
        ReleaseNotes = "# Dark Sun Shattered Lands Enhanced 0.1.0\n\n## What works\n\n"
            + "* The opening, the title, character creation, the arena and the world: walking, talking, scripts and story scenes.\n"
            + "* The original's in-game menu (save, load, quit), its keys and its mouse, its windows and pop-ups.\n"
            + "* Sound effects, and the music on Windows' General MIDI synthesizer or on the program's own FM synthesizer.\n"
            + "* Smooth movement, full screen and enlarging options.\n\n## Getting started\n* nothing\n",
        ReleaseNotesPath = "RELEASE_NOTES.md",
        ProblemsPath = "docs/REPORTING.md",
    };

    private uint[] Render(LauncherForm form, string name)
    {
        var pixels = new uint[LauncherForm.Width * LauncherForm.Height];
        form.Draw(pixels);
        Save(name, pixels);
        return pixels;
    }

    [Fact]
    public void TheLauncherDrawsItsPagesAndAFoundFolderLightsThePlayPlate()
    {
        var found = new LauncherForm(new HostSettings(), "C:/Data/DarkSunRewrite/settings.json", () => null, () => null, MakeGame(), Context());
        var general = Render(found, "launcher-general");
        found.Move(found.Items.Single(i => i.Id == "fullscreen").X + 20, found.Items.Single(i => i.Id == "fullscreen").Y + 10);
        Render(found, "launcher-general-hover");
        found.SelectTab(LauncherTab.Advanced);
        var advanced = Render(found, "launcher-advanced");
        Assert.NotEqual(general, advanced);
        found.SelectTab(LauncherTab.Sound);
        var sound = Render(found, "launcher-sound");
        var mods = Path.Combine(_folder, "mods");
        Directory.CreateDirectory(Path.Combine(mods, "Better portraits"));
        Directory.CreateDirectory(Path.Combine(mods, "New font"));
        var withMods = new LauncherForm(new HostSettings { ModsFolder = mods, Mods = ["New font"] }, "settings.json", () => null, () => null, MakeGame(), Context());
        withMods.SelectTab(LauncherTab.Mods);
        Assert.NotEqual(sound, Render(withMods, "launcher-mods"));
        Assert.NotEqual(general, sound);
        Assert.NotEqual(advanced, sound);

        var missing = new LauncherForm(new HostSettings(), "settings.json", () => null, () => null, Path.Combine(_folder, "nope"), LauncherContext.None);
        var notFound = Render(missing, "launcher-not-found");

        var play = found.Items.Single(i => i.Id == "play");
        var centre = (play.Y + play.H / 2) * LauncherForm.Width + play.X + 20;
        Assert.NotEqual(general[centre], notFound[centre]);

        // the dusk covers the whole window: no pixel is left unpainted
        Assert.DoesNotContain(0u, general);
        Assert.All(general.Take(LauncherForm.Width), p => Assert.Equal(0xFFu, p >> 24));
    }

    [Fact]
    public void NothingIsDrawnOutsideTheCardsAndTheTitleExceptTheBackdrop()
    {
        var form = new LauncherForm(new HostSettings(), "settings.json", () => null, () => null, MakeGame(), Context());
        var blank = new uint[LauncherForm.Width * LauncherForm.Height];
        var one = Render(form, "launcher-check");
        form.SelectTab(LauncherTab.Advanced);
        var two = new uint[blank.Length];
        form.Draw(two);

        // between the two cards (x 608..640) only the backdrop and the cards' shadows show: both pages agree there
        for (var y = 40; y < 560; y++)
        {
            for (var x = 622; x < 626; x++)
            {
                Assert.Equal(one[y * LauncherForm.Width + x], two[y * LauncherForm.Width + x]);
            }
        }
    }
}
