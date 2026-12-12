using DarkSun.Content;
using System.Globalization;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Scripting;
using DarkSun.Presentation;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>
/// DarkSun [--snapshot OUT.png [--title start|create|load|exit] ...]: the game from its beginning, as `_main` runs it. The title opens; Start begins a new
/// game in the world (the preset party in region 42), Create goes to the statistics screen and creation, Load opens the load menu, Exit quits; when the party
/// dies the game-over window shows and the title opens again. --snapshot runs hidden: the steps of the title (--title ACTION, --click X Y, --key K, --frames N)
/// until a Start, then those of PlayCommand (--click X Y walks, --tport, --frames, ...), and the last screen is written as a PNG.
/// </summary>
// orig: `_main` exe 0x1A521, seg 1512 (the title call 42A0:0020, the loop on DS:11DA, the DS:116A restart after a game over); the maintainers' notes (not published)
internal static class AppCommand
{
    /// <summary>
    /// The text window the scripts print to: the world window's, once it exists. The new game's machine is made, and its start script MAS 99 run, before the world
    /// window is; what that script prints is kept and shown when the target is set. A question (continue, yes/no, a menu, a typed line) cannot wait for a window and stops the script.
    /// </summary>
    // orig: `_main` runs vm_run_gpl(MAS 99) with the text window already existing; DIVERGENCE: the SDL window is created after the title, so the printing is deferred
    internal sealed class ForwardingText : IScriptText
    {
        private IScriptText? _target;
        private readonly List<Action<IScriptText>> _pending = [];

        public IScriptText? Target
        {
            get => _target;
            set
            {
                _target = value;
                if (value is not null)
                {
                    var pending = _pending.ToArray();
                    _pending.Clear();
                    foreach (var call in pending)
                    {
                        call(value);
                    }
                }
            }
        }

        private IScriptText Text => _target ?? throw new ScriptUnsupportedException("A script asks the text window a question before the world is open.");

        private void Show(Action<IScriptText> call)
        {
            if (_target is { } target)
            {
                call(target);
            }
            else
            {
                _pending.Add(call);
            }
        }

        public void Print(ReadOnlySpan<byte> text, int mode)
        {
            var copy = text.ToArray();
            Show(t => t.Print(copy, mode));
        }

        public void PrintValue(int value, int mode) => Show(t => t.PrintValue(value, mode));

        public void NewLine() => Show(t => t.NewLine());

        public void Continue() => Text.Continue();

        public int YesNo() => Text.YesNo();

        public void ShowPicture(int picture) => Show(t => t.ShowPicture(picture));

        public void ClearPicture() => Show(t => t.ClearPicture());

        public void MenuLine(int line, ReadOnlySpan<byte> text)
        {
            var copy = text.ToArray();
            Show(t => t.MenuLine(line, copy));
        }

        public int MenuChoice() => Text.MenuChoice();

        public byte[] ReadLine() => Text.ReadLine();
    }

    public static int Run(string folder, string[] args)
    {
        string? Option(string name) => CommandLine.Option(args, name);
        var output = Option("--snapshot");
        var steps = PlayCommand.ParseSteps(args, CultureInfo.InvariantCulture);
        PlayCommand.Audible = args.Contains("--audible");
        return SdlRuntime.Run(() =>
        {
                PlayCommand.SetFolder(folder);
                var shared = GameFiles.Open(folder, "GPLDATA.GFF");
                var resource = GameFiles.Open(folder, "RESOURCE.GFF");
                var objects = GameFiles.Open(folder, "SEGOBJEX.GFF");
                var gui = GuiArt.Load(resource, shared, objects, resource);
                var textArt = TextWindowArt.Load(resource, shared);
                var remaining = steps;
                var starting = true;
                while (true)
                {
                    // `_main`'s boot and its restart after a game over: the world as the new game leaves it, then the title
                    var text = new ForwardingText();
                    var settings = HostSettings.ForRun(args);
                    var session = GameSession.NewGame(folder, text, PlayCommand.MakeView, Console.WriteLine, settings.NewGames);
                    // one SDL window for the whole game: the GUI session's. The title runs through it and, on Start, the world window draws on its page
                    using var guiSession = new GuiSession(folder, visible: output is null);
                    // the title's windows and texts follow the new game's mode (the roster and creation are part of it)
                    guiSession.Stack.Manager.ModeSource = () => session.World.Mode;
                    guiSession.Stack.Engine.ModeSource = () => session.World.Mode;
                    // the story scenes of this game (a hidden window plays none); the program's start-up plays the opening cinematic once, before the title
                    // orig: sub_6AA78 exe 0x60CF8: with DS:1162 and DS:1160 set, sub_2932F, sub_60FBE(0), sub_2932F; the title call 42A0:0020 of `_main` follows
                    // the session's sound first, so the scenes' music and sound cues play on its engine
                    using var titleSound = session.ConnectSound(PlayCommand.SoundOutputs(folder, output));
                    var movies = session.ConnectMovies(guiSession);
                    movies.IntroEnabled = !settings.NoIntro;
                    movies.Enabled &= !args.Contains("--no-cinematics");
                    movies.Host.QuickSkip = settings.QuickSkip;
                    if (starting && movies.IntroEnabled)
                    {
                        session.World.Scenes.Show(DarkSun.Core.Cinematics.StoryScenes.Opening);
                        if (movies.QuitRequested)
                        {
                            return 0;
                        }
                    }
                    starting = false;
                    var title = new StackTitle(guiSession, session, gui);
                    title.Open();
                    if (output is null)
                    {
                        title.Run();
                    }
                    else
                    {
                        remaining = TitleSteps(title, remaining);
                    }
                    var (started, loaded, status, last) = (title.Started, title.LoadedPath, title.Status, title.Capture());
                    if (loaded is not null)
                    {
                        // the load selector chose a saved game: it replaces the new game's session (its own world and machine), and plays.
                        var saved = OpenLoaded(titleSound, () => GameSession.Open(folder, loaded, text, PlayCommand.MakeView, Console.WriteLine));
                        var back = Play(folder, saved, text, textArt, gui, guiSession, output, remaining);
                        if (back is not null)
                        {
                            return back.Value;
                        }
                        remaining = [];
                        continue;
                    }
                    if (!started)
                    {
                        if (output is not null)
                        {
                            PngWriter.WriteScreen(output, last);
                            Console.WriteLine($"{output}: the title window; {status}");
                        }
                        return 0;
                    }
                    var again = Play(folder, session, text, textArt, gui, guiSession, output, remaining);
                    if (again is not null)
                    {
                        return again.Value;
                    }
                    remaining = [];
                }
        });
    }

