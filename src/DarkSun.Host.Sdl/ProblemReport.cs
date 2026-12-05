using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>What a problem report is made of: where the files are and how the program was started.</summary>
/// <param name="ReportsFolder">where the report zip is written</param>
/// <param name="LogFile">the session log (playtest.log), or null</param>
/// <param name="SettingsFile">the settings file, or null</param>
/// <param name="SavesFolder">the folder of the saved games</param>
/// <param name="CurrentSave">the saved game the run started from or last loaded, or null (then the newest in the saves folder)</param>
/// <param name="Arguments">the command line</param>
internal sealed record ReportContext(string ReportsFolder, string? LogFile, string? SettingsFile, string SavesFolder, string? CurrentSave, IReadOnlyList<string> Arguments);

/// <summary>
/// The problem report (docs/REPORTING.md): Ctrl-F12 in any window of the program writes one zip with the version, the system, the log,
/// the settings and the current saved game under the project lead's data folder (next to <c>saves</c> and <c>logs</c>) and says where it is.
/// Nothing is sent anywhere; the player attaches the zip to an issue. No file of the installed game goes into it: the zip holds only
/// the files named here, and the saved game is the player's own.
/// </summary>
// DIVERGENCE: not in the original (a DOS game had no reporting)
// orig: the key is free in the original: its keyboard driver (SdlInput) buffers what the BIOS gives (INT 16h functions 0 and 1, so no F11 or F12
// at all on the keyboards it was written for, and Ctrl-F12 would be the word 0x8A00), and the main window's key dispatch (HudCallbacks.Main, the table of 33 key words) names
// only Escape, F1 to F6, Alt-X, Ctrl-C and letters and digits; no other key table of the ported screens holds a function key above F6.
internal static class ProblemReport
{
    /// <summary>The SDL scancode of F12.</summary>
    internal const int ScancodeF12 = 69;

    private const ushort ModCtrl = 0x0040 | 0x0080;

    /// <summary>The most of the log a report takes (the end of the file).</summary>
    internal const int LogTailBytes = 512 * 1024;

    /// <summary>The report settings of this run (null before the program has set them: no report can be made).</summary>
    internal static ReportContext? Context { get; set; }

    /// <summary>Notes the saved game the player has just loaded as the current one.</summary>
    internal static void NoteSave(string path)
    {
        if (Context is { } context)
        {
            Context = context with { CurrentSave = path };
        }
    }

    /// <summary>A hidden (snapshot) run shows no message box.</summary>
    internal static bool Quiet { get; set; }

    /// <summary>The program's version: the project's Version (Directory.Build.props), without the build metadata.</summary>
    internal static string Version
    {
        get
        {
            var assembly = typeof(ProblemReport).Assembly;
            var text = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? assembly.GetName().Version?.ToString(3) ?? "0";
            var plus = text.IndexOf('+', StringComparison.Ordinal);
            return plus >= 0 ? text[..plus] : text;
        }
    }

