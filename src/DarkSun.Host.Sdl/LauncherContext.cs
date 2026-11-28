using System.Diagnostics;

namespace DarkSun.Host.Sdl;

/// <summary>What the launcher shows besides the settings: the version, the release notes and the problem-report guide beside the program, and how to open a file.</summary>
// DIVERGENCE: not in the original (the DOS game had no launcher)
internal sealed class LauncherContext
{
    /// <summary>The release notes the package carries beside the program.</summary>
    public const string ReleaseNotesFile = "RELEASE_NOTES.md";

    /// <summary>The problem-report guide the package carries beside the program (also Ctrl+F12 in the game).</summary>
    public const string ProblemsFile = "docs/REPORTING.md";

    /// <summary>The program's version, as the title of the news card shows it.</summary>
    public string Version { get; init; } = ProblemReport.Version;

    /// <summary>The text of the release notes, or null when there are none beside the program.</summary>
    public string? ReleaseNotes { get; init; }

    /// <summary>The release notes file (opened by the link), or null.</summary>
    public string? ReleaseNotesPath { get; init; }

    /// <summary>The problem-report guide (opened by the link), or null.</summary>
    public string? ProblemsPath { get; init; }

    /// <summary>
    /// Links to the project's community pages (a chat server, a website), each a label and an address. None yet: add one here and the launcher shows it under the problem-report line.
    /// </summary>
    public IReadOnlyList<(string Label, string Url)> CommunityLinks { get; init; } = [];

    /// <summary>Opens a file or an address in the system's own program; false when nothing could be started.</summary>
    public Func<string, bool> Open { get; init; } = _ => false;

    /// <summary>Nothing beside the program (the tests, a source run): the launcher shows its built-in line.</summary>
    public static LauncherContext None { get; } = new();

    /// <summary>The context of the program as installed: the notes and the guide in the program's own folder.</summary>
    public static LauncherContext FromProgramFolder()
    {
        var folder = AppContext.BaseDirectory;
        var notes = Path.Combine(folder, ReleaseNotesFile);
        var problems = Path.Combine(folder, ProblemsFile);
        return new LauncherContext
        {
            Version = ProblemReport.Version,
            ReleaseNotes = File.Exists(notes) ? ReadOrNull(notes) : null,
            ReleaseNotesPath = File.Exists(notes) ? notes : null,
            ProblemsPath = File.Exists(problems) ? problems : null,
            Open = OpenWithSystem,
        };
    }

    private static string? ReadOrNull(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool OpenWithSystem(string target)
    {
        try
        {
            var start = OperatingSystem.IsWindows()
                ? new ProcessStartInfo(target) { UseShellExecute = true }
                : new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { ArgumentList = { target }, UseShellExecute = false };
            using var process = Process.Start(start);
            return process is not null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }
}
