using DarkSun.Content;
using DarkSun.Host.Sdl;
using static DarkSun.Host.Sdl.SdlNative;

// DarkSun [--snapshot OUT.png [--title start|create|load|exit] ...]: the game from its beginning: the title (through the GUI session, StackTitle), then the new game (AppCommand).
// DarkSun --save SAVE.SAV [--snapshot OUT.png [--click X Y] [--frames N]]: plays the saved game's region (PlayCommand).
// The game folder is only read.
// DarkSun --script gpl|mas ID [ENTRY] [--save SAVE] [--palette N] [--snapshot OUT.png]: runs a script in the text window
// in the text window with the original's controls (closing the window quits) until it ends or reaches something not
// ported yet; with --save it starts from that saved game's script variables and objects. --snapshot runs it hidden, answering by
// itself (dismiss, first item), and writes the last screen.
// DarkSun --version: prints the version (also the first line of each session in the log). Ctrl-F12 in any window writes a problem report zip (ProblemReport, docs/REPORTING.md).
// DarkSun [--game FOLDER] [--saves FOLDER]: the player's game folder (else DSUN_GAME, else the "game" key of dsun.local.json) is only read; saves go to --saves
// (else DSUN_SAVES, else %LOCALAPPDATA%/DarkSunRewrite/saves) and the log (the console output, appended) to the "logs" folder next to the saves.
// DarkSun [--mod NAME ...] [--no-mods] [--mods-folder FOLDER]: play with the mods (folders of game files in "mods" beside the program, Content.GameMods) instead of the settings' list.
// DarkSun --launcher [--snapshot OUT.png]: the launcher window first (game folder, display, switches; saved to the settings file), then the game. Without --game, a known game folder or
// settings, the launcher also opens by itself. Settings: settings.json beside the program (--settings FILE, DSUN_SETTINGS; HostSettings.DefaultPath); the command line overrides the file (HostSettings).
ParentConsole.Attach();
if (args.Contains("--version"))
{
    Console.WriteLine(ProblemReport.Title);
    return 0;
}
string? Option(string name) => CommandLine.Option(args, name);
if (Option("--saves") is { Length: > 0 } savesFolder)
{
    Environment.SetEnvironmentVariable("DSUN_SAVES", Path.GetFullPath(savesFolder));
}
// the settings: the file (settings.json beside the program, or --settings FILE / DSUN_SETTINGS) under the command line, over the defaults (HostSettings)
// a start-up error: on the console, and in a box for a player who started the exe from the launcher or Explorer (no console to read)
void StartError(string message)
{
    Console.Error.WriteLine(message);
    if (!args.Contains("--snapshot"))
    {
        _ = SDL_ShowSimpleMessageBox(MessageBoxError, "Dark Sun", message, IntPtr.Zero);
    }
}
var resolved = HostSettings.Resolve(args);
foreach (var warning in resolved.Warnings)
{
    Console.Error.WriteLine($"Settings: {warning}");
}
// the problem report (Ctrl-F12, docs/REPORTING.md): the folders next to the saves, set before any window opens
var dataFolder = Path.GetDirectoryName(SaveMenuWindow.DefaultFolder().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? ".";
ProblemReport.Context = new ReportContext(Path.Combine(dataFolder, "reports"), Path.Combine(dataFolder, "logs", "playtest.log"), resolved.Path,
    SaveMenuWindow.DefaultFolder(), Option("--save"), args);
ProblemReport.Quiet = args.Contains("--snapshot");
var requested = Option("--game");
if (requested is not null && !Directory.Exists(requested))
{
    Console.Error.WriteLine($"Game folder not found: --game {requested}");
    return 2;
}
var folder = HostSettings.LocateGame(requested, resolved.Stored.Game);
// the launcher: --launcher always; else when the game starts from its beginning (no other mode) and no usable game folder is known
var startsGame = !(args.Length >= 3 && args[0] == "--script") && Option("--scene") is null && Option("--save") is null
    && (args.Length == 0 || (!args[0].StartsWith("RGN", StringComparison.OrdinalIgnoreCase) && !args.Contains("--region")));
if (args.Contains("--launcher") && Option("--snapshot") is { } launcherSnapshot)
{
    Launcher.Snapshot(resolved.Stored, resolved.Path, folder, launcherSnapshot);
    Console.WriteLine($"{launcherSnapshot}: the launcher");
    return 0;
}
if (!args.Contains("--snapshot") && (args.Contains("--launcher") || (requested is null && startsGame && !GameFolder.IsValid(folder))))
{
    if (Launcher.Run(resolved.Stored, resolved.Path, folder) != LauncherResult.Play)
    {
        return 0;
    }
    resolved = resolved.WithArguments(args);
    folder = resolved.Stored.Game ?? folder;
}
if (folder is null)
{
    StartError("Game folder not found: pass --game FOLDER, or set DSUN_GAME, or the \"game\" key of dsun.local.json, or run with --launcher.");
    return 2;
}
if (GameFolder.Missing(folder) is { Count: > 0 } missing)
{
    StartError($"{folder} is not a Dark Sun game folder (missing {string.Join(", ", missing)}).");
    return 2;
}
// the folder this run plays from is the one every reader of the game finds (the creation screen, the game's interface text): a player has no DSUN_GAME or dsun.local.json
GameDirectory.Chosen = Path.GetFullPath(folder);
// the mods the settings or the command line turn on (GameMods: read instead of the installed files, which stay untouched); none = the installed game as it is
GameMods.Activate(folder, resolved.Effective.EffectiveModsFolder, resolved.Effective.Mods, out var modProblems);
foreach (var problem in modProblems)
{
    Console.Error.WriteLine($"Mods: {problem}");
}
var modLines = GameMods.Describe();
// a picture that cannot be decoded (a wrongly packed sprite in a mod) is left out and named once in the log, instead of stopping the game
var damagedPictures = new HashSet<string>();
DarkSun.Content.Graphics.Bitmap.Damaged = message =>
{
    lock (damagedPictures)
    {
        if (damagedPictures.Add(message))
        {
            Console.Error.WriteLine($"Picture: {message}" + (GameMods.Active.Count > 0 ? " (a mod's file may be packed wrongly)" : ""));
        }
    }
};
if (GameMods.Active.Count > 0 && args.Contains("--snapshot"))
{
    foreach (var line in modLines)
    {
        Console.WriteLine(line);
    }
}
GameText.Install();
// the display, the world's feel (--frame-ticks N, --no-smooth), the cursor and the sound start come from the settings
resolved.Effective.Activate();
if (!args.Contains("--snapshot"))
{
    try
    {
        var logs = Path.Combine(dataFolder, "logs");
        Directory.CreateDirectory(logs);
        var log = new StreamWriter(new FileStream(Path.Combine(logs, "playtest.log"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
        log.WriteLine($"--- {DateTime.Now:s} {string.Join(' ', args)}");
        log.WriteLine($"{ProblemReport.Title}; {ProblemReport.SystemText}");
        // which DSUN.EXE the session reads: another build than the supported one plays wrongly, and a report must say so
        // and which mods it plays with (a report about a modded game must say so)
        ProblemReport.GameText = string.Join(Environment.NewLine, [GameFolder.ExecutableLine(folder), .. modProblems.Select(p => "Mods: " + p), .. modLines]);
        log.WriteLine(ProblemReport.GameText);
        Console.SetOut(new TeeWriter(Console.Out, log));
        Console.SetError(new TeeWriter(Console.Error, log));
    }
    catch (IOException)
    {
    }
    // every start with another build of DSUN.EXE warns the player (the launcher's line is not seen when the game starts directly); the game goes on after the box
    if (!GameFolder.ExecutableSupported(folder))
    {
        Console.Error.WriteLine(GameFolder.UnsupportedWarning);
        _ = SDL_ShowSimpleMessageBox(MessageBoxWarning, "Dark Sun: another version of the game", GameFolder.UnsupportedWarning, IntPtr.Zero);
    }
}
// an exception nothing caught ends the program, but not silently: its type, message and stack go to the log (and the console) and, for a real window (no --snapshot), an SDL message box shows
// the message and where the log is
var hiddenRun = args.Contains("--snapshot");
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    try
    {
        Console.Error.WriteLine($"Unhandled exception {DateTime.Now:s}: {e.ExceptionObject}");
        Console.Error.Flush();
        if (!hiddenRun)
        {
            SDL_ShowSimpleMessageBox(MessageBoxError, "Dark Sun stopped",
                $"{e.ExceptionObject.GetType().Name}: {(e.ExceptionObject as Exception)?.Message}{Environment.NewLine}{Environment.NewLine}The stack is in logs/playtest.log next to the saves folder.", IntPtr.Zero);
        }
    }
    catch (Exception)
    {
    }
};
if (args.Length >= 3 && args[0] == "--script")
{
    return TextScriptCommand.Run(folder, args);
}
if (Option("--scene") is not null)
{
    return MovieCommand.Run(folder, args);
}
if (Option("--save") is { } playSave)
{
    return PlayCommand.Run(folder, args, playSave);
}
// no save and no region file named: the game from its beginning, the title first (AppCommand)
if (args.Length == 0 || (!args[0].StartsWith("RGN", StringComparison.OrdinalIgnoreCase) && !args.Contains("--region")))
{
    return AppCommand.Run(folder, args);
}
// RGNxx.GFF and --region named the region viewer, retired with RegionWindow: the world draws through WorldWindow on the GUI session's page
Console.Error.WriteLine("The standalone region viewer is retired: play a saved game with --save SAVE.SAV [--snapshot OUT.png].");
return 2;

/// <summary>A text writer that writes everything to two writers at once (for example the console and a log).</summary>
sealed class TeeWriter(TextWriter first, TextWriter second) : TextWriter
{
    public override System.Text.Encoding Encoding => first.Encoding;

    public override void Write(char value)
    {
        first.Write(value);
        second.Write(value);
    }

    public override void Write(string? value)
    {
        first.Write(value);
        second.Write(value);
    }

    public override void Flush()
    {
        first.Flush();
        second.Flush();
    }
}
