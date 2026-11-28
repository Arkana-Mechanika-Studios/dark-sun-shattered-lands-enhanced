using System.Globalization;
using DarkSun.Presentation;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>
/// DarkSun --scene N[,M...] [--seconds S] [--hidden] [--snapshot OUT.png]: plays scenes of the cinematic file on the GUI session's window, the way the story scenes play them in the game
/// (the player, its clock and transitions); a key press stops it, as in the game. --seconds stops it after that many seconds of the movie's own time; --snapshot writes the last screen
/// as a PNG; --hidden plays in a hidden window on a clock that does not wait (the screens of a whole scene in a moment).
/// </summary>
// orig: sub_98640 exe 0x91D10 through StoryScenes (sub_60FBE exe 0x568BE); a diagnostic entry point of the host, not a function of the original
internal static class MovieCommand
{
    public static int Run(string folder, string[] args)
    {
        string? Option(string name) => CommandLine.Option(args, name);
        var culture = CultureInfo.InvariantCulture;
        var scenes = (Option("--scene") ?? "1").Split(',').Select(text => int.Parse(text, culture)).ToArray();
        var seconds = Option("--seconds") is { } text ? double.Parse(text, culture) : double.PositiveInfinity;
        var hidden = args.Contains("--hidden");
        var output = Option("--snapshot");
        return SdlRuntime.Run(() =>
        {
                using var gui = new GuiSession(folder, visible: !hidden);
                IMovieShell shell = hidden ? new ManualMovieShell() : new SdlMovieShell(gui);
                var limit = new LimitedShell(shell, seconds * 1000);
                var host = SdlStoryScenesHost.Create(gui.Stack, gui.Dac, new PaletteCycles(), limit, folder, null, Console.WriteLine, true);
                foreach (var scene in scenes)
                {
                    if (!host.OpenSceneFile())
                    {
                        return 2;
                    }
                    var played = host.PlayScene(scene);
                    Console.WriteLine($"scene {scene}: {(played ? "played" : $"stopped (error {host.Movie.LastError:X})")}; {host.Host.FramesDrawn} frames, {shell.Now / 1000:F1} s");
                    host.CloseSceneFile();
                    host.EndPlayer();
                    if (!played)
                    {
                        break;
                    }
                }
                if (output is not null)
                {
                    gui.Present();
                    PngWriter.WriteScreen(output, gui.Capture());
                    Console.WriteLine($"{output}: the last screen");
                }
                return 0;
        });
    }

    // a shell that closes the window after a time
    private sealed class LimitedShell(IMovieShell inner, double limit) : IMovieShell
    {
        public double Now => inner.Now;

        public void Idle() => inner.Idle();

        public void Show(IndexedCanvas page) => inner.Show(page);

        public MovieEvents Pump()
        {
            var events = inner.Pump();
            return events with { Quit = events.Quit || inner.Now >= limit };
        }
    }
}