    /// <summary>
    /// The saved game the title's load selector chose, opened after the title's sound is released: the saved game connects its own sound when it
    /// plays, and the title music would otherwise go on under the region's (issue #7).
    /// </summary>
    internal static GameSession OpenLoaded(SdlSound titleSound, Func<GameSession> open)
    {
        titleSound.Dispose();
        return open();
    }

    // the steps up to and including the Start of the title; the rest are the world's
    private static List<PlayCommand.Step> TitleSteps(StackTitle title, List<PlayCommand.Step> steps)
    {
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            switch (step.Kind)
            {
                case PlayCommand.StepKind.Title:
                    title.Choose(step.Name);
                    Console.WriteLine($"title {step.Name}: {title.Status}; {title.Screens.Status}");
                    break;
                case PlayCommand.StepKind.Click:
                    title.Click(step.A, step.B);
                    Console.WriteLine($"click ({step.A}, {step.B}): {title.Status}; {title.Screens.Status}; screens {(title.Screens.Active ? "open" : "closed")}, {title.Screens.Screens.Open}; "
                        + $"creation {(title.Screens.CreationActive ? "open" : "closed")}; game text {(DarkSun.Core.Text.OriginalText.Available ? "read" : "missing")}");
                    break;
                case PlayCommand.StepKind.Key:
                    title.Key(step.Name.ToLowerInvariant() switch { "esc" => SdlKeyEscape, "enter" => SdlKeyReturn, var n => n[0] });
                    Console.WriteLine($"key {step.Name}: {title.Status}; {title.Screens.Status}");
                    break;
            }
            if (title.Started || title.LoadedPath is not null || !title.Title.Running)
            {
                return steps[(i + 1)..];
            }
        }
        return [];
    }

    /// <summary>
    /// Plays a started game in the world window. Returns null when the party died or the game quit to the title (the title opens again), else the program's exit code.
    /// </summary>
    private static int? Play(string folder, GameSession session, ForwardingText text, TextWindowArt textArt, GuiArt gui, GuiSession guiSession, string? output, List<PlayCommand.Step> steps)
    {
        using var window = new WorldWindow(textArt, visible: output is null, guiSession);
        text.Target = window.Text;
        var resource = GameFiles.Open(folder, "RESOURCE.GFF");
        var died = false;
        Action gameOver = () =>
        {
            // orig: sub_862E9 exe 0x7E459 (the modal window, StackGameOver), then `_main` sees DS:116A and restarts at the title
            // the modal window over the session's page, which shows the frozen world
            var game = new DarkSun.Core.Frontend.GameOver(session.World) { Host = new StackGameOver(guiSession) };
            game.Run();
            died = true;
            throw new OperationCanceledException("Game over.");
        };
        session.GameOverRequested = gameOver;
        // the session's sound (the game's own digital samples through SDL audio, its music on the Windows MIDI synthesizer); a hidden run plays nothing
        // a game loaded from the title is a session of its own: it gets its sound here; the new game's was connected with its scenes
        using var sound = session.Sound is null ? session.ConnectSound(PlayCommand.SoundOutputs(folder, output)) : null;
        window.Attach(session, gui);
        PlayCommand.ConnectEncounters(session, resource);
        try
        {
            if (output is null)
            {
                window.Run();
                // the load selector over the world chose a game: it replaces this session in the same window
                while (!died && window.LoadedPath is { } path)
                {
                    // the numbered save becomes the running game in place (bank 0 over the live world, the scene closed and built again), not a fresh session;
                    // a save that cannot load (no bank, region file missing) is logged and the game goes on
                    // orig: save_copy_from_disk exe 0x69218 into the running game
                    if (!session.LoadInPlace(path))
                    {
                        Console.WriteLine($"{path}: not loaded; the game goes on");
                    }
                    window.Attach(session, gui);
                    PlayCommand.ConnectEncounters(session, resource);
                    window.Run();
                }
                // the file menu's quit (DS:116A without the game-over window) restarts at the title as a death does
                return died || window.QuitToTitle ? null : 0;
            }
            if (steps.Count == 0)
            {
                steps = [new PlayCommand.Step(PlayCommand.StepKind.Frames, 1)];
            }
            var code = PlayCommand.Snapshot(window, session, output, steps);
            return died ? null : code;
        }
        catch (OperationCanceledException) when (died)
        {
            return null;
        }
    }
}