    /// <summary>The commit the build was made from (set by the build), or "unknown".</summary>
    internal static string Commit =>
        typeof(ProblemReport).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "Commit")?.Value is { Length: > 0 } c ? c : "unknown";

    /// <summary>"DarkSun 0.9.0 (commit abc1234)", the first line of every session in the log and of a report.</summary>
    internal static string Title => $"Dark Sun Shattered Lands Enhanced {Version} (commit {Commit})";

    /// <summary>The system as the report names it.</summary>
    internal static string SystemText => $"{RuntimeInformation.OSDescription}, {RuntimeInformation.OSArchitecture}; {RuntimeInformation.FrameworkDescription}";

    /// <summary>The game's DSUN.EXE as the session found it (<see cref="GameFolder.ExecutableLine"/>), set at start; in the log and in report.txt.</summary>
    internal static string? GameText { get; set; }

    /// <summary>Whether this is the key of the report: Ctrl-F12, a first press (no repeat).</summary>
    internal static bool IsReportKey(in SdlEvent e) =>
        e.Type == EventKeyDown && e.Keyboard.Repeat == 0 && e.Keyboard.Scancode == ScancodeF12 && (e.Keyboard.Mod & ModCtrl) != 0;

    /// <summary>If the event is the report key, makes the report and tells the player; true when the event was the key (it goes no further).</summary>
    internal static bool Take(in SdlEvent e)
    {
        if (!IsReportKey(e))
        {
            return false;
        }
        Make();
        return true;
    }

    /// <summary>Makes the report of this run and says where it is (console, log and, in a window, a box).</summary>
    internal static void Make()
    {
        if (Context is not { } context)
        {
            return;
        }
        string message;
        try
        {
            var path = Create(context, DateTime.Now);
            message = $"Problem report written to:{Environment.NewLine}{path}{Environment.NewLine}{Environment.NewLine}Attach it to a new issue (docs/REPORTING.md). Nothing was sent.";
            Console.WriteLine($"Problem report written: {path}");
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        {
            message = $"The problem report could not be written: {x.Message}";
            Console.Error.WriteLine(message);
        }
        if (!Quiet)
        {
            _ = SDL_ShowSimpleMessageBox(MessageBoxInformation, "Dark Sun: problem report", message, IntPtr.Zero);
        }
    }

    /// <summary>
    /// Writes the report zip into <see cref="ReportContext.ReportsFolder"/> and returns its path: <c>report.txt</c> (version, commit, system,
    /// command line, the files that went in), <c>playtest.log</c> (the end of the log), <c>settings.json</c> and <c>save/NAME.SAV</c> (the current saved game).
    /// </summary>
    internal static string Create(ReportContext context, DateTime now)
    {
        Directory.CreateDirectory(context.ReportsFolder);
        var path = Path.Combine(context.ReportsFolder, $"DarkSun-report-{now:yyyyMMdd-HHmmss}.zip");
        for (var n = 2; File.Exists(path); n++)
        {
            path = Path.Combine(context.ReportsFolder, $"DarkSun-report-{now:yyyyMMdd-HHmmss}-{n}.zip");
        }
        var save = CurrentSaveFile(context);
        var entries = new List<(string Name, byte[] Data)>();
        var notes = new StringBuilder();
        notes.AppendLine(Title);
        notes.AppendLine($"Written: {now:s}");
        notes.AppendLine($"System: {SystemText}");
        notes.AppendLine(GameText ?? "Game: unknown");
        notes.AppendLine($"Command line: {(context.Arguments.Count == 0 ? "(none)" : string.Join(' ', context.Arguments))}");
        if (ReadShared(context.LogFile, LogTailBytes) is { } log)
        {
            entries.Add(("playtest.log", log));
            notes.AppendLine($"playtest.log: the last {log.Length} bytes of the log");
        }
        else
        {
            notes.AppendLine("playtest.log: none");
        }
        if (ReadShared(context.SettingsFile, 1024 * 1024) is { } settings)
        {
            entries.Add(("settings.json", settings));
            notes.AppendLine("settings.json: the settings file");
        }
        else
        {
            notes.AppendLine("settings.json: none (the defaults)");
        }
        if (save is not null && ReadShared(save, 16 * 1024 * 1024) is { } saved)
        {
            entries.Add(($"save/{Path.GetFileName(save)}", saved));
            notes.AppendLine($"save/{Path.GetFileName(save)}: the current saved game");
        }
        else
        {
            notes.AppendLine("save: none");
        }
        entries.Insert(0, ("report.txt", Encoding.UTF8.GetBytes(notes.ToString())));
        // written beside, then moved: a report is never left half-written under its final name
        var partial = path + ".part";
        using (var stream = new FileStream(partial, FileMode.Create, FileAccess.Write))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            foreach (var (name, data) in entries)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                entry.LastWriteTime = now;
                using var output = entry.Open();
                output.Write(data);
            }
        }
        File.Move(partial, path);
        return path;
    }

    /// <summary>The saved game that goes in: the one the run started from or last loaded, else the newest .SAV of the saves folder; null when there is none.</summary>
    internal static string? CurrentSaveFile(ReportContext context)
    {
        var candidates = new List<FileInfo>();
        if (context.CurrentSave is { Length: > 0 } named && File.Exists(named) && named.EndsWith(".SAV", StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add(new FileInfo(named));
        }
        if (Directory.Exists(context.SavesFolder))
        {
            candidates.AddRange(new DirectoryInfo(context.SavesFolder).EnumerateFiles("*.SAV"));
        }
        // the last one written is the one in play: the named one (--save, a loaded game) until the player saves another
        return candidates.OrderByDescending(f => f.LastWriteTimeUtc).ThenBy(f => f.FullName, StringComparer.Ordinal).FirstOrDefault()?.FullName;
    }

    // the last `limit` bytes of a file another part of the program may be appending to (the log is open for writing); null when it is missing
    private static byte[]? ReadShared(string? path, int limit)
    {
        if (path is null || !File.Exists(path))
        {
            return null;
        }
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var length = (int)Math.Min(stream.Length, limit);
        stream.Seek(-length, SeekOrigin.End);
        var data = new byte[length];
        stream.ReadExactly(data);
        return data;
    }
}
